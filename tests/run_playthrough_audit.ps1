#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $OutputDirectory,
    [string[]] $Phase = @('logic', 'render', 'release'),
    [string[]] $Id,
    [string] $Manifest = (Join-Path $PSScriptRoot 'playthrough_audit.json'),
    [string] $ReleaseExecutable,
    [switch] $ObserveHost,
    [string] $Attempt = '1'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '..\tools\godot_runtime.ps1')
. (Join-Path $PSScriptRoot '..\tools\watcher_game_slot.ps1')
if ($ObserveHost) { . (Join-Path $PSScriptRoot 'playthrough_host_counters.ps1') }
$project = (Get-Location).Path
$output = [IO.Path]::GetFullPath($OutputDirectory, $project)
$matrix = Get-Content -Encoding UTF8 -Raw -LiteralPath $Manifest | ConvertFrom-Json
$cases = @($matrix | Where-Object { if ($Id) { $_.id -in $Id } else { $_.phase -in $Phase } })

function New-CaseStartInfo($Case, [string] $Directory, [string[]] $Arguments) {
    $start = [Diagnostics.ProcessStartInfo]::new()
    $start.WorkingDirectory = $project
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $start.Environment['WATCHER_WALL_REPLAY_OUTPUT'] = $Directory
    $start.Environment['WATCHER_OFFSHORE_REPLAY_OUTPUT'] = $Directory
    if ($Case.PSObject.Properties['routeTrace'] -and $Case.routeTrace) {
        $start.Environment['WATCHER_ROUTE_CAMERA_OUTPUT'] = $Directory
    }
    $launch = if ($Case.phase -eq 'release') {
        Set-ReleaseProfile $start
        @{ Executable = $ReleaseExecutable; Arguments = $Arguments; Environment = @{} }
    } else {
        Get-LocalGodotLaunch $project $Arguments
    }
    $start.FileName = $launch.Executable
    foreach ($argument in $launch.Arguments) { $start.ArgumentList.Add($argument) }
    foreach ($name in $launch.Environment.Keys) { $start.Environment[$name] = $launch.Environment[$name] }
    return $start
}

function Set-ReleaseProfile([Diagnostics.ProcessStartInfo] $Start) {
    $profile = Join-Path $output 'release-profile'
    foreach ($name in @('APPDATA', 'LOCALAPPDATA')) {
        $directory = Join-Path $profile $name
        [void][IO.Directory]::CreateDirectory($directory)
        $Start.Environment[$name] = $directory
    }
    $Start.Environment['DOTNET_ROLL_FORWARD'] = 'LatestPatch'
}

function Invoke-CaseProcess([Diagnostics.ProcessStartInfo] $Start, [string] $Directory, [int] $Seconds) {
    $process = [Diagnostics.Process]::new()
    $process.StartInfo = $Start
    try {
        if (-not $process.Start()) { throw "Could not start $($Start.FileName)." }
        try { return Receive-CaseProcess $process $Directory $Seconds }
        finally { Stop-CaseProcess $process }
    } finally {
        $process.Dispose()
    }
}

function Invoke-TimedCaseProcess($Case, [Diagnostics.ProcessStartInfo] $Start, [string] $Directory) {
    Invoke-WatcherGameSlot {
        $started = [datetime]::UtcNow
        $status = Invoke-CaseProcess $Start $Directory $Case.timeoutSeconds
        $status.started = $started
        $status.wallSeconds = [math]::Round(([datetime]::UtcNow - $started).TotalSeconds, 3)
        Copy-CaseArtifacts $Case $Directory $started
        return $status
    }
}

function Stop-CaseProcess([Diagnostics.Process] $Process) {
    if ($Process.HasExited) { return }
    try { $Process.Kill($true) }
    catch [InvalidOperationException] { if (-not $Process.HasExited) { throw } }
    $Process.WaitForExit()
}

function Receive-CaseProcess([Diagnostics.Process] $Process, [string] $Directory, [int] $Seconds) {
    $stdout = [IO.FileStream]::new((Join-Path $Directory 'stdout.log'), [IO.FileMode]::Create, [IO.FileAccess]::Write, [IO.FileShare]::Read)
    $stderr = [IO.FileStream]::new((Join-Path $Directory 'stderr.log'), [IO.FileMode]::Create, [IO.FileAccess]::Write, [IO.FileShare]::Read)
    try {
        $copy = [Threading.Tasks.Task]::WhenAll(
            $Process.StandardOutput.BaseStream.CopyToAsync($stdout),
            $Process.StandardError.BaseStream.CopyToAsync($stderr)
        )
        $exited = if ($ObserveHost) { Wait-ObservedAuditProcess $Process $Directory $Seconds }
            else { $Process.WaitForExit($Seconds * 1000) }
        $timedOut = -not $exited
        if ($timedOut) { Stop-CaseProcess $Process }
        [void]($copy.GetAwaiter().GetResult())
        return @{ exitCode = $Process.ExitCode; timedOut = $timedOut }
    } finally {
        $stdout.Dispose()
        $stderr.Dispose()
    }
}

