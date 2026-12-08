#requires -Version 7.2
[CmdletBinding(DefaultParameterSetName = 'Route')]
param(
    [Parameter(Mandatory)] [string] $ReleaseDirectory,
    [Parameter(Mandatory, ParameterSetName = 'Route')] [string] $Id,
    [Parameter(Mandatory, ParameterSetName = 'RuntimeCatalog')] [switch] $RuntimeCatalog,
    [Parameter(Mandatory)] [string] $OutputDirectory,
    [Parameter(ParameterSetName = 'Route')] [string] $Manifest = (Join-Path $PSScriptRoot '../tests/playthrough_audit.json'),
    [Parameter(ParameterSetName = 'Route')] [string] $StartupFixtureDirectory,
    [switch] $ObserveHost,
    [switch] $RequireBaked
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'opening_shader_cache_data.ps1')

function New-OpeningCatalogAudit([string] $Release, [string] $Output, [System.Collections.IDictionary] $Identity) {
    if (Test-Path -LiteralPath (Join-Path $Release 'override.cfg')) {
        throw [IO.InvalidDataException]::new('Use a release package without an override.cfg for the catalog audit.')
    }
    New-Item -ItemType Directory -Path $Output | Out-Null
    $probe = Join-Path $Output 'catalog-probe-package'
    Copy-Item -LiteralPath $Release -Destination $probe -Recurse
    Assert-OpeningBuildIdentity $Identity (Get-OpeningBuildIdentity $probe) $probe
    $assets = Join-Path $PSScriptRoot 'shader_bake_probe'
    foreach ($name in 'runtime_shader_probe.gd', 'runtime_shader_probe.tscn') {
        Copy-Item -LiteralPath (Join-Path $assets $name) -Destination $probe
    }
    $managedProbe = Join-Path $probe 'tools/shader_bake_probe'
    [void] [IO.Directory]::CreateDirectory($managedProbe)
    Copy-Item -LiteralPath (Join-Path $assets 'RuntimeModelPaintProbe.cs') -Destination $managedProbe
    $threads = [Math]::Min(12, [Math]::Max(4, [Environment]::ProcessorCount - 2))
    # Override both base and Windows feature-tagged keys so project.godot's .windows cap does not win.
    @('[application]', 'run/main_scene="res://runtime_shader_probe.tscn"', '',
        '[threading]', "worker_pool/max_threads=$threads", "worker_pool/max_threads.windows=$threads",
        'worker_pool/low_priority_thread_ratio=1.0') |
        Set-Content -LiteralPath (Join-Path $probe 'override.cfg') -Encoding UTF8
    $case = @{
        id = 'release-shader-catalog'; phase = 'release'; area = 'shaders'; timeoutSeconds = 600
        arguments = @('--verbose', '--rendering-method', 'forward_plus', '--rendering-driver', 'd3d12',
            '--windowed', '--resolution', '640x360', '--audio-driver', 'Dummy')
    }
    $manifest = Join-Path $Output 'catalog-audit.json'
    ConvertTo-Json -InputObject @($case) -Depth 5 | Set-Content -LiteralPath $manifest -Encoding UTF8
    @{ Id = $case.id; Manifest = $manifest; ReleaseExecutable = Join-Path $probe $openingExecutableName }
}

function Assert-OpeningCatalogAudit([string] $Output, [System.Collections.IDictionary] $Audit) {
    $stdout = Join-Path $Output $Audit.stdout
    if (-not (Select-String -LiteralPath $stdout -Pattern '^RuntimeShaderCoverage validated=[1-9][0-9]*$' -Quiet) -or
        -not (Select-String -LiteralPath $stdout -Pattern '^RuntimeShaderCoverage live_model_paint=res://' -Quiet)) {
        throw [IO.InvalidDataException]::new("The release shader catalog did not finish. See '$stdout'.")
    }
    $receipt = Get-Content -LiteralPath (Join-Path $Output $openingAuditReport) -Raw | ConvertFrom-Json -AsHashtable
    if ($receipt.errorLines -ne 0) {
        throw [IO.InvalidDataException]::new("The release shader catalog reported errors. See '$stdout'.")
    }
}

$release = Resolve-OpeningDirectory $ReleaseDirectory
$output = Get-OpeningOutputPath $OutputDirectory @($release)
$project = Split-Path -Parent $PSScriptRoot
$identity = Get-OpeningBuildIdentity $release
$arguments = if ($RuntimeCatalog) {
    New-OpeningCatalogAudit $release $output $identity
} else {
    $routeManifest = (Resolve-Path -LiteralPath $Manifest).ProviderPath
    $matrix = Get-Content -LiteralPath $routeManifest -Encoding UTF8 -Raw | ConvertFrom-Json
    $selected = @($matrix | Where-Object { $_.id -ceq $Id -and $_.phase -ceq 'release' })
    if ($selected.Count -ne 1) {
        throw [ArgumentException]::new("Choose one Release case from '$routeManifest'.", 'Id')
    }
    @{ Id = $Id; Manifest = $routeManifest; ReleaseExecutable = Join-Path $release $openingExecutableName }
}
$arguments.OutputDirectory = $output
$arguments.ObserveHost = $ObserveHost
if ($StartupFixtureDirectory) { $arguments.StartupFixtureDirectory = Resolve-OpeningDirectory $StartupFixtureDirectory }
Push-Location -LiteralPath $project
try {
    & (Join-Path $project 'tests/run_playthrough_audit.ps1') @arguments
    if ($LASTEXITCODE -ne 0) { throw [InvalidOperationException]::new("Release audit '$($arguments.Id)' exited with code $LASTEXITCODE.") }
} finally {
    Pop-Location
}

Assert-OpeningBuildIdentity $identity (Get-OpeningBuildIdentity $release) $release
$audit = Get-OpeningAudit $output $arguments.Id
if ($RuntimeCatalog) { Assert-OpeningCatalogAudit $output $audit }
$cache = Resolve-OpeningDirectory (Join-Path $output $openingCacheDirectory)
$record = [ordered]@{
    schemaVersion = $openingSchemaVersion
    build = $identity
    audit = $audit
    containers = @(Get-OpeningCacheInventory $cache)
}
$receiptPath = Join-Path $output $openingCaptureName
Write-OpeningJson $receiptPath $record
if ($RequireBaked) {
    $stdout = Join-Path $output $audit.stdout
    $miss = Select-String -LiteralPath $stdout -Pattern '^Shader cache miss for ' -Quiet
    if ($record.containers.Count -ne 0 -or $miss) {
        throw [IO.InvalidDataException]::new("Release audit '$($audit.id)' found D3D12 ShaderRD misses. See '$receiptPath' and '$stdout'.")
    }
}
"Recorded $($record.containers.Count) ShaderRD containers in $receiptPath"
