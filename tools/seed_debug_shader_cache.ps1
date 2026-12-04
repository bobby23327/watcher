#requires -Version 7.2
[CmdletBinding()]
param([Parameter(Mandatory)] [string] $ShaderCacheDirectory)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'opening_shader_cache_data.ps1')
. (Join-Path $PSScriptRoot 'watcher_game_slot.ps1')

function Get-DebugShaderDirectory([string] $Parent, [string] $Name) {
    $path = Join-Path $Parent $Name
    if (-not (Test-Path -LiteralPath $path)) { [void][IO.Directory]::CreateDirectory($path) }
    Resolve-OpeningDirectory $path
}

function Copy-DebugShaderContainer([string] $Source, [string] $Destination, [System.Collections.IDictionary] $Entry) {
    $group, $key, $file = $Entry.path.Split('/')
    $groupDirectory = Get-DebugShaderDirectory $Destination $group
    $target = Join-Path (Get-DebugShaderDirectory $groupDirectory $key) $file
    if ([IO.File]::Exists($target)) { return $false }

    $staging = "$target.partial-$([Guid]::NewGuid().ToString('N'))"
    try {
        [IO.File]::Copy((Join-Path $Source $Entry.path), $staging)
        if ((Get-OpeningFileHash $staging) -cne $Entry.sha256) {
            throw [IO.InvalidDataException]::new("Shader container changed after validation: '$($Entry.path)'.")
        }
        [IO.File]::Move($staging, $target)
        return $true
    } finally {
        [IO.File]::Delete($staging)
    }
}

$project = Resolve-OpeningDirectory (Split-Path -Parent $PSScriptRoot)
$source = Resolve-OpeningDirectory $ShaderCacheDirectory
$capture = Get-OpeningRawCapture $source
Invoke-WatcherGameSlot {
    $localCache = Get-DebugShaderDirectory $project '.godot'
    $destination = Get-DebugShaderDirectory $localCache 'shader_cache'
    $copied = 0
    foreach ($entry in $capture.Containers) {
        if (Copy-DebugShaderContainer $source $destination $entry) { $copied++ }
    }
    "Installed $copied of $($capture.Containers.Count) D3D12 ShaderRD containers into $destination"
}
