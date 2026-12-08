#requires -Version 7.2
[CmdletBinding()]
param([string] $OutputDirectory = (Join-Path $PSScriptRoot "../.godot/shader-bundle-test-$([guid]::NewGuid().ToString('N'))"))

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$tools = Join-Path $PSScriptRoot '../tools'
. (Join-Path $tools 'opening_shader_cache_data.ps1')

function Assert-Test([bool] $Condition, [string] $Message) {
    if (-not $Condition) { throw [InvalidOperationException]::new($Message) }
}

function Assert-BundleRejected([scriptblock] $Action, [string] $Output, [string] $Message) {
    $failure = ''
    try { & $Action } catch [IO.InvalidDataException] { $failure = $_.Exception.Message }
    Assert-Test ($failure.Contains($Message)) "Expected '$Message', got '$failure'."
    Assert-Test (-not (Test-Path -LiteralPath $Output)) "Rejected bundle was published at '$Output'."
    $parent = [IO.Path]::GetDirectoryName($Output)
    $partial = [IO.Path]::GetFileName($Output) + '.partial-*'
    Assert-Test (@(Get-ChildItem -LiteralPath $parent -Directory -Filter $partial).Count -eq 0) 'Rejected bundle left its staging directory.'
}

function New-TestShaderPath([string] $Family) {
    "$Family/$('1' * 64)/$('2' * 40).d3d12.cache"
}

function New-TestShader([byte[]] $Tags) {
    $writer = [IO.BinaryWriter]::new([IO.MemoryStream]::new())
    try {
        $writer.Write([uint32] $shaderContainerMagic)
        $writer.Write([uint32] $shaderContainerVersion)
        $writer.Write([uint32] $Tags.Count)
        foreach ($tag in $Tags) {
            if ($tag -eq 0) { $writer.Write([uint32] 0); continue }
            $writer.Write([uint32] ($shaderVariantHeaderSize + 1))
            $writer.Write([uint32] $shaderVariantMagic)
            $writer.Write([uint32] $shaderVariantVersion)
            $writer.Write([uint32] $shaderVariantD3D12)
            $writer.Write([byte] $tag)
        }
        return ,$writer.BaseStream.ToArray()
    } finally {
        $writer.Dispose()
    }
}

function Write-TestPackEntry([IO.BinaryWriter] $Writer, [string] $Path, [byte[]] $Data, [long] $Offset) {
    $name = [Text.Encoding]::UTF8.GetBytes($Path)
    $padding = (4 - $name.Length % 4) % 4
    $Writer.Write([uint32] ($name.Length + $padding))
    $Writer.Write($name)
    $Writer.Write([byte[]]::new($padding))
    $Writer.Write([uint64] $Offset)
    $Writer.Write([uint64] $Data.Length)
    $Writer.Write([Security.Cryptography.MD5]::HashData($Data))
    $Writer.Write([uint32] 0)
}

function New-TestPack([string] $Path, [string] $BakedPath, [byte[]] $BakedBytes, [byte[]] $OtherBytes) {
    $fileBase = 112
    $writer = [IO.BinaryWriter]::new([IO.File]::Open($Path, 'CreateNew'))
    try {
        foreach ($word in 0x43504447, 4, 4, 7, 2, 2) { $writer.Write([uint32] $word) }
        $writer.Write([uint64] $fileBase)
        $writer.Write([uint64] ($fileBase + $BakedBytes.Length + $OtherBytes.Length))
        $writer.Write([byte[]]::new($fileBase - $writer.BaseStream.Position))
        $writer.Write($BakedBytes)
        $writer.Write($OtherBytes)
        $writer.Write([uint32] 2)
        Write-TestPackEntry $writer $BakedPath $BakedBytes 0
        Write-TestPackEntry $writer 'res://ordinary.bin' $OtherBytes $BakedBytes.Length
    } finally {
        $writer.Dispose()
    }
}

function Read-TestPack([string] $Path) {
    $reader = [IO.BinaryReader]::new([IO.File]::OpenRead($Path))
    try {
        $reader.BaseStream.Position = 24
        $fileBase = $reader.ReadUInt64()
        $reader.BaseStream.Position = $reader.ReadUInt64()
        $count = $reader.ReadUInt32()
        $entries = @{}
        for ($i = 0; $i -lt $count; $i++) {
            $name = [Text.Encoding]::UTF8.GetString($reader.ReadBytes($reader.ReadUInt32())).TrimEnd([char] 0)
            $offset = $reader.ReadUInt64()
            $size = $reader.ReadUInt64()
            $reader.BaseStream.Position += 20
            $next = $reader.BaseStream.Position
            $reader.BaseStream.Position = $fileBase + $offset
            $entries[$name] = @{ bytes = $reader.ReadBytes($size); offset = $offset }
            $reader.BaseStream.Position = $next
        }
        $entries
    } finally {
        $reader.Dispose()
    }
}

