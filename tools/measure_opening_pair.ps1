#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $BaselineExecutable,
    [Parameter(Mandatory)] [string] $CandidateExecutable,
    [Parameter(Mandatory)] [string] $OutputDirectory,
    [string[]] $CaseId = @('release-boot-harbour-1080p', 'release-boot-summit', 'release-boot-offshore'),
    [ValidateRange(1, 3)] [int] $Rounds = 2,
    [string] $StartupFixtureDirectory = (Join-Path $PSScriptRoot '../tests/startup_fixtures')
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'watcher_game_slot.ps1')
$audit = Join-Path $PSScriptRoot '../tests/run_playthrough_audit.ps1'
$baseline = Resolve-WatcherGameExecutable $BaselineExecutable
$candidate = Resolve-WatcherGameExecutable $CandidateExecutable
$output = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
$bootCases = @('release-boot-input', 'release-boot-harbour-1080p', 'release-boot-summit', 'release-boot-offshore')
if (@($CaseId | Where-Object { $_ -notin $bootCases }).Count) { throw 'Select a Release startup audit case.' }
if (Test-Path -LiteralPath $output) { throw "Choose a fresh output directory: $output" }
[void][IO.Directory]::CreateDirectory($output)

function Save-ArtifactHashes([string] $Baseline, [string] $Candidate) {
    foreach ($path in @($Baseline, $Candidate)) {
        $folder = Split-Path -Parent $path
        $paths = @($path, (Join-Path $folder 'watcher.pck'), (Join-Path $folder 'data_watcher_windows_x86_64/watcher.dll'))
        Get-FileHash -Algorithm SHA256 -LiteralPath $paths
    }
}

function Read-StartupResult([string] $Id, [string] $Directory, [string] $Run, [string] $Cache) {
    $log = Join-Path $Directory "runs/$Id-1/stdout.log"
    $records = @(Select-String -LiteralPath $log -Pattern '^Startup release landing=')
    if ($records.Count -ne 1) { throw "Expected a finished startup timing record in $log." }
    $row = [ordered]@{ id = $Id; run = $Run; cache = $Cache }
    foreach ($value in [regex]::Matches($records[0].Line, '(\w+)=([^\s]+)')) {
        $row.Add($value.Groups[1].Value, $value.Groups[2].Value)
    }
    if ($row.time_base -ne 'launch') { throw "Expected process launch timing in $log." }
    return [pscustomobject]$row
}

function Invoke-StartupTrial([string] $Id, [string] $Run, [string] $Cache, [string] $Executable, [string] $Profile) {
    $directory = Join-Path $output "$Id/$Run/$Cache"
    $settings = @{ Id = $Id; ReleaseExecutable = $Executable; OutputDirectory = $directory;
        StartupFixtureDirectory = $StartupFixtureDirectory; ObserveHost = $true }
    if ($Profile) { $settings.ReleaseProfileDirectory = $Profile }
    & $audit @settings
    if ($LASTEXITCODE -ne 0) { throw "Startup trial failed at $directory." }
    Read-StartupResult $Id $directory $Run $Cache | Export-Csv -Append -NoTypeInformation -LiteralPath (Join-Path $output 'summary.csv')
}

Save-ArtifactHashes $baseline $candidate | Export-Csv -NoTypeInformation -LiteralPath (Join-Path $output 'packages.csv')
foreach ($id in $CaseId) {
    for ($round = 1; $round -le $Rounds; $round++) {
        foreach ($side in @('A1', 'B1', 'B2', 'A2')) {
            $run = "round-$round-$side"
            $executable = if ($side.StartsWith('A', [StringComparison]::Ordinal)) { $baseline } else { $candidate }
            Invoke-StartupTrial $id $run 'app-cold' $executable ''
            $profile = Join-Path $output "$id/$run/app-cold/release-profile"
            Invoke-StartupTrial $id $run 'app-warm' $executable $profile
        }
    }
}
