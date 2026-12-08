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
    [ValidateSet('Release', 'Editor')][string] $Target = 'Release',
    [string] $EditorPackage,
    [string] $OutputDirectory,
    [ValidateRange(1, 32)][int] $Jobs = 6
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$engineRevision = 'ed1daf0bf001b61586d9930840f2f1394092c079'
$patches = @('godot_startup_status.patch', 'godot_voyage_rendering.patch', 'godot_shader_baker_cache.patch') | ForEach-Object { Join-Path $PSScriptRoot $_ }
$project = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
if (!$OutputDirectory) { $OutputDirectory = Join-Path $project '.godot/native-startup' }
$outputRoot = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
$template = Join-Path $outputRoot 'templates/watcher-windows-release.exe'

function Invoke-Checked([string] $Executable, [string[]] $Arguments) {
    & $Executable @Arguments
    if ($LASTEXITCODE -ne 0) { throw "$Executable exited with code $LASTEXITCODE." }
}

function Assert-EnginePatches([string] $Source) {
    $previousIndex = $env:GIT_INDEX_FILE
    $expectedIndex = Join-Path ([IO.Path]::GetTempPath()) "watcher-engine-$([Guid]::NewGuid()).index"
    try {
        $env:GIT_INDEX_FILE = $expectedIndex
        Invoke-Checked git @('-C', $Source, 'read-tree', 'HEAD')
        foreach ($patch in $patches) {
            Invoke-Checked git @('-C', $Source, 'apply', '--cached', '--unidiff-zero', $patch)
        }
        $expectedChanges = @(Invoke-Checked git @('-C', $Source, 'diff', '--cached', '--name-only', 'HEAD'))
        Assert-PatchedFiles $Source $expectedChanges
    } finally {
        $env:GIT_INDEX_FILE = $previousIndex
        if (Test-Path -LiteralPath $expectedIndex) { Remove-Item -LiteralPath $expectedIndex }
    }
}

function Assert-PatchedFiles([string] $Source, [string[]] $Paths) {
    $index = @(Invoke-Checked git (@('-C', $Source, 'ls-files', '--stage', '--') + $Paths))
    $expected = @{}
    foreach ($entry in $index) {
        $metadata, $path = $entry -split "`t", 2
        $expected[$path] = ($metadata -split ' ')[1]
    }
    $hashes = @($Paths | & git -C $Source hash-object --stdin-paths)
    if ($LASTEXITCODE -ne 0 -or $hashes.Count -ne $Paths.Count) { throw 'Could not hash the patched Godot files.' }
    for ($i = 0; $i -lt $Paths.Count; $i++) {
        if ($hashes[$i] -cne $expected[$Paths[$i]]) { throw "Godot checkout differs from the Watcher patches at $($Paths[$i])." }
    }
}

function Set-EngineSource([string] $Source) {
    $revision = Invoke-Checked git @('-C', $Source, 'rev-parse', 'HEAD')
    if ($revision -cne $engineRevision) { throw "Use a dedicated Godot checkout at $engineRevision." }
    foreach ($patch in $patches) {
        & git -C $Source apply --unidiff-zero --reverse --check $patch 2>$null
        if ($LASTEXITCODE -eq 0) { continue }
        Invoke-Checked git @('-C', $Source, 'apply', '--unidiff-zero', '--check', $patch)
        Invoke-Checked git @('-C', $Source, 'apply', '--unidiff-zero', $patch)
    }
    Assert-EnginePatches $Source
    foreach ($file in @('watcher_startup_status.cpp', 'watcher_startup_status.h')) {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot "status/$file") -Destination (Join-Path $Source "platform/windows/$file")
    }
}

function Build-NativeEngine([string] $Source, [string] $Python, [string[]] $Arguments) {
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
$buildTarget = if ($Target -eq 'Editor') { 'editor' } else { 'template_release' }
if ($Target -eq 'Editor' -and !$EditorPackage) { throw 'Provide the matching official .NET editor package with -EditorPackage.' }
$buildArguments = $scons + @('-Q', 'platform=windows', "target=$buildTarget", 'arch=x86_64',
    'module_mono_enabled=yes', 'd3d12=yes', 'lto=none', 'debug_symbols=no', 'accesskit=yes', 'angle=yes',
    "mesa_libs=$mesa", "accesskit_sdk_path=$accessKit", "angle_libs=$angle", 'agility_sdk_path=', '-j', "$Jobs")
if ($BuildCache) {
    $cachePath = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($BuildCache)
    $buildArguments += "cache_path=$cachePath"
}

Set-EngineSource $source
Build-NativeEngine $source $python $buildArguments
if ($Target -eq 'Editor') {
    . (Join-Path $project 'tools/godot_runtime.ps1')
    $version = Get-GodotSdkVersion (Join-Path $project 'watcher.csproj')
    $package = "Godot_v$version-stable_mono_win64"
    $official = (Resolve-Path -LiteralPath $EditorPackage).Path
    Assert-GodotPackage $official $package
    $editor = Join-Path $outputRoot "editor/$package"
    New-Item -ItemType Directory -Path $editor -Force | Out-Null
    Copy-Item -LiteralPath (Join-Path $official 'GodotSharp') -Destination $editor -Recurse -Force
    $built = Join-Path $source 'bin/godot.windows.editor.x86_64.mono'
    Copy-Item -LiteralPath "$built.exe" -Destination (Join-Path $editor "$package.exe")
    Copy-Item -LiteralPath "$built.console.exe" -Destination (Join-Path $editor "${package}_console.exe")
    Assert-GodotPackage $editor $package
    Set-Content -Encoding utf8 -LiteralPath (Join-Path $editor '.installed') -Value $engineRevision
    $registration = Join-Path $project '.godot/native-startup/editor-package.txt'
    New-Item -ItemType Directory -Path (Split-Path -Parent $registration) -Force | Out-Null
    Set-Content -Encoding utf8 -LiteralPath $registration -Value $editor
    $editor
    return
}
New-Item -ItemType Directory -Path (Split-Path -Parent $template) -Force | Out-Null
$built = Join-Path $source 'bin/godot.windows.template_release.x86_64.mono.exe'
Copy-Item -LiteralPath $built -Destination $template
$template