function New-TestCapture([string] $Directory, [string] $Id, [System.Collections.IDictionary] $Build, [hashtable] $Shaders) {
    $run = "$Id-1"
    $logs = Join-Path $Directory "runs/$run"
    [void] [IO.Directory]::CreateDirectory($logs)
    'D3D12 12_0 - Forward+ - Using Device #0: fixture' | Set-Content -LiteralPath (Join-Path $logs 'stdout.log')
    Write-OpeningJson (Join-Path $Directory $openingAuditReport) ([ordered]@{
        id = $Id; phase = 'release'; run = $run; timedOut = $false; exitCode = 0
    })
    $cache = Join-Path $Directory $openingCacheDirectory
    foreach ($key in $Shaders.Keys) {
        $path = Join-Path $cache $key
        [void] [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($path))
        [IO.File]::WriteAllBytes($path, $Shaders[$key])
    }
    $manifest = Join-Path $Directory $openingCaptureName
    Write-OpeningJson $manifest ([ordered]@{
        schemaVersion = $openingSchemaVersion; build = $Build; audit = Get-OpeningAudit $Directory $Id
        containers = @(Get-OpeningCacheInventory $cache)
    })
    $manifest
}

$output = Get-OpeningOutputPath $OutputDirectory @()
$editor = Join-Path $output 'editor'
$editorTools = Join-Path $editor 'tools'
[void] [IO.Directory]::CreateDirectory($editorTools)
[IO.File]::WriteAllText((Join-Path $editor 'project.godot'), 'config_version=5')
foreach ($file in 'bundle_opening_shader_cache.ps1', 'opening_shader_cache_data.ps1') {
    Copy-Item -LiteralPath (Join-Path $tools $file) -Destination $editorTools
}
$bundle = Join-Path $editorTools 'bundle_opening_shader_cache.ps1'
$source = Join-Path $output 'graphical'
$assembly = Join-Path $source $openingAssemblyPath
[void] [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($assembly))
[IO.File]::WriteAllText((Join-Path $source $openingExecutableName), 'fixture-executable')
[IO.File]::WriteAllText($assembly, 'fixture-assembly')
$bakedPath = $openingCachePrefix + (New-TestShaderPath 'BakedShaderRD')
$baked = New-TestShader @(4, 5)
$ordinary = [byte[]] @(6, 7, 8)
New-TestPack (Join-Path $source $openingPackName) $bakedPath $baked $ordinary

