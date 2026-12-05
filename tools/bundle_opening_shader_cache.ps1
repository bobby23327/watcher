#requires -Version 7.2
[CmdletBinding(DefaultParameterSetName = 'Raw')]
param(
    [Parameter(Mandatory)] [string] $ReleaseDirectory,
    [Parameter(Mandatory, ParameterSetName = 'Raw')] [string] $ShaderCacheDirectory,
    [Parameter(Mandatory, ParameterSetName = 'Verified')] [string[]] $CaptureManifest,
    [Parameter(Mandatory, ParameterSetName = 'Verified')] [string] $BaselineReleaseDirectory,
    [Parameter(Mandatory, ParameterSetName = 'Editor')] [string] $EditorProjectDirectory,
    [Parameter(Mandatory, ParameterSetName = 'Raw')]
    [Parameter(Mandatory, ParameterSetName = 'Verified')] [string] $OutputDirectory
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'opening_shader_cache_data.ps1')

$packMagic = 0x43504447
$packVersion = 4
$packRelativeFileBase = 2
$packDirectoryPointer = 32
$packHeaderSize = 104
$packEntryMetadataSize = 36
$packEntryDigestSize = 16
$packPathAlignment = 4
$packDataAlignment = 32
$maxReleaseGrowth = 256MB

function Read-OpeningPackOffsets([IO.BinaryReader] $Reader) {
    $stream = $Reader.BaseStream
    if ($stream.Length -lt $packHeaderSize -or $Reader.ReadUInt32() -ne $packMagic -or $Reader.ReadUInt32() -ne $packVersion) {
        throw [IO.InvalidDataException]::new('Expected a Windows Voyage Godot 4.7 PCK v4 file.')
    }
    $major = $Reader.ReadUInt32()
    $minor = $Reader.ReadUInt32()
    $null = $Reader.ReadUInt32()
    if ($major -ne 4 -or $minor -ne 7 -or $Reader.ReadUInt32() -ne $packRelativeFileBase) {
        throw [IO.InvalidDataException]::new('Expected one unencrypted, non-sparse Godot 4.7 PCK.')
    }
    $base = $Reader.ReadUInt64()
    $directory = $Reader.ReadUInt64()
    if ($base -lt $packHeaderSize -or $base -gt $directory -or $directory -gt $stream.Length - $uint32Size) {
        throw [IO.InvalidDataException]::new('PCK header contains invalid resource offsets.')
    }
    @{ FileBase = [long] $base; Offset = [long] $directory }
}

function Read-OpeningPackEntry([IO.BinaryReader] $Reader, [hashtable] $Offsets) {
    $stream = $Reader.BaseStream
    $length = $Reader.ReadUInt32()
    if ($length -eq 0 -or $length % $packPathAlignment -ne 0 -or
        $length -gt $stream.Length - $stream.Position - $packEntryMetadataSize) {
        throw [IO.InvalidDataException]::new('Invalid PCK directory entry length.')
    }
    $path = [Text.UTF8Encoding]::new($false, $true).GetString($Reader.ReadBytes([int] $length)).TrimEnd([char] 0)
    if ($path.StartsWith('res://', [StringComparison]::Ordinal)) { $path = $path.Substring('res://'.Length) }
    $offset = $Reader.ReadUInt64()
    $size = $Reader.ReadUInt64()
    $md5 = $Reader.ReadBytes($packEntryDigestSize)
    $flags = $Reader.ReadUInt32()
    $available = $Offsets.Offset - $Offsets.FileBase
    if (-not $path -or $flags -ne 0 -or $offset -gt $available -or $size -gt $available - $offset) {
        throw [IO.InvalidDataException]::new("Invalid or unsupported PCK resource '$path'.")
    }
    @{ Path = $path; Offset = $Offsets.FileBase + [long] $offset; Size = [long] $size; MD5 = $md5 }
}

