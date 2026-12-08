[CmdletBinding()]
param(
    [string] $SourceProjectDirectory,
    [string] $TargetProjectDirectory = (Get-Location).Path,
    [ValidatePattern('^[0-9]+$')][string] $PresetHash,
    [switch] $SkipExportedResources,
    [switch] $SkipProjectShaderCache,
    [switch] $CopyOnly,
    [switch] $Force
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'godot_runtime.ps1')
. (Join-Path $PSScriptRoot 'opening_shader_cache_data.ps1')

$cacheEncoding = [Text.UTF8Encoding]::new($false, $true)
$editorMarkerName = '.watcher-editor-sha256'
$bakerPlatformPath = 'Windows/d3d12'
$exportBakerPath = "shader_baker/$bakerPlatformPath"

function Resolve-SeedProject([string] $Directory) {
    $project = (Resolve-Path -LiteralPath $Directory).ProviderPath
    if (-not [IO.File]::Exists((Join-Path $project 'project.godot'))) {
        throw [IO.FileNotFoundException]::new("Expected project.godot in '$project'.")
    }
    return $project
}

function Get-SeedEditorSha256([string] $Project) {
    $version = Get-GodotSdkVersion (Join-Path $Project 'watcher.csproj')
    $packageName = "Godot_v$version-stable_mono_win64"
    $editor = Resolve-GodotEditor $Project $packageName
    $directory = $editor.Directory
    if (!$editor.IsCustom) {
        if (-not [IO.File]::Exists((Join-Path $directory '.installed'))) { $directory = Get-GodotSource $packageName }
        Assert-GodotPackage $directory $packageName
    }
    Get-GodotEditorExeSha256 $directory $packageName
}

function Assert-OrdinaryCachePath([string] $Path, [bool] $Directory) {
    if (-not (Test-Path -LiteralPath $Path)) { return }
    $attributes = [IO.File]::GetAttributes($Path)
    if (($attributes -band [IO.FileAttributes]::ReparsePoint) -or
        [bool]($attributes -band [IO.FileAttributes]::Directory) -ne $Directory) {
        throw [IO.InvalidDataException]::new("Unexpected cache entry '$Path'.")
    }
}

function Get-SeedCacheDirectory([string] $Root, [string] $RelativePath) {
    if (!$RelativePath) { return $Root }
    $path = $Root
    foreach ($part in $RelativePath -split '[/\\]') {
        $path = Join-Path $path $part
        Assert-OrdinaryCachePath $path $true
    }
    return $path
}

function Get-SeedPresetHashes([string] $Source, [string] $Requested) {
    if ($Requested) { return $Requested }
    if ([IO.Directory]::Exists($Source)) {
        Get-ChildItem -LiteralPath $Source -Directory -Force |
            Where-Object { $_.Name -cmatch '^[0-9]+$' } | Sort-Object Name | Select-Object -ExpandProperty Name
    }
}

function Save-SeedTextFile([string] $Path, [string] $Text, [switch] $KeepExisting) {
    Assert-OrdinaryCachePath $Path $false
    $partial = Get-GodotArtifactStagingPath $Path
    try {
        [IO.File]::WriteAllText($partial, $Text, $cacheEncoding)
        $null = Publish-GodotArtifact $partial $Path -KeepExisting:$KeepExisting
    } finally {
        [IO.File]::Delete($partial)
    }
}

function Get-SeedEditorMarker([string] $Directory) {
    $marker = Join-Path $Directory $editorMarkerName
    Assert-OrdinaryCachePath $marker $false
    if ([IO.File]::Exists($marker)) { return [IO.File]::ReadAllText($marker, $cacheEncoding).Trim() }
}

function Assert-SeedEditorMarker([string] $Directory, [string] $EditorSha256) {
    $recorded = Get-SeedEditorMarker $Directory
    if ($null -ne $recorded -and $recorded -ne $EditorSha256) {
        throw [IO.InvalidDataException]::new("Editor SHA-256 mismatch in '$Directory/$editorMarkerName'. Expected '$EditorSha256', found '$recorded'.")
    }
}

