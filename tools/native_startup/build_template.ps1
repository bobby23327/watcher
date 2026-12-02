#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $GodotSource,
    [Parameter(Mandatory)][string] $SConsExecutable,
    [Parameter(Mandatory)][string] $MesaDirectory,
    [string] $BuildCache,
    [ValidateRange(1, 32)][int] $Jobs = 2
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$EngineRevision = 'ed1daf0bf001b61586d9930840f2f1394092c079'
$PatchFile = Join-Path $PSScriptRoot 'godot_canvas_startup.patch'

function Invoke-NativeCommand([string] $Executable, [string[]] $Arguments) {
    & $Executable @Arguments
    if ($LASTEXITCODE -ne 0) {
        throw [InvalidOperationException]::new("$Executable exited with code $LASTEXITCODE.")
    }
}

function Set-PrototypeSource([string] $Source, [string] $Patch) {
    $revision = Invoke-NativeCommand git @('-C', $Source, 'rev-parse', 'HEAD')
    if ($revision -cne $EngineRevision) {
        throw [ArgumentException]::new("This experiment requires Godot $EngineRevision.", 'GodotSource')
    }
    $diff = @(Invoke-NativeCommand git @('-C', $Source, 'diff', '--no-ext-diff', '--no-color', '--binary', '--unified=0', 'HEAD'))
    if ($diff.Count -eq 0) {
        Invoke-NativeCommand git @('-C', $Source, 'apply', '--unidiff-zero', '--check', $Patch)
        Invoke-NativeCommand git @('-C', $Source, 'apply', '--unidiff-zero', $Patch)
        return
    }
    $expected = Get-Content -LiteralPath $Patch
    if (($diff -join "`n") -cne ($expected -join "`n")) {
        throw [InvalidOperationException]::new('Use a checkout containing only the Canvas prototype patch.')
    }
}

function Build-PrototypeTemplate([string] $Source, [string] $SCons, [string[]] $Arguments) {
    $process = [Diagnostics.Process]::GetCurrentProcess()
    $priority = $process.PriorityClass
    $previousPath = $env:PATH
    Push-Location -LiteralPath $Source
    try {
        $process.PriorityClass = 'BelowNormal'
        $env:PATH = "$(Split-Path -Parent $SCons);$previousPath"
        Invoke-NativeCommand $SCons $Arguments
    } finally {
        Pop-Location
        $env:PATH = $previousPath
        $process.PriorityClass = $priority
        $process.Dispose()
    }
}

$source = (Resolve-Path -LiteralPath $GodotSource).Path
$scons = (Resolve-Path -LiteralPath $SConsExecutable).Path
$mesa = (Resolve-Path -LiteralPath $MesaDirectory).Path
$nirLibrary = Join-Path $mesa 'bin/libNIR.windows.x86_64.lib'
if (-not [IO.File]::Exists($nirLibrary)) {
    throw [IO.FileNotFoundException]::new('The Godot MSVC x64 Mesa NIR library is missing.', $nirLibrary)
}
$arguments = @(
    '-Q', 'platform=windows', 'target=template_release', 'arch=x86_64',
    'module_mono_enabled=yes', 'd3d12=yes', 'lto=none', 'debug_symbols=no',
    'accesskit=no', 'angle=no', "mesa_libs=$mesa", 'agility_sdk_path=',
    '-j', "$Jobs"
)
if ($BuildCache) {
    $cachePath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($BuildCache)
    $arguments += "cache_path=$cachePath"
}
Set-PrototypeSource $source $PatchFile
Build-PrototypeTemplate $source $scons $arguments