function Read-OpeningPackIndex([IO.BinaryReader] $Reader) {
    $index = Read-OpeningPackOffsets $Reader
    $stream = $Reader.BaseStream
    $stream.Position = $index.Offset
    $index.Count = $Reader.ReadUInt32()
    $start = $stream.Position
    if ($index.Count -gt ($stream.Length - $start) / ($uint32Size + $packPathAlignment + $packEntryMetadataSize)) {
        throw [IO.InvalidDataException]::new('Invalid PCK directory count.')
    }
    $index.Entries = [Collections.Generic.Dictionary[string, object]]::new([StringComparer]::Ordinal)
    $index.ShaderCount = 0
    for ($i = 0; $i -lt $index.Count; $i++) {
        $entry = Read-OpeningPackEntry $Reader $index
        if (-not $index.Entries.TryAdd($entry.Path, $entry)) {
            throw [IO.InvalidDataException]::new("Duplicate PCK resource '$($entry.Path)'.")
        }
        if ($entry.Path.StartsWith($openingCachePrefix, [StringComparison]::Ordinal) -and
            $entry.Path.Substring($openingCachePrefix.Length) -cmatch $openingCachePathPattern) { $index.ShaderCount++ }
    }
    if ($stream.Position -ne $stream.Length) { throw [IO.InvalidDataException]::new('Unexpected data after the PCK directory.') }
    $stream.Position = $start
    $index.Bytes = $Reader.ReadBytes([int] ($stream.Length - $start))
    $index
}

function Get-OpeningPriorBundle([string] $Build, [System.Collections.IDictionary] $Identity) {
    $report = Join-Path $Build $openingReportName
    if (-not (Test-Path -LiteralPath $report)) { return }
    $prior = Get-Content -LiteralPath $report -Raw | ConvertFrom-Json -AsHashtable
    if ($prior.schemaVersion -ne $openingSchemaVersion) {
        throw [IO.InvalidDataException]::new("Unsupported shader bundle manifest '$report'.")
    }
    Assert-OpeningBuildIdentity $Identity $prior.outputBuild $report
    $prior
}

function Get-OpeningContainerGroups([object[]] $Captures) {
    $groups = [Collections.Generic.Dictionary[string, object]]::new([StringComparer]::Ordinal)
    foreach ($capture in $Captures) {
        foreach ($item in $capture.Containers) {
            $path = $openingCachePrefix + $item.path
            if (-not $groups.ContainsKey($path)) { $groups[$path] = [Collections.Generic.List[object]]::new() }
            $groups[$path].Add(@{
                Source = Join-Path $capture.Directory $item.path
                SHA256 = $item.sha256
                Size = $item.bytes
                CaptureId = $capture.Evidence.id
            })
        }
    }
    return ,$groups
}

function Read-OpeningPackedContainer([IO.BinaryReader] $Reader, [hashtable] $Entry) {
    $Reader.BaseStream.Position = $Entry.Offset
    $bytes = $Reader.ReadBytes([int] $Entry.Size)
    $hash = [Security.Cryptography.MD5]::HashData($bytes)
    if ([Convert]::ToHexString($hash) -cne [Convert]::ToHexString($Entry.MD5)) {
        throw [IO.InvalidDataException]::new("PCK shader resource '$($Entry.Path)' failed its checksum.")
    }
    return ,$bytes
}

function Build-OpeningContainer([object[]] $Variants) {
    $stream = [IO.MemoryStream]::new()
    $writer = [IO.BinaryWriter]::new($stream)
    try {
        $writer.Write([uint32] $shaderContainerMagic)
        $writer.Write([uint32] $shaderContainerVersion)
        $writer.Write([uint32] $Variants.Length)
        foreach ($variant in $Variants) {
            if ($null -eq $variant) {
                $writer.Write([uint32] 0)
                continue
            }
            $writer.Write([uint32] $variant.Length)
            $writer.Write($variant.Data, $variant.Offset, $variant.Length)
        }
        return ,$stream.ToArray()
    } finally {
        $writer.Dispose()
    }
}

