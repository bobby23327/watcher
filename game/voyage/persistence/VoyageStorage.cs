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
    private const int MaximumOffshoreSaveBytes = 256 * 1024;
    private const VoyageCoastRevision WriteVersion = VoyageCoastRevision.WindowWatch;
    internal const int CloudWallSchemaVersion = 3;
    internal const int CloudWallFormationSchemaVersion = 4;
    internal const int OceanHillSchemaVersion = 5;
    internal const int OceanHillFormationSchemaVersion = 6;
    internal const int HullMotionSchemaVersion = 7;
    internal const int HillSwellSchemaVersion = 8;
    internal const int HillSwellHullMotionSchemaVersion = 9;
    internal const int BuoyMooringSchemaVersion = 10;
    internal const int OffshoreSchemaVersion = 11;
    private static readonly TimeSpan FileGateTimeout = TimeSpan.FromSeconds(2);
    private static readonly JsonSerializerOptions Format = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters =
        {
            new JsonStringEnumConverter<VoyageSaveMooring>(allowIntegerValues: false),
            new JsonStringEnumConverter<OceanHillArchetype>(allowIntegerValues: false),
            new JsonStringEnumConverter<OceanHillView>(allowIntegerValues: false),
            new JsonStringEnumConverter<OffshoreCanisterProgress>(allowIntegerValues: false),
            new JsonStringEnumConverter<OffshoreWeatherMode>(allowIntegerValues: false),
        },
    };

    private readonly record struct Envelope(
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? SchemaVersion,
        [property: JsonRequired] VoyageCoastRevision Version,
        [property: JsonRequired] VoyageSnapshot Snapshot,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? EnvironmentSchema = null);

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
        // Older strict readers recognize the schema header before inspecting the expanded snapshot.
        JsonSerializer.Serialize(stream, Wrap(snapshot), Format);
        if (stream.Length > (snapshot.Offshore == null ? MaximumSaveBytes : MaximumOffshoreSaveBytes))
            throw new InvalidDataException("The voyage snapshot exceeds its storage limit.");
        stream.Flush(flushToDisk: true);
    }

    private static Envelope Wrap(VoyageSnapshot snapshot)
    {
        int? weather = EnvironmentSchema(snapshot.Environment);
        if (snapshot.Offshore != null) return new(OffshoreSchemaVersion, WriteVersion, snapshot, weather);
        if (snapshot.Boat.BuoyMooring != null) return new(BuoyMooringSchemaVersion, WriteVersion, snapshot, weather);
        bool motion = snapshot.Boat.Motion != null;
        if (snapshot.Environment.OceanHills?.Swell != null)
            return new(motion ? HillSwellHullMotionSchemaVersion : HillSwellSchemaVersion, WriteVersion, snapshot, weather);
        return motion ? new(HullMotionSchemaVersion, WriteVersion, snapshot, weather) : new(weather, WriteVersion, snapshot);
    }

    private static int? EnvironmentSchema(VoyageEnvironmentState environment)
    {
        bool forming = environment.CloudWall is { FormationSeconds: > 0 };
        if (environment.OceanHills != null) return forming ? OceanHillFormationSchemaVersion : OceanHillSchemaVersion;
        if (environment.CloudWall == null) return null;
        return forming ? CloudWallFormationSchemaVersion : CloudWallSchemaVersion;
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
        int limit = MaximumSaveBytes;
        try { InspectSnapshotHeader(bytes, out version, ref limit); }
        catch (JsonException) when (bytes.Length > limit) { return OversizedCandidate(source, version); }
        if (version > (int)WriteVersion)
            return Result(source, VoyageLoadStatus.FutureVersion, version, "Snapshot was written by a newer version.");
        if (bytes.Length > limit) return OversizedCandidate(source, version);
        if (version is not { } number)
            throw new InvalidDataException("The voyage snapshot requires an integer version.");
        if (number != (int)VoyageCoastRevision.OriginalWatch && number != (int)WriteVersion)
            return Result(source, VoyageLoadStatus.UnsupportedVersion, number, "Unsupported snapshot version.");
        return DecodeSnapshot(source, WithoutPreamble(bytes));
    }

    private static void InspectSnapshotHeader(ReadOnlySpan<byte> bytes, out long? version, ref int limit)
    {
        var prefix = bytes[..Math.Min(bytes.Length, MaximumSaveBytes + 1)];
        InspectVersion(WithoutPreamble(prefix), out version, out bool offshore);
        if (!offshore) return;
        limit = MaximumOffshoreSaveBytes;
        if (bytes.Length == prefix.Length) return;
        InspectVersion(WithoutPreamble(bytes), out version, out offshore);
        if (!offshore) limit = MaximumSaveBytes;
    }

    private static ReadOnlySpan<byte> WithoutPreamble(ReadOnlySpan<byte> bytes) =>
        bytes.StartsWith(Encoding.UTF8.Preamble) ? bytes[Encoding.UTF8.Preamble.Length..] : bytes;

    private VoyageLoadResult DecodeSnapshot(VoyageSaveSource source, ReadOnlySpan<byte> json)
    {
        var envelope = JsonSerializer.Deserialize<Envelope>(json, Format);
        if (envelope.SchemaVersion is { } schema && schema is not
            (CloudWallSchemaVersion or CloudWallFormationSchemaVersion or OceanHillSchemaVersion or OceanHillFormationSchemaVersion
                or HullMotionSchemaVersion or HillSwellSchemaVersion or HillSwellHullMotionSchemaVersion or BuoyMooringSchemaVersion
                or OffshoreSchemaVersion))
            return Result(source, VoyageLoadStatus.UnsupportedVersion, schema, "Unsupported snapshot schema.");
        if (envelope.Snapshot == null)
            throw new InvalidDataException("The voyage snapshot body is missing.");
        VoyageSnapshotValidation.ValidateStructure(envelope.Snapshot);
        ValidateStateHeader(envelope);
        return PrepareCandidate(source, envelope);
    }

    private static void ValidateStateHeader(Envelope envelope)
    {
        if (envelope.SchemaVersion == OffshoreSchemaVersion)
        {
            ValidateOffshoreHeader(envelope);
            return;
        }
        if (envelope.Snapshot.Offshore != null)
            throw new InvalidDataException("Offshore encounter state requires a protected snapshot schema.");
        if (envelope.SchemaVersion == BuoyMooringSchemaVersion)
        {
            ValidateBuoyMooringHeader(envelope);
            return;
        }
        if (envelope.Snapshot.Boat.BuoyMooring != null)
            throw new InvalidDataException("Buoy mooring requires a protected snapshot schema.");
        ValidateLegacyEnvironmentHeader(envelope);
    }

    private static void ValidateLegacyEnvironmentHeader(Envelope envelope)
    {
        int? schema = envelope.SchemaVersion;
        bool swell = envelope.Snapshot.Environment.OceanHills?.Swell != null;
        bool motion = envelope.Snapshot.Boat.Motion != null;
        if (schema is HullMotionSchemaVersion or HillSwellSchemaVersion or HillSwellHullMotionSchemaVersion)
        {
            bool writesMotion = schema is HullMotionSchemaVersion or HillSwellHullMotionSchemaVersion;
            bool writesSwell = schema is HillSwellSchemaVersion or HillSwellHullMotionSchemaVersion;
            if (motion != writesMotion || swell != writesSwell || envelope.EnvironmentSchema != EnvironmentSchema(envelope.Snapshot.Environment))
                throw new InvalidDataException("The hull motion or offshore swell does not match the recorded weather schema.");
            return;
        }
        if (motion || swell || envelope.EnvironmentSchema != null)
            throw new InvalidDataException("The hull motion and offshore swell require a protected snapshot schema.");
        bool formingRecord = envelope.Snapshot.Environment.CloudWall is { FormationSeconds: > 0 };
        if (formingRecord != (envelope.SchemaVersion is CloudWallFormationSchemaVersion or OceanHillFormationSchemaVersion))
            throw new InvalidDataException("The cloud-wall formation duration does not match the snapshot schema.");
        if ((envelope.Snapshot.Environment.OceanHills != null) !=
            (envelope.SchemaVersion is OceanHillSchemaVersion or OceanHillFormationSchemaVersion))
            throw new InvalidDataException("The ocean hill state does not match the snapshot schema.");
    }

    private static void ValidateOffshoreHeader(Envelope envelope)
    {
        if (envelope.Version != WriteVersion || envelope.Snapshot.Offshore == null ||
            envelope.EnvironmentSchema != EnvironmentSchema(envelope.Snapshot.Environment))
            throw new InvalidDataException("The offshore encounters and environment do not match the snapshot schema.");
    }

    private static void ValidateBuoyMooringHeader(Envelope envelope)
    {
        if (envelope.Version != WriteVersion || envelope.Snapshot.Boat.BuoyMooring == null ||
            envelope.EnvironmentSchema != EnvironmentSchema(envelope.Snapshot.Environment))
            throw new InvalidDataException("The buoy mooring and environment do not match the snapshot schema.");
    }

    private VoyageLoadResult OversizedCandidate(VoyageSaveSource source, long? version) => version is null
        ? Result(source, VoyageLoadStatus.OversizedUnknownVersion, null, "The snapshot exceeds the read limit and its version is unknown.")
        : Result(source, VoyageLoadStatus.Invalid, version, "The voyage snapshot exceeds its storage limit.");

    private static byte[] ReadBounded(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        var bytes = new byte[Math.Min(stream.Length, MaximumOffshoreSaveBytes + 1)];
        stream.ReadExactly(bytes);
        return bytes;
    }

    private static void InspectVersion(ReadOnlySpan<byte> json, out long? version, out bool offshore)
    {
        version = null;
        offshore = false;
        // Check the bounded header separately because newer schemas can add fields and exceed the current size limit.
        var reader = new Utf8JsonReader(json, isFinalBlock: false, state: default);
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return;
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            bool legacyKey = reader.ValueTextEquals("version"u8);
            bool schemaKey = reader.ValueTextEquals("schemaVersion"u8);
            if (schemaKey) offshore = false;
            if (!reader.Read()) return;
            if ((legacyKey || schemaKey) && reader.TokenType == JsonTokenType.Number && reader.TryGetInt64(out long number))
            {
                if (legacyKey) version = number;
                else offshore = number == OffshoreSchemaVersion;
                if (number > (legacyKey ? (int)WriteVersion : OffshoreSchemaVersion))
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
