#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [string] $OutputDirectory,
    [string[]] $Phase = @('logic', 'render', 'release'),
    [string[]] $Id,
    [string] $Manifest = (Join-Path $PSScriptRoot 'playthrough_audit.json'),
    [string] $ReleaseExecutable,
    [string] $ReleaseProfileDirectory,
    [string] $StartupFixtureDirectory = (Join-Path $PSScriptRoot 'startup_fixtures'),
    [switch] $ObserveHost,
    [string] $Attempt = '1'
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot '..\tools\godot_runtime.ps1')
. (Join-Path $PSScriptRoot '..\tools\watcher_game_executable.ps1')
. (Join-Path $PSScriptRoot '..\tools\audit_artifact_identity.ps1')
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
        Set-ReleaseProfile $start $Case $Directory
        @{ Executable = $ReleaseExecutable; Arguments = $Arguments; Environment = @{} }
    } else {
        Get-LocalGodotLaunch $project $Arguments
    }
    $start.FileName = $launch.Executable
    foreach ($argument in $launch.Arguments) { $start.ArgumentList.Add($argument) }
    foreach ($name in $launch.Environment.Keys) { $start.Environment[$name] = $launch.Environment[$name] }
    return $start
}

function Set-ReleaseProfile([Diagnostics.ProcessStartInfo] $Start, $Case, [string] $Directory) {
    $profile = Join-Path $output 'release-profile'
    if ($ReleaseProfileDirectory) { $profile = [IO.Path]::GetFullPath($ReleaseProfileDirectory, $project) }
    elseif ($Case.area -eq 'startup' -and $cases.Count -gt 1) { $profile = Join-Path $Directory 'release-profile' }
    foreach ($name in @('APPDATA', 'LOCALAPPDATA')) {
        $profileDirectory = Join-Path $profile $name
        [void][IO.Directory]::CreateDirectory($profileDirectory)
        $Start.Environment[$name] = $profileDirectory
    }
    $Start.Environment['DOTNET_ROLL_FORWARD'] = 'LatestPatch'
    if ($Case.area -ne 'startup') { return }
    $Start.Environment['WATCHER_STARTUP_FRAME_CSV'] = Join-Path $Directory 'first-15s.csv'
    if ($Case.PSObject.Properties['startupSave']) {
        $userData = Join-Path $Start.Environment['APPDATA'] 'Godot/app_userdata/watcher'
        Copy-StartupSaveFixture $Case.startupSave $userData
    }
}

function Copy-StartupSaveFixture([string] $Landing, [string] $UserData) {
    if ($Landing -notin @('summit', 'offshore')) { throw "Unexpected startup fixture '$Landing'." }
    $fixture = @(Get-ChildItem -LiteralPath (Join-Path $StartupFixtureDirectory $Landing) -File -Filter '*.json')
    if ($fixture.Count -ne 1 -or $fixture[0].Name -notmatch '^voyage-[a-zA-Z0-9._-]+\.json$') {
        throw [IO.InvalidDataException]::new("Expected one layout-resolved voyage file for '$Landing'.")
    }
    [void][IO.Directory]::CreateDirectory($UserData)
    $destination = Join-Path $UserData $fixture[0].Name
    if (-not (Test-Path -LiteralPath $destination)) {
        [IO.File]::Copy($fixture[0].FullName, $destination)
        return
    }
    if ((Get-FileHash -LiteralPath $destination).Hash -ne (Get-FileHash -LiteralPath $fixture[0].FullName).Hash) {
        throw "The release audit profile has a different save at $destination. Choose a fresh profile."
    }
}

function Invoke-CaseProcess([Diagnostics.ProcessStartInfo] $Start, [string] $Directory, [int] $Seconds) {
    $process = [Diagnostics.Process]::new()
    $process.StartInfo = $Start
    try {
        if ($Start.Environment.ContainsKey('WATCHER_STARTUP_FRAME_CSV')) {
            $Start.Environment['WATCHER_AUDIT_LAUNCH_QPC'] = [Diagnostics.Stopwatch]::GetTimestamp().ToString([Globalization.CultureInfo]::InvariantCulture)
        }
        if (-not $process.Start()) { throw "Could not start $($Start.FileName)." }
        try { return Receive-CaseProcess $process $Directory $Seconds }
        finally { Stop-CaseProcess $process }
    } finally {
        $process.Dispose()
    }
}