function Merge-OpeningVariants([object[]] $Variants, [object] $Layout, [byte[]] $Bytes, [string] $Path, [bool] $Prepacked) {
    if ($Variants.Length -ne $Layout.Count) {
        throw [IO.InvalidDataException]::new("Incompatible ShaderRD variant counts for '$Path'.")
    }
    for ($i = 0; $i -lt $Layout.Count; $i++) {
        $variant = $Layout[$i]
        if ($variant.Length -eq 0 -or $null -ne $Variants[$i]) { continue }
        if ($Prepacked) {
            throw [IO.InvalidDataException]::new("Prepacked ShaderRD resource '$Path' lacks captured variant $i.")
        }
        $Variants[$i] = @{ Data = $Bytes; Offset = $variant.Offset; Length = $variant.Length }
    }
}

function Resolve-OpeningContainer([string] $Path, [object[]] $Candidates, [byte[]] $PackedBytes) {
    $variants = $null
    if ($PackedBytes) {
        $layout = Read-OpeningVariantLayout $PackedBytes $Path
        $variants = [object[]]::new($layout.Count)
        Merge-OpeningVariants $variants $layout $PackedBytes $Path $false
    }
    # DXIL byte hashes can differ across identical captures. Keep the first populated variant by content hash.
    foreach ($candidate in $Candidates | Sort-Object -Property SHA256) {
        $bytes = [IO.File]::ReadAllBytes($candidate.Source)
        if ($bytes.Length -ne $candidate.Size -or (Get-OpeningByteHash $bytes) -cne $candidate.SHA256) {
            throw [IO.InvalidDataException]::new("Shader container changed after capture: '$($candidate.Source)'.")
        }
        $layout = Read-OpeningVariantLayout $bytes $candidate.Source
        if ($null -eq $variants) { $variants = [object[]]::new($layout.Count) }
        Merge-OpeningVariants $variants $layout $bytes $Path ($null -ne $PackedBytes)
    }
    if ($PackedBytes) { return ,$PackedBytes }
    return ,(Build-OpeningContainer $variants)
}

function Get-OpeningPadding([long] $Position, [int] $Alignment) {
    [int] (($Alignment - $Position % $Alignment) % $Alignment)
}

function Write-OpeningIndexEntry([IO.BinaryWriter] $Index, [string] $Path, [hashtable] $Payload) {
    $bytes = [Text.Encoding]::UTF8.GetBytes($Path)
    $padding = Get-OpeningPadding $bytes.Length $packPathAlignment
    $Index.Write([uint32] ($bytes.Length + $padding))
    $Index.Write($bytes)
    $Index.Write([byte[]]::new($padding))
    $Index.Write([uint64] $Payload.Offset)
    $Index.Write([uint64] $Payload.Size)
    $Index.Write($Payload.MD5)
    $Index.Write([uint32] 0)
}

function Add-OpeningPackContainer([IO.BinaryWriter] $Pack, [IO.BinaryWriter] $Directory, [hashtable] $State, [string] $Path, [object[]] $Candidates) {
    $packed = $State.Index.Entries.ContainsKey($Path)
    $existing = if ($packed) { ,(Read-OpeningPackedContainer $State.Input $State.Index.Entries[$Path]) }
    $bytes = Resolve-OpeningContainer $Path $Candidates $existing
    $hash = Get-OpeningByteHash $bytes
    if (-not $packed) {
        if (-not $State.Payloads.ContainsKey($hash)) {
            $Pack.Write([byte[]]::new((Get-OpeningPadding $Pack.BaseStream.Position $packDataAlignment)))
            $State.Payloads[$hash] = @{
                Offset = $Pack.BaseStream.Position - $State.Index.FileBase
                Size = $bytes.Length
                MD5 = [Security.Cryptography.MD5]::HashData($bytes)
            }
            $Pack.Write($bytes)
            $Pack.Write([byte[]]::new((Get-OpeningPadding $Pack.BaseStream.Position $packDataAlignment)))
        }
        Write-OpeningIndexEntry $Directory $Path $State.Payloads[$hash]
        $State.Added++
    }
    [ordered]@{
        path = $Path
        bytes = $bytes.Length
        sha256 = $hash
        prepacked = $packed
        captures = @(Get-OpeningOrdinalPaths ($Candidates.CaptureId | Select-Object -Unique))
    }
}

