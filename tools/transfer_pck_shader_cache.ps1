[CmdletBinding(DefaultParameterSetName = 'Output')]
param(
    [Parameter(Mandatory)] [string] $SourceReleaseDirectory,
    [Parameter(Mandatory)] [string] $TargetReleaseDirectory,
    [Parameter(Mandatory, ParameterSetName = 'Output')] [string] $OutputDirectory,
    [Parameter(Mandatory, ParameterSetName = 'InPlace')] [switch] $InPlace,
    [switch] $AllowDifferentExecutable,
    [ValidatePattern('^[0-9a-fA-F]{64}$')] [string] $ExpectedSourcePckSha256
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'shader_cache_container.ps1')

# Keep directory parsing and the bulk file copy in compiled code on both PowerShell runtimes.
if (-not ('WatcherTools.PckShaderTransfer' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace WatcherTools
{
    public static class PckShaderTransfer
    {
        private const uint PackMagic = 0x43504447;
        private const uint PackVersion = 4;
        private const uint RelativeFileBase = 2;
        private const int HeaderSize = 104;
        private const int DirectoryPointer = 32;
        private const int PathAlignment = 4;
        private const int DigestSize = 16;
        private const int EntryMetadataSize = 2 * sizeof(ulong) + DigestSize + sizeof(uint);
        private const int EditorDataAlignment = 16;
        private const int TransferDataAlignment = 32;
        private const int BufferSize = 1024 * 1024;
        private const string CachePrefix = ".godot/shader_cache/";
        private const uint ShaderMagic = 0x43534447;
        private const uint ShaderVersion = 4;
        private const int ShaderHeaderSize = 3 * sizeof(uint);
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);

        public sealed class Result
        {
            public int SourceContainers { get; internal set; }
            public int AddedContainers { get; internal set; }
            public int MergedContainers { get; internal set; }
            public int FilledVariantSlots { get; internal set; }
            public int PreservedContainers { get; internal set; }
            public int ReusedPayloads { get; internal set; }
            public long PackBytes { get; internal set; }
            public bool Written { get; internal set; }
        }

        private sealed class Payload
        {
            public readonly long Offset;
            public readonly long Size;
            public readonly byte[] Digest;

            public Payload(long offset, long size, byte[] digest)
            {
                Offset = offset;
                Size = size;
                Digest = digest;
            }
        }

        private sealed class Entry
        {
            public readonly string Name;
            public readonly string Path;
            public Payload Data;

            public Entry(string name, string path, Payload data)
            {
                Name = name;
                Path = path;
                Data = data;
            }
        }

        private sealed class Index
        {
            public readonly long FileBase;
            public readonly long DirectoryOffset;
            public readonly List<Entry> Entries = new List<Entry>();
            public readonly Dictionary<string, Entry> ByPath = new Dictionary<string, Entry>(StringComparer.Ordinal);

            public Index(long fileBase, long directoryOffset)
            {
                FileBase = fileBase;
                DirectoryOffset = directoryOffset;
            }

            public void Add(Entry entry)
            {
                if (ByPath.ContainsKey(entry.Path))
                    throw new InvalidDataException("Duplicate PCK resource '" + entry.Path + "'.");
                ByPath.Add(entry.Path, entry);
                Entries.Add(entry);
            }

            public IEnumerable<Entry> ShaderEntries()
            {
                return Entries.Where(entry => entry.Path.StartsWith(CachePrefix, StringComparison.Ordinal)
                    && entry.Path.EndsWith(".d3d12.cache", StringComparison.Ordinal))
                    .OrderBy(entry => entry.Data.Offset);
            }
        }

        private static BinaryReader OpenPack(string path)
        {
            return new BinaryReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, BufferSize));
        }

        private static Index ReadIndex(BinaryReader reader)
        {
            Stream stream = reader.BaseStream;
            if (stream.Length < HeaderSize || reader.ReadUInt32() != PackMagic || reader.ReadUInt32() != PackVersion
                || reader.ReadUInt32() != 4 || reader.ReadUInt32() != 7)
                throw new InvalidDataException("Expected a Godot 4.7 PCK v4 file.");
            reader.ReadUInt32(); // Engine patch version.
            if (reader.ReadUInt32() != RelativeFileBase)
                throw new InvalidDataException("Expected an unencrypted, non-sparse PCK with relative file offsets.");

            ulong fileBase = reader.ReadUInt64();
            ulong directoryOffset = reader.ReadUInt64();
            if (fileBase < HeaderSize || fileBase % EditorDataAlignment != 0 || fileBase > directoryOffset
                || directoryOffset % EditorDataAlignment != 0 || directoryOffset > (ulong)(stream.Length - sizeof(uint)))
                throw new InvalidDataException("Invalid PCK data or directory offset.");
            Index index = new Index((long)fileBase, (long)directoryOffset);
            stream.Position = index.DirectoryOffset;
            uint count = reader.ReadUInt32();
            long minEntrySize = sizeof(uint) + PathAlignment + EntryMetadataSize;
            if (count > (stream.Length - stream.Position) / minEntrySize)
                throw new InvalidDataException("Invalid PCK directory count.");
            for (uint i = 0; i < count; i++)
                index.Add(ReadEntry(reader, index));
            if (stream.Position != stream.Length)
                throw new InvalidDataException("Unexpected data after the PCK directory.");
            return index;
        }

        private static Entry ReadEntry(BinaryReader reader, Index index)
        {
            Stream stream = reader.BaseStream;
            uint length = reader.ReadUInt32();
            if (length == 0 || length > int.MaxValue || length % PathAlignment != 0
                || length > stream.Length - stream.Position - EntryMetadataSize)
                throw new InvalidDataException("Invalid PCK path length.");
            byte[] nameBytes = reader.ReadBytes((int)length);
            string name = Utf8.GetString(nameBytes).TrimEnd('\0');
            string path = name.StartsWith("res://", StringComparison.Ordinal) ? name.Substring(6) : name;
            if (Padding(Utf8.GetByteCount(name), PathAlignment) != length - Utf8.GetByteCount(name)
                || path.IndexOfAny(new[] { '\0', '\\', ':' }) >= 0
                || path.Split('/').Any(part => part == "" || part == "." || part == ".."))
                throw new InvalidDataException("Invalid PCK resource path '" + name + "'.");

            ulong relativeOffset = reader.ReadUInt64();
            ulong size = reader.ReadUInt64();
            byte[] digest = reader.ReadBytes(DigestSize);
            uint flags = reader.ReadUInt32();
            ulong dataSize = (ulong)(index.DirectoryOffset - index.FileBase);
            if (flags != 0 || relativeOffset % EditorDataAlignment != 0
                || relativeOffset > dataSize || size > dataSize - relativeOffset)
                throw new InvalidDataException("Invalid PCK payload for '" + path + "'.");
            return new Entry(name, path, new Payload(index.FileBase + (long)relativeOffset, (long)size, digest));
        }

        private static byte[] ReadContainer(BinaryReader reader, Entry entry, MD5 md5)
        {
            if (entry.Data.Size > int.MaxValue)
                throw new InvalidDataException("Oversized ShaderRD container '" + entry.Path + "'.");
            reader.BaseStream.Position = entry.Data.Offset;
            byte[] bytes = reader.ReadBytes((int)entry.Data.Size);
            if (bytes.LongLength != entry.Data.Size || !md5.ComputeHash(bytes).SequenceEqual(entry.Data.Digest))
                throw new InvalidDataException("PCK MD5 checksum mismatch for '" + entry.Path + "'.");
            return bytes;
        }

        private static ArraySegment<byte>[] ReadVariants(byte[] bytes, string path, Func<byte[], int, int, bool> validate)
        {
            if (bytes.Length < ShaderHeaderSize || BitConverter.ToUInt32(bytes, 0) != ShaderMagic
                || BitConverter.ToUInt32(bytes, sizeof(uint)) != ShaderVersion)
                throw new InvalidDataException("Expected a Godot 4.7 ShaderRD v4 container in '" + path + "'.");
            uint count = BitConverter.ToUInt32(bytes, 2 * sizeof(uint));
            if (count == 0 || count > (bytes.Length - ShaderHeaderSize) / sizeof(uint))
                throw new InvalidDataException("Invalid ShaderRD variant count in '" + path + "'.");
            ArraySegment<byte>[] variants = new ArraySegment<byte>[count];
            int offset = ShaderHeaderSize;
            for (int i = 0; i < variants.Length; i++)
            {
                if (bytes.Length - offset < sizeof(uint))
                    throw new InvalidDataException("Missing ShaderRD variant length in '" + path + "'.");
                uint length = BitConverter.ToUInt32(bytes, offset);
                offset += sizeof(uint);
                if (length == 0)
                    continue;
                if (length > bytes.Length - offset || !validate(bytes, offset, (int)length))
                    throw new InvalidDataException("Invalid D3D12 ShaderRD variant in '" + path + "'.");
                variants[i] = new ArraySegment<byte>(bytes, offset, (int)length);
                offset += (int)length;
            }
            if (offset != bytes.Length)
                throw new InvalidDataException("Unexpected bytes after ShaderRD variants in '" + path + "'.");
            if (!variants.Any(item => item.Count > 0))
                throw new InvalidDataException("Empty D3D12 ShaderRD container in '" + path + "'.");
            return variants;
        }

        private static byte[] WriteVariants(ArraySegment<byte>[] variants)
        {
            int size = checked(ShaderHeaderSize + variants.Length * sizeof(uint) + variants.Sum(item => item.Count));
            byte[] bytes = new byte[size];
            using (MemoryStream stream = new MemoryStream(bytes))
            using (BinaryWriter writer = new BinaryWriter(stream))
            {
                writer.Write(ShaderMagic);
                writer.Write(ShaderVersion);
                writer.Write((uint)variants.Length);
                foreach (ArraySegment<byte> item in variants)
                {
                    writer.Write((uint)item.Count);
                    if (item.Count != 0)
                        writer.Write(item.Array, item.Offset, item.Count);
                }
                return bytes;
            }
        }

        private static int FillVariants(string path, ArraySegment<byte>[] target, ArraySegment<byte>[] source)
        {
            if (target.Length != source.Length)
                throw new InvalidDataException("Incompatible ShaderRD variant counts for '" + path + "'.");
            int filled = 0;
            for (int i = 0; i < target.Length; i++)
            {
                if (target[i].Count != 0 || source[i].Count == 0)
                    continue;
                target[i] = source[i];
                filled++;
            }
            return filled;
        }

        private static int Padding(long position, int alignment)
        {
            return (int)((alignment - position % alignment) % alignment);
        }

        private static void WriteEntry(BinaryWriter writer, Entry entry, long fileBase)
        {
            byte[] path = Utf8.GetBytes(entry.Name);
            int padding = Padding(path.Length, PathAlignment);
            writer.Write((uint)(path.Length + padding));
            writer.Write(path);
            writer.Write(new byte[padding]);
            writer.Write((ulong)(entry.Data.Offset - fileBase));
            writer.Write((ulong)entry.Data.Size);
            writer.Write(entry.Data.Digest);
            writer.Write(0u);
        }

        private static void CopyPrefix(Stream input, Stream output, long bytes)
        {
            input.Position = 0;
            byte[] buffer = new byte[BufferSize];
            while (bytes != 0)
            {
                int read = input.Read(buffer, 0, (int)Math.Min(buffer.Length, bytes));
                if (read == 0)
                    throw new EndOfStreamException("Target PCK ended while copying its data.");
                output.Write(buffer, 0, read);
                bytes -= read;
            }
        }

        private sealed class TransferWriter : IDisposable
        {
            private readonly string stagingPath;
            private readonly BinaryReader target;
            private readonly Index index;
            private readonly SHA256 sha256;
            private readonly MD5 md5;
            private readonly Func<byte[], int, int, bool> validateVariant;
            private readonly Dictionary<string, Payload> payloads = new Dictionary<string, Payload>(StringComparer.Ordinal);
            private readonly Dictionary<string, string> targetHashes = new Dictionary<string, string>(StringComparer.Ordinal);
            private BinaryWriter writer;
            public readonly Result Report = new Result();

            public TransferWriter(string stagingPath, BinaryReader target, Index index, SHA256 sha256, MD5 md5,
                                  Func<byte[], int, int, bool> validateVariant)
            {
                this.stagingPath = stagingPath;
                this.target = target;
                this.index = index;
                this.sha256 = sha256;
                this.md5 = md5;
                this.validateVariant = validateVariant;
                foreach (Entry entry in index.ShaderEntries())
                {
                    byte[] bytes = ReadContainer(target, entry, md5);
                    ReadVariants(bytes, entry.Path, validateVariant);
                    string hash = Hash(bytes);
                    targetHashes.Add(entry.Path, hash);
                    payloads[hash] = entry.Data;
                }
            }

            private string Hash(byte[] bytes)
            {
                return Convert.ToBase64String(sha256.ComputeHash(bytes));
            }

            public void Transfer(BinaryReader source, Entry entry)
            {
                byte[] bytes = ReadContainer(source, entry, md5);
                ArraySegment<byte>[] variants = ReadVariants(bytes, entry.Path, validateVariant);
                string hash = Hash(bytes);
                Report.SourceContainers++;
                Entry existing;
                if (!index.ByPath.TryGetValue(entry.Path, out existing))
                {
                    index.Add(new Entry(entry.Path, entry.Path, Append(bytes, hash, entry.Data.Digest)));
                    Report.AddedContainers++;
                    return;
                }
                if (hash != targetHashes[entry.Path])
                {
                    ArraySegment<byte>[] targetVariants = ReadVariants(ReadContainer(target, existing, md5), entry.Path, validateVariant);
                    int filled = FillVariants(entry.Path, targetVariants, variants);
                    if (filled > 0)
                    {
                        byte[] merged = WriteVariants(targetVariants);
                        existing.Data = Append(merged, Hash(merged), md5.ComputeHash(merged));
                        Report.MergedContainers++;
                        Report.FilledVariantSlots += filled;
                        return;
                    }
                }
                Report.PreservedContainers++;
            }

            private Payload Append(byte[] bytes, string hash, byte[] digest)
            {
                Payload payload;
                if (payloads.TryGetValue(hash, out payload))
                {
                    Report.ReusedPayloads++;
                    return payload;
                }
                Start(index.DirectoryOffset);
                PadData();
                payload = new Payload(writer.BaseStream.Position, bytes.LongLength, digest);
                writer.Write(bytes);
                payloads.Add(hash, payload);
                return payload;
            }

            private void Start(long copyBytes)
            {
                if (writer != null)
                    return;
                writer = new BinaryWriter(new FileStream(stagingPath, FileMode.CreateNew, FileAccess.ReadWrite,
                    FileShare.None, BufferSize));
                CopyPrefix(target.BaseStream, writer.BaseStream, copyBytes);
            }

            private void PadData()
            {
                writer.Write(new byte[Padding(writer.BaseStream.Position, TransferDataAlignment)]);
            }

            public void Finish(bool copyUnchanged)
            {
                if (Report.SourceContainers == 0)
                    throw new InvalidDataException("Source PCK contains no D3D12 ShaderRD containers.");
                Report.PackBytes = target.BaseStream.Length;
                if (Report.AddedContainers == 0 && Report.MergedContainers == 0)
                {
                    if (copyUnchanged)
                        Start(target.BaseStream.Length);
                }
                else
                {
                    Start(index.DirectoryOffset);
                    PadData();
                    long directory = writer.BaseStream.Position;
                    writer.Write((uint)index.Entries.Count);
                    foreach (Entry entry in index.Entries)
                        WriteEntry(writer, entry, index.FileBase);
                    writer.BaseStream.Position = DirectoryPointer;
                    writer.Write((ulong)directory);
                }
                if (writer != null)
                    ValidateStaging();
            }

            private void ValidateStaging()
            {
                writer.Flush();
                FileStream output = (FileStream)writer.BaseStream;
                output.Flush(true);
                output.Position = 0;
                using (BinaryReader reader = new BinaryReader(output, Utf8, true))
                {
                    Index staged = ReadIndex(reader);
                    if (staged.Entries.Count != index.Entries.Count)
                        throw new InvalidDataException("Staged PCK directory count differs from the transfer.");
                    foreach (Entry entry in staged.Entries)
                    {
                        Payload expected = index.ByPath[entry.Path].Data;
                        if (entry.Data.Offset != expected.Offset || entry.Data.Size != expected.Size
                            || !entry.Data.Digest.SequenceEqual(expected.Digest))
                            throw new InvalidDataException("Staged PCK differs for '" + entry.Path + "'.");
                    }
                }
                Report.PackBytes = output.Length;
                Report.Written = true;
            }

            public void Dispose()
            {
                if (writer != null)
                    writer.Dispose();
            }
        }

        public static Result Transfer(string sourcePath, string targetPath, string stagingPath, bool copyUnchanged,
                                      SHA256 sha256, string expectedSourceHash, Func<byte[], int, int, bool> validateVariant)
        {
            using (BinaryReader source = OpenPack(sourcePath))
            using (BinaryReader target = OpenPack(targetPath))
            using (MD5 md5 = MD5.Create())
            {
                if (!string.IsNullOrEmpty(expectedSourceHash))
                {
                    string hash = BitConverter.ToString(sha256.ComputeHash(source.BaseStream)).Replace("-", "");
                    if (!string.Equals(hash, expectedSourceHash, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("Baseline watcher.pck SHA-256 mismatch for '" + sourcePath + "'.");
                    source.BaseStream.Position = 0;
                }
                Index sourceIndex = ReadIndex(source);
                Index targetIndex = ReadIndex(target);
                using (TransferWriter writer = new TransferWriter(stagingPath, target, targetIndex, sha256, md5, validateVariant))
                {
                    foreach (Entry entry in sourceIndex.ShaderEntries())
                        writer.Transfer(source, entry);
                    writer.Finish(copyUnchanged);
                    return writer.Report;
                }
            }
        }
    }
}
'@
}