function Set-SeedEditorMarker([string] $Directory, [string] $EditorSha256) {
    if ($null -eq (Get-SeedEditorMarker $Directory)) {
        Save-SeedTextFile (Join-Path $Directory $editorMarkerName) "$EditorSha256`n" -KeepExisting
    }
    Assert-SeedEditorMarker $Directory $EditorSha256
}

function Get-SeedShaderFiles([string] $Directory) {
    if (-not [IO.Directory]::Exists($Directory)) { return }
    foreach ($entry in Get-ChildItem -LiteralPath $Directory -Force) {
        if ($entry.Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw [IO.InvalidDataException]::new("Unexpected link in shader cache '$($entry.FullName)'.")
        }
        if ($entry.PSIsContainer) {
            Get-SeedShaderFiles $entry.FullName
        } elseif ($entry.Name.EndsWith('.d3d12.cache', [StringComparison]::OrdinalIgnoreCase)) {
            $entry.FullName
        }
    }
}

function Add-SeedShaderInventory([hashtable] $Inventory, [string] $Directory) {
    $prefixLength = $Directory.Length + 1
    foreach ($path in Get-SeedShaderFiles $Directory) {
        $null = Read-OpeningVariantLayout ([IO.File]::ReadAllBytes($path)) $path
        $Inventory[$path.Substring($prefixLength)] = $path
    }
}

function Copy-SeedShaders([hashtable] $Inventory, [string] $Directory) {
    foreach ($relative in $Inventory.Keys) {
        $destination = Join-Path $Directory $relative
        if ($destination -eq $Inventory[$relative]) { continue }
        $null = Get-SeedCacheDirectory $Directory ([IO.Path]::GetDirectoryName($relative))
        Assert-OrdinaryCachePath $destination $false
        Copy-GodotArtifact $Inventory[$relative] $destination -CopyOnly:$CopyOnly
    }
}

function Get-ExportSourcePath([string] $Project, [string] $ResourcePath) {
    if ($ResourcePath -cnotmatch '^res://([^/\\:]+/)*[^/\\:]+$' -or $ResourcePath -match '(^|/)\.{1,2}(/|$)') {
        throw [IO.InvalidDataException]::new("Invalid export cache resource path '$ResourcePath'.")
    }
    return Join-Path $Project $ResourcePath.Substring('res://'.Length)
}

function Get-ExportSavedFileName([string] $ResourcePath, [string] $Hash) {
    $prefix = "res://.godot/exported/$Hash/"
    if ($ResourcePath.StartsWith($prefix, [StringComparison]::Ordinal)) {
        $name = $ResourcePath.Substring($prefix.Length)
        if ($name -cmatch '^export-.+\.(scn|res)$' -and $name.IndexOfAny([IO.Path]::GetInvalidFileNameChars()) -lt 0) {
            return $name
        }
    }
    throw [IO.InvalidDataException]::new("Invalid saved export cache path '$ResourcePath'.")
}

function Get-ExportResourceMd5([string] $Path) {
    $md5 = (Get-FileHash -LiteralPath $Path -Algorithm MD5).Hash.ToLowerInvariant()
    $import = "$Path.import"
    if ([IO.File]::Exists($import)) {
        # Godot concatenates two hex digests, each of which covers only one file.
        $md5 += (Get-FileHash -LiteralPath $import -Algorithm MD5).Hash.ToLowerInvariant()
    }
    return $md5
}