function Write-OpeningPackDirectory([IO.BinaryWriter] $Pack, [IO.MemoryStream] $Directory, [hashtable] $State) {
    $output = $Pack.BaseStream
    $indexOffset = $output.Position
    $Pack.Write([uint32] ($State.Index.Count + $State.Added))
    $Pack.Write($State.Index.Bytes)
    $Directory.WriteTo($output)
    $output.SetLength($output.Position)
    $output.Position = $packDirectoryPointer
    $Pack.Write([uint64] $indexOffset)
}
function Write-OpeningPack([IO.BinaryReader] $InputPack, [string] $Target, [hashtable] $Index, $Groups, [bool] $Verified) {
    $output = [IO.File]::Open($Target, [IO.FileMode]::CreateNew, [IO.FileAccess]::ReadWrite)
    $pack = [IO.BinaryWriter]::new($output)
    $directory = [IO.BinaryWriter]::new([IO.MemoryStream]::new())
    $state = @{ Index = $Index; Input = $InputPack; Added = 0; Payloads = @{} }
    try {
        $InputPack.BaseStream.Position = 0
        $InputPack.BaseStream.CopyTo($output)
        $output.Position = $Index.Offset
        $records = @(
            foreach ($path in Get-OpeningOrdinalPaths ([string[]] $Groups.Keys)) {
                if (-not $Verified -and $Index.Entries.ContainsKey($path)) { continue }
                Add-OpeningPackContainer $pack $directory $state $path $Groups[$path]
            }
        )
        if (-not $Verified -and $state.Added -eq 0) {
            throw [IO.InvalidDataException]::new('The supplied cache contains no additional D3D12 shader containers.')
        }
        Write-OpeningPackDirectory $pack $directory.BaseStream $state
        @{ Added = $state.Added; Containers = $records }
    } finally {
        $directory.Dispose()
        $pack.Dispose()
    }
}

function Get-OpeningBundleBytes([string] $Directory) {
    $bytes = 0L
    foreach ($path in Get-OpeningFiles $Directory) {
        $bytes += (Get-Item -LiteralPath (Join-Path $Directory $path) -Force).Length
    }
    $bytes
}

function Assert-OpeningBudget([long] $BundleBytes, [long] $BaselineBytes) {
    if ($BundleBytes - $BaselineBytes -gt $maxReleaseGrowth) {
        throw [IO.InvalidDataException]::new("Complete bundle growth is $($BundleBytes - $BaselineBytes) bytes. The maximum is $maxReleaseGrowth bytes.")
    }
}

function Get-OpeningBundleContainers([object[]] $Prior, [object[]] $Current) {
    $entries = [Collections.Generic.Dictionary[string, object]]::new([StringComparer]::Ordinal)
    foreach ($record in $Current) { $entries.Add($record.path, $record) }
    foreach ($record in $Prior) {
        if ($entries.ContainsKey($record.path)) {
            $new = $entries[$record.path]
            $new.captures = @(Get-OpeningOrdinalPaths (@($new.captures + $record.captures) | Select-Object -Unique))
        } else {
            $record.prepacked = $true
            $entries.Add($record.path, $record)
        }
    }
    foreach ($path in Get-OpeningOrdinalPaths ([string[]] $entries.Keys)) { $entries[$path] }
}

function Get-OpeningStagingPath([string] $Staging, [string] $Target) {
    $resolved = Resolve-OpeningDirectory $Staging
    if (-not $resolved.StartsWith("$Target.partial-", [StringComparison]::OrdinalIgnoreCase) -or
        [IO.Path]::GetDirectoryName($resolved) -ne [IO.Path]::GetDirectoryName($Target)) {
        throw [IO.IOException]::new("Unexpected release staging directory '$resolved'.")
    }
    $resolved
}