function Invoke-TimedCaseProcess($Case, [Diagnostics.ProcessStartInfo] $Start, [string] $Directory) {
    $started = [datetime]::UtcNow
    $status = Invoke-CaseProcess $Start $Directory $Case.timeoutSeconds
    $status.started = $started
    $status.wallSeconds = [math]::Round(([datetime]::UtcNow - $started).TotalSeconds, 3)
    Copy-CaseArtifacts $Case $Start $Directory $started
    return $status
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

function Get-UserDataDirectories($Case, [Diagnostics.ProcessStartInfo] $Start) {
    if ($Case.phase -eq 'release') {
        Join-Path $Start.Environment['APPDATA'] 'Godot/app_userdata/watcher'
        return
    }
    $install = Join-Path $project '.godot/windows-godot'
    foreach ($package in Get-ChildItem -LiteralPath $install -Directory -ErrorAction SilentlyContinue) {
        foreach ($profile in Get-ChildItem -LiteralPath $package.FullName -Directory -Filter '*profile*') {
            Join-Path $profile.FullName 'Roaming/Godot/app_userdata/watcher'
        }
    }
}

function Copy-CaseArtifacts($Case, [Diagnostics.ProcessStartInfo] $Start, [string] $Directory, [datetime] $Started) {
    $locations = @(Get-UserDataDirectories $Case $Start) + @((Join-Path $project '.godot'))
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

function Assert-CaseResources($Cases) {
    foreach ($case in $Cases) {
        foreach ($argument in $case.arguments) {
            if ($argument.StartsWith('res://', [StringComparison]::Ordinal) -and
                -not [IO.File]::Exists((Join-Path $project $argument.Substring(6)))) {
                throw [IO.FileNotFoundException]::new("Audit case '$($case.id)' references missing resource '$argument'.")
            }
        }
    }
}

function Get-CaseErrors($Case, [string[]] $Logs) {
    $pattern = '^\s*(?:ERROR:|SCRIPT ERROR:|SHADER ERROR:|FAIL(?:ED)?:|Unhandled exception)'
    $errors = @(Select-String -LiteralPath $Logs -Encoding UTF8 -Pattern $pattern)
    $allowance = [Collections.Generic.List[string]]::new()
    if ($Case.PSObject.Properties['expectedErrors']) { $allowance.AddRange([string[]] $Case.expectedErrors) }
    $unexpected = @(foreach ($entry in $errors) {
        $match = $allowance.FindIndex({ param($pattern) $entry.Line -cmatch $pattern })
        if ($match -ge 0) { $allowance.RemoveAt($match) } else { $entry.Line }
    })
    return @{ Total = $errors.Count; Unexpected = $unexpected }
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
    if ($Case.phase -eq 'release') { $result.releaseArtifacts = $releaseArtifacts }
    if ($ObserveHost) { $result.hostCounters = 'host-process.csv' }
    $logs = "$directory/stdout.log", "$directory/stderr.log"
    $errors = Get-CaseErrors $Case $logs
    $result.errorLines = $errors.Total
    $result.unexpectedErrorLines = $errors.Unexpected.Count
    Add-Content -LiteralPath (Join-Path $output 'runs.jsonl') -Encoding UTF8 -Value ($result | ConvertTo-Json -Depth 4 -Compress)
    Write-Host "$name | exit=$($result.exitCode) errors=$($result.errorLines) unexpected=$($result.unexpectedErrorLines) timeout=$($result.timedOut) wall=$($result.wallSeconds)s"
    return $result
}

if (-not (Test-Path -LiteralPath 'project.godot' -PathType Leaf)) { throw "Run from the watcher project root." }
Assert-CaseResources $matrix
if ($cases.Count -eq 0) { throw "No audit cases matched the selection." }
if ($Id -and @($Id | Where-Object { $_ -notin $cases.id }).Count -gt 0) { throw "Unknown audit case id." }
if ($Attempt -notmatch '^[a-zA-Z0-9][a-zA-Z0-9_-]*$') { throw "Use a simple attempt identifier." }
if ($ReleaseProfileDirectory -and ($cases.Count -ne 1 -or $cases[0].phase -ne 'release')) {
    throw [ArgumentException]::new('A reused profile requires exactly one Release audit case.', 'ReleaseProfileDirectory')
}
if ('release' -in $cases.phase) {
    if (-not $ReleaseExecutable) {
        throw [ArgumentException]::new('Supply the Windows Voyage executable with -ReleaseExecutable.', 'ReleaseExecutable')
    }
    $ReleaseExecutable = Resolve-WatcherGameExecutable $ReleaseExecutable
    $releaseArtifacts = Get-WindowsReleaseAuditArtifacts $ReleaseExecutable
}

$failed = 0
foreach ($case in $cases) {
    $result = Invoke-Case $case
    if ($result.exitCode -ne 0 -or $result.timedOut -or $result.unexpectedErrorLines -gt 0) { $failed++ }
}
if ('release' -in $cases.phase) {
    $completedArtifacts = Get-WindowsReleaseAuditArtifacts $ReleaseExecutable
    foreach ($artifact in $releaseArtifacts.Keys) {
        if ($releaseArtifacts[$artifact].sha256 -ne $completedArtifacts[$artifact].sha256) {
            throw [IO.InvalidDataException]::new("Release audit artifact changed during collection: $($releaseArtifacts[$artifact].path)")
        }
    }
}
Write-Host "$($cases.Count) cases, $failed failed"
exit [int]($failed -gt 0)
