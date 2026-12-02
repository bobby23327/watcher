#requires -Version 7.2
[CmdletBinding(DefaultParameterSetName = 'Single')]
param(
    [Parameter(Mandatory)] [string] $OutputDirectory,
    [Parameter(ParameterSetName = 'Single')] [string] $Executable,
    [Parameter(ParameterSetName = 'Single')] [string] $AppProfileDirectory,
    [Parameter(ParameterSetName = 'Single')] [switch] $Baseline,
    [Parameter(ParameterSetName = 'Single')]
    [ValidateSet('matrix', 'weather', 'handoff')] [string] $Suite = 'matrix',
    [Parameter(Mandatory, ParameterSetName = 'Pair')] [string] $BaselineExecutable,
    [Parameter(ParameterSetName = 'Pair')] [string] $CandidateExecutable,
    [Parameter(ParameterSetName = 'Pair')]
    [ValidateSet('All', 'A1', 'Remaining')] [string] $ReleaseRounds = 'All',
    [ValidateSet('1920x1080', '2560x1440')] [string] $Resolution = '1920x1080',
    [ValidateSet('d3d12', 'vulkan')] [string] $Driver = 'd3d12',
    [ValidateRange(0, 36000)] [int] $Warmup = 120,
    [ValidateRange(1, 36000)] [int] $Samples = 480,
    [ValidateRange(1, 3600)] [int] $TimeoutSeconds = 1200,
    [switch] $ReportOnly,
    [switch] $ObserveHost
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '..\tools\godot_runtime.ps1')
. (Join-Path $PSScriptRoot '..\tools\watcher_game_slot.ps1')
if ($ObserveHost) { . (Join-Path $PSScriptRoot 'playthrough_host_counters.ps1') }
$project = (Get-Location).Path
if (-not [IO.File]::Exists((Join-Path $project 'project.godot'))) {
    throw [IO.FileNotFoundException]::new('Run the island HLOD audit from the watcher worktree root.')
}
$output = [IO.Path]::GetFullPath($OutputDirectory, $project)

function New-AuditDirectory([string] $Path) {
    if (Test-Path -LiteralPath $Path) {
        throw [IO.IOException]::new("Choose an unused audit directory. Already exists: $Path")
    }
    [void][IO.Directory]::CreateDirectory($Path)
}

function New-AuditLaunch([string] $Run, [string] $Program, [string] $AppProfile, [bool] $IsBaseline) {
    $arguments = @('--rendering-method', 'forward_plus', '--rendering-driver', $Driver,
        '--audio-driver', 'Dummy', '--disable-vsync', '--resolution', $Resolution,
        '--log-file', (Join-Path $Run 'godot.log'))
    if ($Suite -ne 'matrix') { $arguments += @('--fixed-fps', '60') }
    $arguments += @('--', 'voyage-replay', 'island-hlod-audit',
        "--hlod-output=$Run", "--hlod-suite=$Suite", "--hlod-resolution=$Resolution",
        "--hlod-warmup=$Warmup", "--hlod-samples=$Samples")
    if ($IsBaseline) { $arguments += '--hlod-baseline' }
    if ($ReportOnly -or $PSCmdlet.ParameterSetName -eq 'Pair') { $arguments += '--hlod-report-only' }
    if (-not $Program) { return Get-LocalGodotLaunch $project $arguments }
    $environment = @{ DOTNET_ROLL_FORWARD = 'LatestPatch' }
    foreach ($name in @('APPDATA', 'LOCALAPPDATA')) {
        $directory = Join-Path $AppProfile $name
        [void][IO.Directory]::CreateDirectory($directory)
        $environment[$name] = $directory
    }
    return @{ Executable = $Program; Arguments = $arguments; Environment = $environment }
}

function Invoke-AuditProcess([hashtable] $Launch, [string] $Run) {
    $start = [Diagnostics.ProcessStartInfo]::new($Launch.Executable)
    $start.WorkingDirectory = $project
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    foreach ($argument in $Launch.Arguments) { $start.ArgumentList.Add($argument) }
    foreach ($key in $Launch.Environment.Keys) { $start.Environment[$key] = $Launch.Environment[$key] }
    $process = [Diagnostics.Process]::Start($start)
    try {
        $process.Id | Set-Content -LiteralPath (Join-Path $Run 'pid.txt')
        $finished = Wait-AuditProcess $process $Run
        if (-not $finished) { throw [TimeoutException]::new("The HLOD audit timed out. See $Run\godot.log.") }
        return $process.ExitCode
    } finally {
        if (-not $process.HasExited) {
            $process.Kill($true)
            $process.WaitForExit()
        }
        $process.Dispose()
    }
}

function Wait-AuditProcess([Diagnostics.Process] $Process, [string] $Directory) {
    if (-not $ObserveHost) { return $Process.WaitForExit($TimeoutSeconds * 1000) }
    try { return Wait-ObservedAuditProcess $Process $Directory $TimeoutSeconds }
    catch [System.Management.Automation.MethodInvocationException] {
        $reason = $_.Exception.GetBaseException()
        if ($reason -isnot [UnauthorizedAccessException] -and $reason -isnot [System.Security.SecurityException]) { throw }
        $reason.Message | Set-Content -LiteralPath (Join-Path $Directory 'host-counter-access-denied.txt') -Encoding UTF8
        return Wait-ProcessCpuSamples $Process $Directory
    }
}