function Get-ReleasePath([string] $Path) {
    $item = Get-Item -LiteralPath $Path -Force
    if (-not $item.PSIsContainer -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw [IO.InvalidDataException]::new("Expected an ordinary release directory at '$Path'.")
    }
    foreach ($name in 'watcher.exe', 'watcher.pck') {
        $file = Get-Item -LiteralPath (Join-Path $item.FullName $name) -Force
        if ($file.PSIsContainer -or ($file.Attributes -band [IO.FileAttributes]::ReparsePoint) -or $file.Length -eq 0) {
            throw [IO.InvalidDataException]::new("Expected a nonempty release file '$($file.FullName)'.")
        }
    }
    $item.FullName
}

function Get-TransferOutputPath([string] $Path, [string[]] $Inputs) {
    $full = $ExecutionContext.SessionState.Path.GetUnresolvedProviderPathFromPSPath($Path).TrimEnd([char[]] '/\')
    foreach ($inputPath in $Inputs) {
        $prefix = $inputPath.TrimEnd([char[]] '/\') + [IO.Path]::DirectorySeparatorChar
        if ($full -eq $inputPath -or $full.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) {
            throw [ArgumentException]::new("Choose a new output directory outside '$inputPath'.")
        }
    }
    if (Test-Path -LiteralPath $full) { throw [IO.IOException]::new("Output already exists at '$full'.") }
    $full
}

function Copy-TransferCompanions([string] $From, [string] $To, [string[]] $Omit) {
    foreach ($item in Get-ChildItem -LiteralPath $From -Force) {
        if ($item.Name -in $Omit) { continue }
        if ($item.Attributes -band [IO.FileAttributes]::ReparsePoint) {
            throw [IO.InvalidDataException]::new("Unexpected link in release '$($item.FullName)'.")
        }
        $destination = Join-Path $To $item.Name
        if ($item.PSIsContainer) {
            [void] [IO.Directory]::CreateDirectory($destination)
            Copy-TransferCompanions $item.FullName $destination @()
        } else {
            [IO.File]::Copy($item.FullName, $destination)
        }
    }
}

function Get-TransferExecutableHash([string] $Release) {
    $exe = [IO.FileStream]::new((Join-Path $Release 'watcher.exe'), [IO.FileMode]::Open, [IO.FileAccess]::Read,
        [IO.FileShare]::Read, 1MB, [IO.FileOptions]::SequentialScan)
    try { [BitConverter]::ToString($sha256.ComputeHash($exe)).Replace('-', '').ToLowerInvariant() }
    finally { $exe.Dispose() }
}

function Publish-PckTransfer([string] $Source, [string] $Target, [string] $Output) {
    $sourcePack = Join-Path $Source 'watcher.pck'
    $targetPack = Join-Path $Target 'watcher.pck'
    if ($InPlace) {
        $lock = [IO.FileStream]::new("$targetPack.transfer-lock", [IO.FileMode]::OpenOrCreate, [IO.FileAccess]::ReadWrite,
            [IO.FileShare]::None, 4096, [IO.FileOptions]::DeleteOnClose)
        $partial = "$targetPack.$([guid]::NewGuid().ToString('N')).tmp"
        try {
            $result = [WatcherTools.PckShaderTransfer]::Transfer($sourcePack, $targetPack, $partial, $false, $sha256,
                $ExpectedSourcePckSha256, [WatcherTools.ShaderCacheContainer]::D3D12VariantValidator)
            if ($result.Written) { [IO.File]::Replace($partial, $targetPack, [NullString]::Value) }
            return $result
        } finally {
            $lock.Dispose()
            if ([IO.File]::Exists($partial)) { [IO.File]::Delete($partial) }
        }
    }

    $staging = "$Output.partial-$([guid]::NewGuid().ToString('N'))"
    [void] [IO.Directory]::CreateDirectory($staging)
    try {
        $stagedPack = Join-Path $staging 'watcher.pck'
        $result = [WatcherTools.PckShaderTransfer]::Transfer($sourcePack, $targetPack, $stagedPack, $true, $sha256,
            $ExpectedSourcePckSha256, [WatcherTools.ShaderCacheContainer]::D3D12VariantValidator)
        $omit = @('watcher.pck')
        if ($result.AddedContainers -gt 0 -or $result.MergedContainers -gt 0) {
            $omit += 'opening-shader-cache-manifest.json', 'watcher-release-manifest.json'
        }
        Copy-TransferCompanions $Target $staging $omit
        [IO.Directory]::Move($staging, $Output)
        $result
    } finally {
        if ([IO.Directory]::Exists($staging)) {
            $item = Get-Item -LiteralPath $staging -Force
            if ($item.FullName -ne $staging -or ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {
                throw [IO.IOException]::new("Unexpected staging directory '$($item.FullName)'.")
            }
            [IO.Directory]::Delete($item.FullName, $true)
        }
    }
}

if ($PSCmdlet.ParameterSetName -eq 'InPlace' -and -not $InPlace) { throw 'Pass -InPlace or specify -OutputDirectory.' }
$clock = [Diagnostics.Stopwatch]::StartNew()
$source = Get-ReleasePath $SourceReleaseDirectory
$target = Get-ReleasePath $TargetReleaseDirectory
$output = if ($InPlace) { $target } else { Get-TransferOutputPath $OutputDirectory @($source, $target) }
$sha256 = if ($PSVersionTable.PSEdition -eq 'Desktop') { [Security.Cryptography.SHA256Cng]::new() }
else { [Security.Cryptography.SHA256]::Create() }
try {
    $sourceExe = Get-TransferExecutableHash $source
    $targetExe = Get-TransferExecutableHash $target
    if (-not $AllowDifferentExecutable -and $sourceExe -cne $targetExe) {
        throw [IO.InvalidDataException]::new("watcher.exe SHA-256 mismatch between '$source' and '$target'.")
    }
    $report = Publish-PckTransfer $source $target $output
} finally {
    $sha256.Dispose()
}
[pscustomobject] @{
    OutputDirectory = $output
    ExecutableSha256 = $targetExe
    SourceContainers = $report.SourceContainers
    AddedContainers = $report.AddedContainers
    MergedContainers = $report.MergedContainers
    FilledVariantSlots = $report.FilledVariantSlots
    PreservedContainers = $report.PreservedContainers
    ReusedPayloads = $report.ReusedPayloads
    PackBytes = $report.PackBytes
    Written = $report.Written
    ElapsedSeconds = $clock.Elapsed.TotalSeconds
}