function Move-OpeningStagingDirectory([string] $Staging, [string] $Target) {
    $resolved = Get-OpeningStagingPath $Staging $Target
    $retryDeadline = [DateTime]::UtcNow.AddSeconds(3)
    $temporaryWindowsErrors = 5, 32, 33
    while ($true) {
        try {
            [IO.Directory]::Move($resolved, $Target)
            return
        } catch [IO.IOException], [UnauthorizedAccessException] {
            $errorCode = $_.Exception.GetBaseException().HResult -band 0xffff
            if ($errorCode -notin $temporaryWindowsErrors -or [DateTime]::UtcNow -ge $retryDeadline -or (Test-Path -LiteralPath $Target)) {
                throw
            }
            Start-Sleep -Milliseconds 200
        }
    }
}
function Publish-OpeningBundle([string] $Build, [string] $Target, [hashtable] $Plan) {
    $staging = "$Target.partial-$([guid]::NewGuid().ToString('N'))"
    [void] [IO.Directory]::CreateDirectory($staging)
    try {
        $result = Write-OpeningPack $Plan.Reader (Join-Path $staging $openingPackName) $Plan.Index $Plan.Groups $Plan.Verified
        Get-ChildItem -LiteralPath $Build -Force | Where-Object Name -cnotin $openingPackName, $openingReportName |
            Copy-Item -Destination $staging -Recurse -Force
        $outputBuild = Get-OpeningBuildIdentity $staging
        $expected = [ordered]@{} + $Plan.Identity
        $expected.pckSha256 = $outputBuild.pckSha256
        Assert-OpeningBuildIdentity $expected $outputBuild $staging
        $manifest = [ordered]@{
            schemaVersion = $openingSchemaVersion
            sourceBuild = $Plan.Identity
            outputBuild = $outputBuild
            baseline = $Plan.Baseline
            captures = $Plan.Evidence
            containers = @(Get-OpeningBundleContainers $Plan.PriorContainers $result.Containers)
        }
        Write-OpeningJson (Join-Path $staging $openingReportName) $manifest
        $size = Get-OpeningBundleBytes $staging
        if ($Plan.Verified) {
            Assert-OpeningBudget $size $Plan.Baseline.bytes
            Install-OpeningEditorCache $staging (Split-Path -Parent $PSScriptRoot)
        }
        Move-OpeningStagingDirectory $staging $Target
        "Packed $($result.Added) D3D12 ShaderRD containers into $Target ($size bytes)"
    } finally {
        if ([IO.Directory]::Exists($staging)) { Remove-Item -LiteralPath (Get-OpeningStagingPath $staging $Target) -Recurse -Force }
    }
}

function Install-OpeningEditorContainer([string] $Path, [byte[]] $PackedBytes) {
    [byte[]] $bytes = $PackedBytes
    if (Test-Path -LiteralPath $Path -PathType Leaf) {
        $existing = [IO.File]::ReadAllBytes($Path)
        $existingHash = Get-OpeningByteHash $existing
        if ($existingHash -ceq (Get-OpeningByteHash $PackedBytes)) { return $false }
        $layout = Read-OpeningVariantLayout $existing $Path
        $variants = [object[]]::new($layout.Count)
        Merge-OpeningVariants $variants $layout $existing $Path $false
        Merge-OpeningVariants $variants (Read-OpeningVariantLayout $PackedBytes $Path) $PackedBytes $Path $false
        $bytes = Build-OpeningContainer $variants
        if ($existingHash -ceq (Get-OpeningByteHash $bytes)) { return $false }
    }
    [void][IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($Path))
    $temporary = "$Path.$([Guid]::NewGuid()).tmp"
    try {
        [IO.File]::WriteAllBytes($temporary, $bytes)
        [IO.File]::Move($temporary, $Path, $true)
    } finally {
        if ([IO.File]::Exists($temporary)) { [IO.File]::Delete($temporary) }
    }
    return $true
}

function Install-OpeningEditorCache([string] $Build, [string] $Project) {
    if (!(Test-Path -LiteralPath (Join-Path $Project 'project.godot') -PathType Leaf)) {
        throw [IO.FileNotFoundException]::new("Expected a Godot project at '$Project'.")
    }
    $reader = [IO.BinaryReader]::new([IO.File]::OpenRead((Join-Path $Build $openingPackName)))
    try {
        $index = Read-OpeningPackIndex $reader
        if ($index.ShaderCount -eq 0) { throw 'The Windows Voyage package contains no baked D3D12 shaders.' }
        $written = 0
        foreach ($entry in $index.Entries.Values) {
            if (!$entry.Path.StartsWith($openingCachePrefix, [StringComparison]::Ordinal) -or
                $entry.Path.Substring($openingCachePrefix.Length) -cnotmatch $openingCachePathPattern) { continue }
            $path = Join-Path $Project $entry.Path
            if (Install-OpeningEditorContainer $path (Read-OpeningPackedContainer $reader $entry)) { $written++ }
        }
        Write-Host "Installed $written of $($index.ShaderCount) D3D12 ShaderRD containers into $Project."
    } finally {
        $reader.Dispose()
    }
}

