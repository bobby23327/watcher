#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string] $ReleaseDirectory,
    [Parameter(Mandatory)] [string] $Id,
    [Parameter(Mandatory)] [string] $OutputDirectory,
    [string] $StartupFixtureDirectory,
    [switch] $ObserveHost
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'opening_shader_cache_data.ps1')

$release = Resolve-OpeningDirectory $ReleaseDirectory
$output = Get-OpeningOutputPath $OutputDirectory @($release)
$project = Split-Path -Parent $PSScriptRoot
$matrix = Get-Content -LiteralPath (Join-Path $project 'tests/playthrough_audit.json') -Raw | ConvertFrom-Json
$selected = @($matrix | Where-Object { $_.id -ceq $Id -and $_.phase -ceq 'release' })
if ($selected.Count -ne 1) {
    throw [ArgumentException]::new("Choose one Release case from tests/playthrough_audit.json.", 'Id')
}

$identity = Get-OpeningBuildIdentity $release
$arguments = @{
    Id = $Id
    ReleaseExecutable = Join-Path $release $openingExecutableName
    OutputDirectory = $output
    ObserveHost = $ObserveHost
}
if ($StartupFixtureDirectory) { $arguments.StartupFixtureDirectory = Resolve-OpeningDirectory $StartupFixtureDirectory }
Push-Location -LiteralPath $project
try {
    & (Join-Path $project 'tests/run_playthrough_audit.ps1') @arguments
    if ($LASTEXITCODE -ne 0) { throw [InvalidOperationException]::new("Release audit '$Id' exited with code $LASTEXITCODE.") }
} finally {
    Pop-Location
}

Assert-OpeningBuildIdentity $identity (Get-OpeningBuildIdentity $release) $release
$audit = Get-OpeningAudit $output $Id
$cache = Resolve-OpeningDirectory (Join-Path $output $openingCacheDirectory)
$record = [ordered]@{
    schemaVersion = $openingSchemaVersion
    build = $identity
    audit = $audit
    containers = @(Get-OpeningCacheInventory $cache)
}
$manifest = Join-Path $output $openingCaptureName
Write-OpeningJson $manifest $record
"Recorded $($record.containers.Count) ShaderRD containers in $manifest"