$build = Get-OpeningBuildIdentity $source
$routePath = New-TestShaderPath 'RouteShaderRD'
$aliasPath = New-TestShaderPath 'AliasShaderRD'
$repeatPath = New-TestShaderPath 'RepeatShaderRD'
$legacyVariant = New-TestShader @(17, 18)
$openingVariant = New-TestShader @(19, 20)
$legacy = New-TestCapture (Join-Path $output 'legacy') $openingLegacyAuditId $build @{
    $routePath = New-TestShader @(9, 0)
    $repeatPath = $legacyVariant
}
$opening = New-TestCapture (Join-Path $output 'opening') 'release-boot-input' $build @{
    $routePath = New-TestShader @(0, 10)
    $aliasPath = New-TestShader @(9, 10)
    $repeatPath = $openingVariant
    (New-TestShaderPath 'BakedShaderRD') = New-TestShader @(11, 5)
}
$editorRoute = Join-Path $editor ($openingCachePrefix + $routePath)
[void] [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($editorRoute))
[IO.File]::WriteAllBytes($editorRoute, (New-TestShader @(16, 0)))
$baseline = Join-Path $output 'baseline'
& $bundle -ReleaseDirectory $source -CaptureManifest $legacy -BaselineReleaseDirectory $source -OutputDirectory $baseline
Assert-Test ((Get-OpeningFileHash (Join-Path $editor $bakedPath)) -eq (Get-OpeningByteHash $baked)) 'The baked shader was not synced to F5.'
$first = Join-Path $output 'first'
$second = Join-Path $output 'second'
& $bundle -ReleaseDirectory $source -CaptureManifest @($legacy, $opening) -BaselineReleaseDirectory $baseline -OutputDirectory $first
Assert-Test ((Get-OpeningFileHash $editorRoute) -eq (Get-OpeningByteHash (New-TestShader @(16, 10)))) 'F5 sync did not preserve and complete the local variants.'
$editorTimestamp = [datetime]::new(2020, 1, 1, 0, 0, 0, [DateTimeKind]::Utc)
[IO.File]::SetLastWriteTimeUtc($editorRoute, $editorTimestamp)
& $bundle -ReleaseDirectory $source -CaptureManifest @($opening, $legacy) -BaselineReleaseDirectory $baseline -OutputDirectory $second
Assert-Test ([IO.File]::GetLastWriteTimeUtc($editorRoute) -eq $editorTimestamp) 'F5 sync rewrote unchanged variants.'
$firstPack = Join-Path $first $openingPackName
Assert-Test ((Get-OpeningFileHash $firstPack) -eq (Get-OpeningFileHash (Join-Path $second $openingPackName))) 'Capture order changed the PCK.'
Assert-Test ((Get-OpeningFileHash (Join-Path $first $openingReportName)) -eq (Get-OpeningFileHash (Join-Path $second $openingReportName))) 'Capture order changed its manifest.'
$packed = Read-TestPack $firstPack
$route = $packed[$openingCachePrefix + $routePath]
$alias = $packed[$openingCachePrefix + $aliasPath]
Assert-Test ((Get-OpeningByteHash $route.bytes) -eq (Get-OpeningByteHash (New-TestShader @(9, 10)))) 'Merged container lost a captured variant.'
Assert-Test ($alias.offset -eq $route.offset) 'Identical ShaderRD payloads were stored twice.'
$canonical = @(Get-OpeningOrdinalPaths @((Get-OpeningByteHash $legacyVariant), (Get-OpeningByteHash $openingVariant)))[0]
Assert-Test ((Get-OpeningByteHash $packed[$openingCachePrefix + $repeatPath].bytes) -eq $canonical) 'Repeated variants did not select the canonical bytes.'
Assert-Test ((Get-OpeningByteHash $packed[$bakedPath].bytes) -eq (Get-OpeningByteHash $baked)) 'A baked shader changed.'
Assert-Test ((Get-OpeningByteHash $packed['res://ordinary.bin'].bytes) -eq (Get-OpeningByteHash $ordinary)) 'An ordinary resource changed.'

$rejected = Join-Path $output 'rejected'
Assert-BundleRejected {
    & $bundle -ReleaseDirectory $source -CaptureManifest $opening -BaselineReleaseDirectory $baseline -OutputDirectory $rejected
} $rejected "Include an exact-build '$openingLegacyAuditId'"
$wrongBuild = [ordered]@{} + $build
$wrongBuild.dllSha256 = '0' * 64
$wrongPath = New-TestShaderPath 'WrongBuildShaderRD'
$wrong = New-TestCapture (Join-Path $output 'wrong') $openingLegacyAuditId $wrongBuild @{ $wrongPath = New-TestShader @(9, 0) }
Assert-BundleRejected {
    & $bundle -ReleaseDirectory $source -CaptureManifest $wrong -BaselineReleaseDirectory $baseline -OutputDirectory $rejected
} $rejected 'Incompatible Windows Voyage build (dllSha256)'
Assert-Test (-not (Test-Path -LiteralPath (Join-Path $editor ($openingCachePrefix + $wrongPath)))) 'An incompatible build seeded F5.'
$mutated = Join-Path (Split-Path -Parent $opening) "$openingCacheDirectory/$routePath"
[IO.File]::WriteAllBytes($mutated, (New-TestShader @(0, 13)))
Assert-BundleRejected {
    & $bundle -ReleaseDirectory $source -CaptureManifest @($legacy, $opening) -BaselineReleaseDirectory $baseline -OutputDirectory $rejected
} $rejected 'Shader container changed after capture'
$extra = Join-Path $source 'large-companion.bin'
$stream = [IO.File]::Open($extra, 'CreateNew')
try { $stream.SetLength(257MB) } finally { $stream.Dispose() }
try {
    Assert-BundleRejected {
        & $bundle -ReleaseDirectory $source -CaptureManifest $legacy -BaselineReleaseDirectory $baseline -OutputDirectory $rejected
    } $rejected 'Complete bundle growth'
} finally {
    Remove-Item -LiteralPath $extra
}
"Opening shader bundling checks passed in $output"