$build = Resolve-OpeningDirectory $ReleaseDirectory
if ($PSCmdlet.ParameterSetName -eq 'Editor') {
    Install-OpeningEditorCache $build (Resolve-OpeningDirectory $EditorProjectDirectory)
    return
}

$verified = $PSCmdlet.ParameterSetName -eq 'Verified'
$baseline = $null
$excluded = @($build)
if ($verified) {
    $comparison = Resolve-OpeningDirectory $BaselineReleaseDirectory
    $comparisonIdentity = Get-OpeningBuildIdentity $comparison
    $baseline = [ordered]@{
        bytes = Get-OpeningBundleBytes $comparison
        pckSha256 = $comparisonIdentity.pckSha256
        maxGrowthBytes = $maxReleaseGrowth
    }
    $excluded += $comparison
    $sourceBytes = Get-OpeningBundleBytes $build
    $sourceReport = Join-Path $build $openingReportName
    if (Test-Path -LiteralPath $sourceReport -PathType Leaf) { $sourceBytes -= (Get-Item -LiteralPath $sourceReport).Length }
    Assert-OpeningBudget $sourceBytes $baseline.bytes
} else {
    $cache = Resolve-OpeningDirectory $ShaderCacheDirectory
}
$destination = Get-OpeningOutputPath $OutputDirectory $excluded
$reader = [IO.BinaryReader]::new([IO.File]::OpenRead((Join-Path $build $openingPackName)))
try {
    $index = Read-OpeningPackIndex $reader
    if ($verified -and $index.ShaderCount -eq 0) {
        throw [IO.InvalidDataException]::new('Use the graphical Windows Voyage export with the D3D12 Shader Baker enabled.')
    }
    $identity = Get-OpeningBuildIdentity $build
    $captures = if ($verified) {
        @($CaptureManifest | ForEach-Object { Get-OpeningCapture $_ $identity })
    } else {
        @(Get-OpeningRawCapture $cache)
    }
    $prior = Get-OpeningPriorBundle $build $identity
    $existingEvidence = if ($prior) { $prior.captures } else { @() }
    $priorContainers = if ($prior) { $prior.containers } else { @() }
    $newEvidence = @($captures | ForEach-Object { $_.Evidence })
    $evidence = @(@($existingEvidence) + $newEvidence | Sort-Object { $_.id }, { $_.manifestSha256 } -Unique)
    if ($verified -and $openingLegacyAuditId -cnotin ($evidence | ForEach-Object { $_.id })) {
        throw [IO.InvalidDataException]::new("Include an exact-build '$openingLegacyAuditId' capture.")
    }
    if ($verified) {
        $sameLegacyBootstrap = $build -eq $comparison -and $newEvidence.Count -eq 1 -and $newEvidence[0].id -ceq $openingLegacyAuditId
        if (-not $sameLegacyBootstrap) {
            $baselineReport = Get-OpeningPriorBundle $comparison $comparisonIdentity
            if (-not $baselineReport -or $openingLegacyAuditId -cnotin ($baselineReport.captures | ForEach-Object { $_.id })) {
                throw [IO.InvalidDataException]::new("Choose a baseline bundle with '$openingLegacyAuditId' coverage.")
            }
        }
    }
    $plan = @{
        Reader = $reader; Index = $index; Groups = Get-OpeningContainerGroups $captures
        Verified = $verified; Baseline = $baseline; Identity = $identity; Evidence = $evidence
        PriorContainers = $priorContainers
    }
    Publish-OpeningBundle $build $destination $plan
} finally {
    $reader.Dispose()
}