function Add-ExportIndexEntry([hashtable] $Index, [string] $Line, [string] $Source, [string] $Target, [string] $Hash) {
    $fields = $Line.Split([string[]]@('::'), [StringSplitOptions]::None)
    if ($fields.Count -ne 4 -or $fields[2] -cnotmatch '^[0-9]+$' -or
        $fields[1] -cnotmatch '^(?<fileMd5>(?:[0-9a-f]{32}){1,2})(?:\|[0-9a-f]{32})?$') {
        throw [IO.InvalidDataException]::new("Invalid export index entry in '$Source/file_cache': '$Line'.")
    }
    $fileMd5 = $Matches.fileMd5
    $targetFile = Get-ExportSourcePath $Target $fields[0]
    if (-not [IO.File]::Exists($targetFile) -or (Get-ExportResourceMd5 $targetFile) -cne $fileMd5) {
        $Index.SkippedChanged++
        return
    }
    if ($fields[3]) {
        $saved = Get-ExportSavedFileName $fields[3] $Hash
        $artifact = Join-Path $Source $saved
        Assert-OrdinaryCachePath $artifact $false
        if (-not [IO.File]::Exists($artifact)) {
            $Index.SkippedMissing++
            return
        }
        $Index.Artifacts.Add($artifact)
    }
    $modified = [DateTimeOffset]([IO.File]::GetLastWriteTimeUtc($targetFile))
    $fields[2] = $modified.ToUnixTimeSeconds().ToString([Globalization.CultureInfo]::InvariantCulture)
    $Index.Lines.Add(($fields -join '::'))
}

function Get-ExportIndex([string] $Source, [string] $Target, [string] $Hash) {
    $path = Join-Path $Source 'file_cache'
    Assert-OrdinaryCachePath $path $false
    if (-not [IO.File]::Exists($path)) { return }
    $index = @{
        Lines = [Collections.Generic.List[string]]::new()
        Artifacts = [Collections.Generic.List[string]]::new()
        SkippedChanged = 0
        SkippedMissing = 0
    }
    foreach ($line in [IO.File]::ReadAllLines($path, $cacheEncoding)) {
        Add-ExportIndexEntry $index $line $Source $Target $Hash
    }
    return $index
}

function Get-SeedPreset([string] $Hash, [string] $SourceExported, [string] $TargetExported, [string] $TargetProject, [string] $Digest) {
    $source = Get-SeedCacheDirectory $SourceExported $Hash
    $target = Get-SeedCacheDirectory $TargetExported $Hash
    Assert-SeedEditorMarker $source $Digest
    $recorded = Get-SeedEditorMarker $target
    $replace = $null -ne $recorded -and $recorded -ne $Digest
    if ($replace -and !$Force) {
        throw [IO.InvalidDataException]::new("Editor SHA-256 mismatch in '$target/$editorMarkerName'. Use -Force to rebuild this target export directory.")
    }
    $index = $null
    if (!$SkipExportedResources -and $source -ne $target) { $index = Get-ExportIndex $source $TargetProject $Hash }
    return @{ Source = $source; Target = $target; Replace = $replace; Index = $index }
}

function Install-SeedExportIndex([hashtable] $Index, [string] $Directory, [hashtable] $Statistics) {
    if ($null -eq $Index) { return }
    foreach ($source in $Index.Artifacts) {
        $target = Join-Path $Directory ([IO.Path]::GetFileName($source))
        Assert-OrdinaryCachePath $target $false
        # The export name depends on the resource path, so later exports may rewrite it.
        $null = Copy-GodotArtifact $source $target -CopyOnly
    }
    $text = $Index.Lines -join "`n"
    if ($Index.Lines.Count -gt 0) { $text += "`n" }
    Save-SeedTextFile (Join-Path $Directory 'file_cache') $text
    $Statistics.ExportedResourceHits += $Index.Artifacts.Count
    $Statistics.RetainedIndexEntries += $Index.Lines.Count
    $Statistics.SkippedChangedResources += $Index.SkippedChanged
    $Statistics.SkippedMissingExportedResources += $Index.SkippedMissing
}