function Get-UserDataDirectories([bool] $Release) {
    if ($Release) {
        Join-Path $output 'release-profile/APPDATA/Godot/app_userdata/watcher'
        return
    }
    $install = Join-Path $project '.godot/windows-godot'
    foreach ($package in Get-ChildItem -LiteralPath $install -Directory -ErrorAction SilentlyContinue) {
        foreach ($profile in Get-ChildItem -LiteralPath $package.FullName -Directory -Filter '*profile*') {
            Join-Path $profile.FullName 'Roaming/Godot/app_userdata/watcher'
        }
    }
}

function Copy-CaseArtifacts($Case, [string] $Directory, [datetime] $Started) {
    $locations = @(Get-UserDataDirectories ($Case.phase -eq 'release')) + @((Join-Path $project '.godot'))
    if ($Case.PSObject.Properties['captures']) {
        $locations += Join-Path $project $Case.captures
    }
    foreach ($location in $locations) {
        if (-not (Test-Path -LiteralPath $location -PathType Container)) { continue }
        $files = Get-ChildItem -File -LiteralPath $location | Where-Object {
            $_.LastWriteTimeUtc -ge $Started -and
                ($_.Name -match '^(voyage-(audit-|replay-metrics)|cloud-wall-|audio_).*\.(csv|log|wav|json)$' -or
                    $_.Extension -in '.png', '.webp', '.jpg')
        }
        foreach ($file in $files) { Copy-Item -LiteralPath $file.FullName -Destination $Directory }
    }
}

function Invoke-Case($Case) {
    $name = "$($Case.id)-$Attempt"
    $directory = Join-Path $output "runs/$name"
    if (Test-Path -LiteralPath $directory) { throw "Evidence directory already exists for $name." }
    [void][IO.Directory]::CreateDirectory($directory)
    $arguments = @($Case.arguments | ForEach-Object { $_.Replace('{output}', $directory) })
    $start = New-CaseStartInfo $Case $directory $arguments
    Write-Host "RUN $name"
    $status = Invoke-TimedCaseProcess $Case $start $directory
    $result = [ordered]@{
        id = $Case.id; phase = $Case.phase; area = $Case.area; run = $name
        arguments = $arguments; startedUtc = $status.started.ToString('o')
        timeoutSeconds = $Case.timeoutSeconds; wallSeconds = $status.wallSeconds
        exitCode = $status.exitCode; timedOut = $status.timedOut
    }
    $logs = "$directory/stdout.log", "$directory/stderr.log"
    $pattern = '^\s*(?:ERROR:|SCRIPT ERROR:|SHADER ERROR:|FAIL(?:ED)?:|Unhandled exception)'
    $result.errorLines = @(Select-String -LiteralPath $logs -Encoding UTF8 -Pattern $pattern).Count
    Add-Content -LiteralPath (Join-Path $output 'runs.jsonl') -Encoding UTF8 -Value ($result | ConvertTo-Json -Compress)
    Write-Host "$name | exit=$($result.exitCode) errors=$($result.errorLines) timeout=$($result.timedOut) wall=$($result.wallSeconds)s"
    return $result
}

if (-not (Test-Path -LiteralPath 'project.godot' -PathType Leaf)) { throw "Run from the watcher project root." }
if ($cases.Count -eq 0) { throw "No audit cases matched the selection." }
if ($Id -and @($Id | Where-Object { $_ -notin $cases.id }).Count -gt 0) { throw "Unknown audit case id." }
if ($Attempt -notmatch '^[a-zA-Z0-9][a-zA-Z0-9_-]*$') { throw "Use a simple attempt identifier." }
if ('release' -in $cases.phase) {
    if (-not $ReleaseExecutable) {
        throw [ArgumentException]::new('Supply the Windows Voyage executable with -ReleaseExecutable.', 'ReleaseExecutable')
    }
    $ReleaseExecutable = Resolve-WatcherGameExecutable $ReleaseExecutable
}

$failed = 0
foreach ($case in $cases) {
    $result = Invoke-Case $case
    if ($result.exitCode -ne 0 -or $result.timedOut) { $failed++ }
}
Write-Host "$($cases.Count) cases, $failed nonzero or timed out"
exit [int]($failed -gt 0)