function Wait-ProcessCpuSamples([Diagnostics.Process] $Process, [string] $Directory) {
    $timer = [Diagnostics.Stopwatch]::StartNew()
    $writer = [IO.StreamWriter]::new((Join-Path $Directory 'host-cpu.csv'))
    try {
        $writer.AutoFlush = $true
        $writer.WriteLine('unix_ms,pid,process,cpu_s')
        do {
            $now = [DateTimeOffset]::UtcNow.ToUnixTimeMilliseconds()
            $processes = @(Get-Process -Name 'Godot*','watcher*' -ErrorAction SilentlyContinue)
            if ($Process.Id -notin ($processes | Select-Object -ExpandProperty Id)) { $processes += $Process }
            foreach ($sample in $processes) {
                $cpu = [string]::Format([Globalization.CultureInfo]::InvariantCulture, '{0:F5}', $sample.CPU)
                $row = @($now, $sample.Id, $sample.ProcessName, $cpu)
                $writer.WriteLine([string]::Join(',', $row))
            }
            if ($Process.WaitForExit(1000)) { return $true }
        } while ($timer.Elapsed.TotalSeconds -lt $TimeoutSeconds)
        return $false
    } finally {
        $writer.Dispose()
    }
}

function Invoke-AuditRun([string] $Directory, [string] $Program, [string] $AppProfile, [bool] $IsBaseline) {
    New-AuditDirectory $Directory
    $cacheState = if (-not $Program) { 'worktree' } elseif ([IO.Directory]::Exists($AppProfile)) { 'warm' } else { 'cold' }
    $launch = New-AuditLaunch $Directory $Program $AppProfile $IsBaseline
    $status = Invoke-WatcherGameSlot {
        $started = [DateTimeOffset]::UtcNow
        $code = Invoke-AuditProcess $launch $Directory
        @{
            executable = $launch.Executable
            started = $started.ToString('o')
            finished = [DateTimeOffset]::UtcNow.ToString('o')
            exit_code = $code
            driver = $Driver
            resolution = $Resolution
            warmup = $Warmup
            samples = $Samples
            observe_host = $ObserveHost.IsPresent
            app_cache = $cacheState
            app_profile = $AppProfile
            baseline = $IsBaseline
        }
    }
    $status | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $Directory 'run.json') -Encoding UTF8
    if ($status.exit_code -ne 0) {
        throw [InvalidOperationException]::new("HLOD replay exited $($status.exit_code). See $Directory\godot.log.")
    }
}

function Write-AbbaSummary([string[]] $Rounds) {
    $rows = foreach ($label in $Rounds) {
        $summary = Join-Path $output "$label\summary.csv"
        foreach ($row in Import-Csv -LiteralPath $summary) {
            $row | Add-Member -NotePropertyName round -NotePropertyValue $label -PassThru
        }
    }
    $rows | Export-Csv -LiteralPath (Join-Path $output 'summary-abba.csv') -Encoding UTF8 -NoTypeInformation
    $overBudget = @($rows | Where-Object { [int]$_.draw_delta_budget -gt 0 -and [int]$_.draw_delta_max -gt [int]$_.draw_delta_budget })
    if (-not $ReportOnly -and $overBudget.Count -gt 0) {
        throw [InvalidOperationException]::new("$($overBudget.Count) HLOD draw budgets exceeded. See summary-abba.csv.")
    }
}

function Assert-BaselineRound([string] $Program) {
    $run = Join-Path $output 'A1'
    $settings = Get-Content -LiteralPath (Join-Path $run 'run.json') -Raw | ConvertFrom-Json
    if ($settings.exit_code -ne 0 -or $settings.executable -ne $Program -or $settings.driver -ne $Driver -or
        $settings.resolution -ne $Resolution -or $settings.warmup -ne $Warmup -or $settings.samples -ne $Samples -or
        $settings.observe_host -ne $ObserveHost.IsPresent -or
        -not (Test-Path -LiteralPath (Join-Path $run 'summary.csv') -PathType Leaf)) {
        throw [IO.InvalidDataException]::new('A1 must complete with the same baseline package, driver, resolution and sample counts.')
    }
}

if ($PSCmdlet.ParameterSetName -eq 'Single') {
    $game = if ($Executable) { Resolve-WatcherGameExecutable $Executable }
    if ($AppProfileDirectory -and -not $game) {
        throw [ArgumentException]::new('A separate application profile requires a Windows Voyage executable.')
    }
    $appProfile = if ($AppProfileDirectory) { [IO.Path]::GetFullPath($AppProfileDirectory, $project) }
        else { Join-Path $output 'profile' }
    Invoke-AuditRun $output $game $appProfile $Baseline.IsPresent
    return
}

$baselineGame = Resolve-WatcherGameExecutable $BaselineExecutable
$rounds = @('A1', 'B1', 'B2', 'A2')
if ($ReleaseRounds -eq 'A1') {
    New-AuditDirectory $output
    Invoke-AuditRun (Join-Path $output 'A1') $baselineGame (Join-Path $output 'profiles\A') $true
    return
}
if (-not $CandidateExecutable) { throw [ArgumentException]::new('Supply -CandidateExecutable to finish the Windows Voyage comparison.') }
$candidateGame = Resolve-WatcherGameExecutable $CandidateExecutable
if ($candidateGame -eq $baselineGame) { throw [ArgumentException]::new('Supply two distinct Windows Voyage release packages.') }
if ($ReleaseRounds -eq 'Remaining') { Assert-BaselineRound $baselineGame } else { New-AuditDirectory $output }
foreach ($label in $rounds) {
    if ($label -eq 'A1' -and $ReleaseRounds -eq 'Remaining') { continue }
    $isBaseline = $label.StartsWith('A')
    $game = if ($isBaseline) { $baselineGame } else { $candidateGame }
    $appProfile = Join-Path $output "profiles\$($label[0])"
    Invoke-AuditRun (Join-Path $output $label) $game $appProfile $isBaseline
}
Write-AbbaSummary $rounds