function Get-SeedBakerGroup([string] $Line, [string] $Path, [bool] $HasInputs) {
    if ($HasInputs) {
        $fields = $Line.Split([char] 9)
        if ($fields.Count -ne 4 -or $fields[0] -cnotmatch '^res://' -or
            $fields[1] -cnotmatch '^(?:[0-9a-f]{32}){1,2}(?:\|[0-9a-f]{32})?$' -or
            ($fields[2] -and $fields[3] -cnotmatch '^[01]*1[01]*$') -or (!$fields[2] -and $fields[3])) {
            throw [IO.InvalidDataException]::new("Invalid ShaderBaker export input in '$Path': '$Line'.")
        }
        return $fields[2]
    }
    $parts = $Line.Split('|')
    if ($parts.Count -gt 2 -or ($parts.Count -eq 2 -and $parts[1] -cnotmatch '^[01]+$')) {
        throw [IO.InvalidDataException]::new("Invalid shader baker index entry in '$Path': '$Line'.")
    }
    $parts[0]
}

function Get-ShaderBakerIndex([string] $SourceBaker, [hashtable] $Shaders) {
    $path = Join-Path $SourceBaker 'file_cache'
    Assert-OrdinaryCachePath $path $false
    if (-not [IO.File]::Exists($path)) { return }
    $lines = [Collections.Generic.List[string]]::new()
    $complete = $true
    $sourceLines = [IO.File]::ReadAllLines($path, $cacheEncoding)
    $hasInputs = $sourceLines.Length -gt 0 -and $sourceLines[0] -ceq 'watcher-shader-groups-v3'
    $start = [int] $hasInputs
    if ($hasInputs) { $lines.Add($sourceLines[0]) }
    for ($i = $start; $i -lt $sourceLines.Length; $i++) {
        $line = $sourceLines[$i]
        if ([string]::IsNullOrWhiteSpace($line)) { continue }
        $relative = Get-SeedBakerGroup $line $path $hasInputs
        if ($hasInputs -and !$relative) { $lines.Add($line); continue }
        if ([IO.Path]::IsPathRooted($relative) -or $relative -match '[:|]|(^|[/\\])\.{1,2}([/\\]|$)' -or
            -not $relative.EndsWith('.d3d12.cache', [StringComparison]::OrdinalIgnoreCase)) {
            throw [IO.InvalidDataException]::new("Invalid shader baker path in '$path': '$relative'.")
        }
        $key = $relative.Replace('/', [IO.Path]::DirectorySeparatorChar)
        if ($Shaders.ContainsKey($key)) { $lines.Add($line) } else { $complete = $false }
    }
    return @{ Lines = $lines; Complete = $complete }
}

function Install-SeedBakerIndex([hashtable] $BakerIndex, [string] $BakerDirectory) {
    if ($null -eq $BakerIndex -or !$BakerIndex.Complete -or $BakerIndex.Lines.Count -eq 0) { return }
    $text = ($BakerIndex.Lines -join "`n") + "`n"
    Save-SeedTextFile (Join-Path $BakerDirectory 'file_cache') $text
}

function Install-SeedPresetContents([hashtable] $Preset, [string] $Directory, [hashtable] $Shaders, [string] $Digest, [hashtable] $Statistics) {
    [void][IO.Directory]::CreateDirectory($Directory)
    Set-SeedEditorMarker $Directory $Digest
    $baker = Get-SeedCacheDirectory $Directory $exportBakerPath
    foreach ($method in Copy-SeedShaders $Shaders $baker) {
        if ($method -eq 'HardLink') { $Statistics.ShaderBakerHardLinks++ } else { $Statistics.ShaderBakerCopies++ }
    }
    $bakerIndex = Get-ShaderBakerIndex (Get-SeedCacheDirectory $Preset.Source $exportBakerPath) $Shaders
    Install-SeedBakerIndex $bakerIndex $baker
    if ($null -ne $bakerIndex -and $bakerIndex.Complete) {
        Install-SeedExportIndex $Preset.Index $Directory $Statistics
    }
}

