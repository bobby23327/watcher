param(
    [Parameter(Mandatory)] [string] $ReleaseDirectory,
    [Parameter(Mandatory)] [string] $ShaderCacheDirectory,
    [Parameter(Mandatory)] [string] $OutputDirectory
)

$ErrorActionPreference = 'Stop'
$cachePrefix = '.godot/shader_cache/'

function Read-PackIndex([IO.BinaryReader] $Reader) {
    $stream = $Reader.BaseStream
    if ($Reader.ReadUInt32() -ne 0x43504447 -or $Reader.ReadUInt32() -ne 4) {
        throw [IO.InvalidDataException]::new('Expected a Godot 4.7 PCK v4 file.')
    }
    $stream.Position = 20
    if ($Reader.ReadUInt32() -ne 2) {
        throw [IO.InvalidDataException]::new('Expected one unencrypted, non-sparse PCK.')
    }
    $base = $Reader.ReadUInt64()
    $index = $Reader.ReadUInt64()
    $stream.Position = $index
    $count = $Reader.ReadUInt32()
    $indexEntries = $stream.Position
    $paths = [Collections.Generic.HashSet[string]]::new([StringComparer]::Ordinal)
    for ($i = 0; $i -lt $count; $i++) {
        $path = [Text.Encoding]::UTF8.GetString($Reader.ReadBytes($Reader.ReadInt32())).TrimEnd([char]0)
        if ($path.StartsWith('res://', [StringComparison]::Ordinal)) { $path = $path.Substring(6) }
        [void] $paths.Add($path)
        $stream.Position += 36
    }
    $stream.Position = $indexEntries
    return @{
        Offset = $index; FileBase = $base; Count = $count; Paths = $paths
        Bytes = $Reader.ReadBytes([int] ($stream.Length - $indexEntries))
    }
}

function Find-NewContainers([string] $CacheRoot, [Collections.Generic.HashSet[string]] $Existing) {
    Get-ChildItem -LiteralPath $CacheRoot -File -Recurse -Filter '*.d3d12.cache' | Sort-Object FullName | ForEach-Object {
        $relative = [IO.Path]::GetRelativePath($CacheRoot, $_.FullName).Replace('\', '/')
        $path = $cachePrefix + $relative
        if ($relative -notmatch '^[^/]+/[a-f0-9]{64}/[a-f0-9]{40}\.d3d12\.cache$') {
            throw [IO.InvalidDataException]::new("Unexpected ShaderRD cache path: $relative")
        }
        if (-not $Existing.Contains($path)) {
            @{ Path = $path; Source = $_.FullName }
        }
    }
}

function Pad-File([IO.BinaryWriter] $Writer, [int] $Alignment) {
    $padding = ($Alignment - $Writer.BaseStream.Position % $Alignment) % $Alignment
    $Writer.Write([byte[]]::new([int] $padding))
}

function Write-Container([IO.BinaryWriter] $Pack, [IO.BinaryWriter] $Index, [uint64] $FileBase, [hashtable] $Entry) {
    $path = [Text.Encoding]::UTF8.GetBytes($Entry.Path)
    $bytes = [IO.File]::ReadAllBytes($Entry.Source)
    if ($bytes.Length -lt 12 -or [Text.Encoding]::ASCII.GetString($bytes, 0, 4) -ne 'GDSC') {
        throw [IO.InvalidDataException]::new("Invalid ShaderRD container: $($Entry.Source)")
    }
    $padding = (4 - $path.Length % 4) % 4
    $Index.Write([uint32] ($path.Length + $padding))
    $Index.Write($path)
    $Index.Write([byte[]]::new($padding))
    $Index.Write([uint64] ($Pack.BaseStream.Position - $FileBase))
    $Index.Write([uint64] $bytes.Length)
    $Index.Write([Security.Cryptography.MD5]::HashData($bytes))
    $Index.Write([uint32] 0)
    $Pack.Write($bytes)
    Pad-File $Pack 32
}

function Write-Pack([IO.Stream] $InputPack, [string] $Target, [hashtable] $Index, [hashtable[]] $Entries) {
    $out = [IO.File]::Open($Target, [IO.FileMode]::CreateNew, [IO.FileAccess]::ReadWrite)
    $pack = [IO.BinaryWriter]::new($out)
    $directory = [IO.MemoryStream]::new()
    $newEntries = [IO.BinaryWriter]::new($directory)
    try {
        $InputPack.Position = 0
        $InputPack.CopyTo($out)
        $out.Position = $Index.Offset
        foreach ($entry in $Entries) {
            Write-Container $pack $newEntries $Index.FileBase $entry
        }
        $indexOffset = $out.Position
        $pack.Write([uint32] ($Index.Count + $Entries.Length))
        $pack.Write($Index.Bytes)
        $pack.Write($directory.ToArray())
        $out.SetLength($out.Position)
        $out.Position = 32
        $pack.Write([uint64] $indexOffset)
    } finally {
        $newEntries.Dispose()
        $pack.Dispose()
    }
}

$build = (Resolve-Path -LiteralPath $ReleaseDirectory).ProviderPath
$cache = (Resolve-Path -LiteralPath $ShaderCacheDirectory).ProviderPath
if (-not (Test-Path -LiteralPath (Join-Path $build 'data_watcher_windows_x86_64/watcher.dll') -PathType Leaf)) {
    throw [IO.FileNotFoundException]::new('Expected a complete Windows Voyage .NET Release export.')
}
$destination = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($OutputDirectory)
if ($destination.StartsWith($build + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase) -or
    (Test-Path -LiteralPath $destination)) {
    throw [IO.IOException]::new('Choose a new output directory outside the source Release bundle.')
}
$packName = 'watcher.pck'
$inputPack = [IO.BinaryReader]::new([IO.File]::OpenRead((Join-Path $build $packName)))
try {
    $index = Read-PackIndex $inputPack
    $entries = @(Find-NewContainers $cache $index.Paths)
    if ($entries.Count -eq 0) {
        throw [IO.InvalidDataException]::new('The supplied cache contains no additional D3D12 shader containers.')
    }
    $staging = "$destination.partial-$([guid]::NewGuid().ToString('N'))"
    [void] [IO.Directory]::CreateDirectory($staging)
    Write-Pack $inputPack.BaseStream (Join-Path $staging $packName) $index $entries
    Get-ChildItem -LiteralPath $build -Force | Where-Object Name -ne $packName |
        Copy-Item -Destination $staging -Recurse
    [IO.Directory]::Move($staging, $destination)
    "Packed $($entries.Count) D3D12 ShaderRD containers into $destination"
} finally {
    $inputPack.Dispose()
}
