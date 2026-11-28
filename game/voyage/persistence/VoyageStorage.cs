#nullable enable
using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;

public sealed class VoyageStorage
{
    public const string DefaultPath = "user://voyage.json";
    private const int MaximumSaveBytes = 64 * 1024;
    private const VoyageCoastRevision WriteVersion = VoyageCoastRevision.WindowWatch;
    internal const int CloudWallSchemaVersion = 3;
    internal const int CloudWallFormationSchemaVersion = 4;
    private static readonly TimeSpan FileGateTimeout = TimeSpan.FromSeconds(2);
    private static readonly JsonSerializerOptions Format = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters = { new JsonStringEnumConverter<VoyageSaveMooring>(allowIntegerValues: false) },
    };

    private readonly record struct Envelope(
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? SchemaVersion,
        [property: JsonRequired] VoyageCoastRevision Version,
        [property: JsonRequired] VoyageSnapshot Snapshot);

    private readonly string _primaryPath;
    private readonly string _directory;
    private readonly string _fileGateName;
    private readonly VoyageChart _chart;
    private string BackupPath => _primaryPath + ".bak";

    public VoyageStorage(string path = DefaultPath) : this(path, null) { }

    internal VoyageStorage(string path, VoyageChart? chart)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        _primaryPath = Path.GetFullPath(path.StartsWith("user://", StringComparison.Ordinal)
            ? Godot.ProjectSettings.GlobalizePath(path)
            : path);
        if (Path.EndsInDirectorySeparator(_primaryPath))
            throw new ArgumentException("The voyage storage path must name a file.", nameof(path));
        _directory = Path.GetDirectoryName(_primaryPath)
            ?? throw new ArgumentException("The voyage storage path has no parent directory.", nameof(path));
        var pathKey = OperatingSystem.IsWindows() ? _primaryPath.ToUpperInvariant() : _primaryPath;
        _fileGateName = "Watcher.Voyage." + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(pathKey)));
        _chart = chart ?? VoyageChart.Load();
    }

    public VoyageLoadResult Load()
    {
        try
        {
            using var gate = new Mutex(false, _fileGateName);
            EnterFileGate(gate);
            try { return LoadCandidates(); }
            finally { gate.ReleaseMutex(); }
        }
        catch (IOException error) { return Result(VoyageSaveSource.Primary, VoyageLoadStatus.Unavailable, null, error.Message); }
        catch (UnauthorizedAccessException error) { return Result(VoyageSaveSource.Primary, VoyageLoadStatus.Unavailable, null, error.Message); }
    }

    public void Save(VoyageSnapshot snapshot)
    {
        VoyageSnapshotValidation.ValidateStructure(snapshot);
        VoyageSnapshotValidation.ValidateChart(snapshot, _chart);
        using var gate = new Mutex(false, _fileGateName);
        EnterFileGate(gate);
        try { Write(snapshot); }
        finally { gate.ReleaseMutex(); }
    }

    private void EnterFileGate(Mutex gate)
    {
        try
        {
            if (!gate.WaitOne(FileGateTimeout))
                throw new IOException($"Another process is accessing the voyage at '{_primaryPath}'.");
        }
        catch (AbandonedMutexException)
        {
            // Ownership transfers to this process, which can validate the files left by the interrupted writer.
        }
    }

    private VoyageLoadResult LoadCandidates()
    {
        var primary = Read(VoyageSaveSource.Primary);
        if (primary.HasSnapshot) return primary;
        var backup = Read(VoyageSaveSource.Backup);
        string detail = $"{primary.Detail} {backup.Detail}";
        if (backup.HasSnapshot)
            return new(VoyageLoadStatus.RecoveredBackup, backup.Source, backup.Version, detail, backup.Snapshot);
        var failure = SelectFailure(primary, backup);
        return new(failure.Status, failure.Source, failure.Version, detail);
    }

    private void Write(VoyageSnapshot snapshot)
    {
        Directory.CreateDirectory(_directory);
        string pending = _primaryPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            WritePending(pending, snapshot);
            if (CanRotatePrimary()) File.Replace(pending, _primaryPath, BackupPath);
            else File.Move(pending, _primaryPath, overwrite: true);
        }
        finally
        {
            File.Delete(pending);
        }
    }

    private bool CanRotatePrimary()
    {
        // Recheck both files under the same gate as replacement so an earlier load cannot authorize rotation.
        var primary = Read(VoyageSaveSource.Primary);
        if (primary.RequiresProtection)
            throw new VoyageProtectedSaveException(primary.Status, primary.Detail);
        if (primary.Status == VoyageLoadStatus.Unavailable)
            throw new IOException(primary.Detail);
        if (!primary.HasSnapshot) return false;
        var backup = Read(VoyageSaveSource.Backup);
        if (backup.Status == VoyageLoadStatus.Unavailable)
            throw new IOException(backup.Detail);
        return !backup.RequiresProtection;
    }

    private static void WritePending(string path, VoyageSnapshot snapshot)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        // Older strict readers recognize this header before inspecting the expanded weather state.
        int? schema = snapshot.Environment.CloudWall switch
        {
            null => null,
            { FormationSeconds: > 0 } => CloudWallFormationSchemaVersion,
            _ => CloudWallSchemaVersion
        };
        JsonSerializer.Serialize(stream, new Envelope(schema, WriteVersion, snapshot), Format);
        if (stream.Length > MaximumSaveBytes)
            throw new InvalidDataException("The voyage snapshot exceeds its storage limit.");
        stream.Flush(flushToDisk: true);
    }

    private VoyageLoadResult Read(VoyageSaveSource source)
    {
        long? version = null;
        try { return ReadSnapshot(source, out version); }
        catch (FileNotFoundException) { return Result(source, VoyageLoadStatus.Missing, version, "No snapshot exists."); }
        catch (DirectoryNotFoundException) { return Result(source, VoyageLoadStatus.Missing, version, "No snapshot exists."); }
        catch (JsonException error) { return Result(source, VoyageLoadStatus.Invalid, version, error.Message); }
        catch (InvalidDataException error) { return Result(source, VoyageLoadStatus.Invalid, version, error.Message); }
        catch (IOException error) { return Result(source, VoyageLoadStatus.Unavailable, version, error.Message); }
        catch (UnauthorizedAccessException error) { return Result(source, VoyageLoadStatus.Unavailable, version, error.Message); }
    }

    private VoyageLoadResult ReadSnapshot(VoyageSaveSource source, out long? version)
    {
        version = null;
        var bytes = ReadBounded(PathFor(source));
        bool oversized = bytes.Length > MaximumSaveBytes;
        ReadOnlySpan<byte> json = bytes;
        if (json.StartsWith(Encoding.UTF8.Preamble)) json = json[Encoding.UTF8.Preamble.Length..];
        try { InspectVersion(json, out version); }
        catch (JsonException) when (oversized) { return OversizedCandidate(source, version); }
        if (version > (int)WriteVersion)
            return Result(source, VoyageLoadStatus.FutureVersion, version, "Snapshot was written by a newer version.");
        if (oversized) return OversizedCandidate(source, version);
        if (version is not { } number)
            throw new InvalidDataException("The voyage snapshot requires an integer version.");
        if (number != (int)VoyageCoastRevision.OriginalWatch && number != (int)WriteVersion)
            return Result(source, VoyageLoadStatus.UnsupportedVersion, number, "Unsupported snapshot version.");
        var envelope = JsonSerializer.Deserialize<Envelope>(json, Format);
        if (envelope.SchemaVersion is { } schema && schema is not (CloudWallSchemaVersion or CloudWallFormationSchemaVersion))
            return Result(source, VoyageLoadStatus.UnsupportedVersion, schema, "Unsupported snapshot schema.");
        if (envelope.Snapshot == null)
            throw new InvalidDataException("The voyage snapshot body is missing.");
        VoyageSnapshotValidation.ValidateStructure(envelope.Snapshot);
        bool formingRecord = envelope.Snapshot.Environment.CloudWall is { FormationSeconds: > 0 };
        if (formingRecord != (envelope.SchemaVersion == CloudWallFormationSchemaVersion))
            throw new InvalidDataException("The cloud-wall formation duration does not match the snapshot schema.");
        return PrepareCandidate(source, envelope);
    }

    private VoyageLoadResult OversizedCandidate(VoyageSaveSource source, long? version) => version is null
        ? Result(source, VoyageLoadStatus.OversizedUnknownVersion, null, "The snapshot exceeds the read limit and its version is unknown.")
        : Result(source, VoyageLoadStatus.Invalid, version, "The voyage snapshot exceeds its storage limit.");

    private static byte[] ReadBounded(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        var bytes = new byte[Math.Min(stream.Length, MaximumSaveBytes + 1)];
        stream.ReadExactly(bytes);
        return bytes;
    }

    private static void InspectVersion(ReadOnlySpan<byte> json, out long? version)
    {
        version = null;
        // Check the bounded header separately because newer schemas can add fields and exceed the current size limit.
        var reader = new Utf8JsonReader(json, isFinalBlock: false, state: default);
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return;
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            bool legacyKey = reader.ValueTextEquals("version"u8);
            bool schemaKey = reader.ValueTextEquals("schemaVersion"u8);
            if (!reader.Read()) return;
            if ((legacyKey || schemaKey) && reader.TokenType == JsonTokenType.Number && reader.TryGetInt64(out long number))
            {
                if (legacyKey) version = number;
                if (number > (legacyKey ? (int)WriteVersion : CloudWallFormationSchemaVersion))
                {
                    version = number;
                    return;
                }
            }
            if (!reader.TrySkip()) return;
        }
    }

    private VoyageLoadResult PrepareCandidate(VoyageSaveSource source, Envelope envelope)
    {
        var migrated = WatchCoastMigration.Restore(envelope.Snapshot, envelope.Version, _chart.HomeBerth);
        try { VoyageSnapshotValidation.ValidateChart(migrated, _chart); }
        catch (InvalidDataException error)
        {
            return Result(source, VoyageLoadStatus.InvalidContent, (int)envelope.Version, error.Message);
        }
        return Result(source, VoyageLoadStatus.Loaded, (int)envelope.Version, "Snapshot is recoverable.", migrated);
    }

    private VoyageLoadResult Result(VoyageSaveSource source, VoyageLoadStatus status, long? version, string detail,
        VoyageSnapshot? snapshot = null)
    {
        string revision = version is { } number ? $"version {number}" : "version unknown";
        return new(status, source, version, $"{source} voyage '{PathFor(source)}' ({revision}): {detail}", snapshot);
    }

    private string PathFor(VoyageSaveSource source) => source == VoyageSaveSource.Primary ? _primaryPath : BackupPath;

    private static VoyageLoadResult SelectFailure(VoyageLoadResult primary, VoyageLoadResult backup)
    {
        if (primary.RequiresProtection) return primary;
        if (backup.RequiresProtection || primary.Status == VoyageLoadStatus.Missing) return backup;
        return backup.Status == VoyageLoadStatus.Unavailable ? backup : primary;
    }
}