function Install-SeedPreset([hashtable] $Preset, [hashtable] $Shaders, [string] $Digest, [hashtable] $Statistics) {
    if (-not $Preset.Replace) {
        Install-SeedPresetContents $Preset $Preset.Target $Shaders $Digest $Statistics
        return
    }

    $staging = Get-GodotArtifactStagingPath $Preset.Target
    $previous = Get-GodotArtifactStagingPath $Preset.Target
    $published = $false
    try {
        Install-SeedPresetContents $Preset $staging $Shaders $Digest $Statistics
        [IO.Directory]::Move($Preset.Target, $previous)
        [IO.Directory]::Move($staging, $Preset.Target)
        $published = $true
    } finally {
        if ([IO.Directory]::Exists($staging)) { [IO.Directory]::Delete($staging, $true) }
        if ($published) {
            [IO.Directory]::Delete($previous, $true)
        } elseif ([IO.Directory]::Exists($previous) -and -not [IO.Directory]::Exists($Preset.Target)) {
            [IO.Directory]::Move($previous, $Preset.Target)
        }
    }
}

$timer = [Diagnostics.Stopwatch]::StartNew()
$target = Resolve-SeedProject $TargetProjectDirectory
$main = Get-MainRepositoryRoot $target
if (!$SourceProjectDirectory) { $SourceProjectDirectory = $main }
$source = Resolve-SeedProject $SourceProjectDirectory
$digest = Get-SeedEditorSha256 $source
if ($source -ne $target) {
    $targetDigest = Get-SeedEditorSha256 $target
    if ($digest -ne $targetDigest) {
        throw [IO.InvalidDataException]::new("Cannot seed between different Godot editors. '$source' uses '$digest' and '$target' uses '$targetDigest'.")
    }
}

$sourceCache = Get-SeedCacheDirectory $source '.godot'
$targetCache = Get-SeedCacheDirectory $target '.godot'
[void][IO.Directory]::CreateDirectory($targetCache)
$seedLock = Open-GodotInstallLock (Join-Path $targetCache '.watcher-seed-export.lock')
try {
    $sourceExported = Get-SeedCacheDirectory $sourceCache 'exported'
    $targetExported = Get-SeedCacheDirectory $targetCache 'exported'
    $presets = @(foreach ($hash in Get-SeedPresetHashes $sourceExported $PresetHash) {
        Get-SeedPreset $hash $sourceExported $targetExported $target $digest
    })
    $stats = @{
        ElapsedMilliseconds = 0
        Presets = $presets.Count
        ShaderBakerHardLinks = 0
        ShaderBakerCopies = 0
        ExportedResourceHits = 0
        RetainedIndexEntries = 0
        SkippedChangedResources = 0
        SkippedMissingExportedResources = 0
        ProjectShaderCacheContainers = 0
        SharedShaderBakerContainers = 0
    }
    $sharedRoot = Get-SharedShaderBakerDirectory $main $digest
    $sharedRelativePath = $sharedRoot.Substring($main.TrimEnd('\', '/').Length + 1)
    $shared = Get-SeedCacheDirectory $main "$sharedRelativePath/$bakerPlatformPath"
    $shaders = @{}
    Add-SeedShaderInventory $shaders $shared
    foreach ($preset in $presets) {
        Add-SeedShaderInventory $shaders (Get-SeedCacheDirectory $preset.Source $exportBakerPath)
    }
    $projectShaders = @{}
    if (!$SkipProjectShaderCache -and $source -ne $target) {
        Add-SeedShaderInventory $projectShaders (Get-SeedCacheDirectory $sourceCache 'shader_cache')
    }

    # Complete validation before adopting unmarked caches or publishing any artifacts.
    foreach ($preset in $presets) {
        if ([IO.Directory]::Exists($preset.Source)) { Set-SeedEditorMarker $preset.Source $digest }
    }
    $stats.SharedShaderBakerContainers = @(Copy-SeedShaders $shaders $shared).Count
    foreach ($preset in $presets) { Install-SeedPreset $preset $shaders $digest $stats }
    if ($projectShaders.Count -gt 0) {
        $stats.ProjectShaderCacheContainers = @(Copy-SeedShaders $projectShaders (Get-SeedCacheDirectory $targetCache 'shader_cache')).Count
    }
    $stats.ElapsedMilliseconds = $timer.ElapsedMilliseconds
    [pscustomobject]$stats
} finally {
    $seedLock.Dispose()
}
