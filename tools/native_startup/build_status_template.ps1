#requires -Version 7.2
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string] $GodotSource,
    [Parameter(Mandatory)][string] $PythonExecutable,
    [Parameter(Mandatory)][string] $MesaDirectory,
    [Parameter(Mandatory)][string] $AccessKitDirectory,
    [Parameter(Mandatory)][string] $AngleDirectory,
    [string] $PythonPackageDirectory,
    [string] $BuildCache,
    [ValidateRange(1, 32)][int] $Jobs = 6
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$engineRevision = 'ed1daf0bf001b61586d9930840f2f1394092c079'
$patch = Join-Path $PSScriptRoot 'godot_startup_status.patch'
$project = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$template = Join-Path $project '.godot/native-startup/templates/watcher-windows-release.exe'

function Invoke-Checked([string] $Executable, [string[]] $Arguments) {
    & $Executable @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$Executable exited with code $LASTEXITCODE." }
}

function Set-EngineSource([string] $Source) {
    $revision = Invoke-Checked git @('-C', $Source, 'rev-parse', 'HEAD')
    if ($revision -cne $engineRevision) { throw "Use a dedicated Godot checkout at $engineRevision." }
    $diff = @(Invoke-Checked git @('-C', $Source, 'diff', '--no-ext-diff', '--no-color', '--binary', '--unified=0', 'HEAD'))
    if ($diff.Count -eq 0) {
        Invoke-Checked git @('-C', $Source, 'apply', '--unidiff-zero', '--check', $patch)
        Invoke-Checked git @('-C', $Source, 'apply', '--unidiff-zero', $patch)
    } elseif (($diff -join "`n") -cne ((Get-Content -Encoding utf8 -LiteralPath $patch) -join "`n")) {
        throw 'Godot checkout contains tracked changes beyond the Watcher startup status patch.'
    }
    foreach ($file in @('watcher_startup_status.cpp', 'watcher_startup_status.h')) {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot "status/$file") -Destination (Join-Path $Source "platform/windows/$file")
    }
}

function Build-ReleaseTemplate([string] $Source, [string] $Python, [string[]] $Arguments) {
    $process = [Diagnostics.Process]::GetCurrentProcess()
    $priority = $process.PriorityClass
    Push-Location -LiteralPath $Source
    try {
        $process.PriorityClass = 'BelowNormal'
        Invoke-Checked $Python $Arguments
    } finally {
        Pop-Location
        $process.PriorityClass = $priority
        $process.Dispose()
    }
}

$source = (Resolve-Path -LiteralPath $GodotSource).Path
$python = (Resolve-Path -LiteralPath $PythonExecutable).Path
$mesa = (Resolve-Path -LiteralPath $MesaDirectory).Path
$accessKit = (Resolve-Path -LiteralPath $AccessKitDirectory).Path
$angle = (Resolve-Path -LiteralPath $AngleDirectory).Path
foreach ($dependency in @((Join-Path $mesa 'bin/libNIR.windows.x86_64.lib'),
        (Join-Path $accessKit 'include/accesskit.h'), (Join-Path $angle 'libANGLE.windows.x86_64.lib'))) {
    if (!(Test-Path -LiteralPath $dependency -PathType Leaf)) { throw "Missing Windows template dependency $dependency." }
}
$scons = @('-m', 'SCons')
if ($PythonPackageDirectory) {
    $packages = (Resolve-Path -LiteralPath $PythonPackageDirectory).Path
    $scons = @('-c', 'import runpy,sys; sys.path.insert(0,sys.argv.pop(1)); runpy.run_module("SCons",run_name="__main__")', $packages)
}
$buildArguments = $scons + @('-Q', 'platform=windows', 'target=template_release', 'arch=x86_64',
    'module_mono_enabled=yes', 'd3d12=yes', 'lto=none', 'debug_symbols=no', 'accesskit=yes', 'angle=yes',
    "mesa_libs=$mesa", "accesskit_sdk_path=$accessKit", "angle_libs=$angle", 'agility_sdk_path=', '-j', "$Jobs")
if ($BuildCache) {
    $cachePath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($BuildCache)
    $buildArguments += "cache_path=$cachePath"
}

Set-EngineSource $source
Build-ReleaseTemplate $source $python $buildArguments
New-Item -ItemType Directory -Path (Split-Path -Parent $template) -Force | Out-Null
$built = Join-Path $source 'bin/godot.windows.template_release.x86_64.mono.exe'
Copy-Item -LiteralPath $built -Destination $template
$template
