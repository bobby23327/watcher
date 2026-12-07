#nullable enable
using System;
using System.Buffers.Binary;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

public sealed partial class VoyageStorage
{
    internal enum BoatFormat { Historical, AnchorOnly }
    public const string DefaultPath = "user://voyage.json";
    private const int MaximumSaveBytes = 64 * 1024;
    private const int MaximumOffshoreSaveBytes = 256 * 1024;
    private const string IncompatibleArchiveSuffix = ".incompatible-";
    private const VoyageCoastRevision WriteVersion = VoyageCoastRevision.WindowWatch;
    internal const int CloudWallSchemaVersion = 3;
    internal const int CloudWallFormationSchemaVersion = 4;
    internal const int OceanHillSchemaVersion = 5;
    internal const int OceanHillFormationSchemaVersion = 6;
    internal const int HullMotionSchemaVersion = 7;
    internal const int HillSwellSchemaVersion = 8;
    internal const int HillSwellHullMotionSchemaVersion = 9;
    internal const int BuoyMooringSchemaVersion = 10;
    internal const int InvestigationSchemaVersion = 11;
    internal const int DeckSchemaVersion = 12;
    internal const int BoatEquipmentSchemaVersion = 13;
    internal const int LegacyEquipmentSchemaVersion = 10;
    internal const int OffshoreSchemaVersion = 14;
    internal const int PropulsionSchemaVersion = 15;
    internal const int KeeperSchemaVersion = 16;
    internal const int LegacyHillWeatherStrengthSchemaVersion = 16;
    internal const int HillWeatherStrengthSchemaVersion = 17;
    internal const int LegacySupplySchemaVersion = 17;
    internal const int SupplySchemaVersion = 18;
    private static readonly TimeSpan FileGateTimeout = TimeSpan.FromSeconds(2);
    private static readonly JsonSerializerOptions Format = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        Converters =
        {
            new JsonStringEnumConverter<VoyageSaveMooring>(allowIntegerValues: false),
            new JsonStringEnumConverter<VoyageSaveWiperMode>(allowIntegerValues: false),
            new JsonStringEnumConverter<VoyageSavePropulsion>(allowIntegerValues: false),
            new JsonStringEnumConverter<OceanHillArchetype>(allowIntegerValues: false),
            new JsonStringEnumConverter<OceanHillView>(allowIntegerValues: false),
            new JsonStringEnumConverter<KeeperItemId>(allowIntegerValues: false),
            new JsonStringEnumConverter<KeeperItemLocation>(allowIntegerValues: false),
            new JsonStringEnumConverter<KeeperHand>(allowIntegerValues: false),
            new JsonStringEnumConverter<ChestHook>(allowIntegerValues: false),
            new JsonStringEnumConverter<TelescopeFilter>(allowIntegerValues: false),
            new JsonStringEnumConverter<SupplyDropStatus>(allowIntegerValues: false),
            new JsonStringEnumConverter<MagneticStoryOverrideMode>(allowIntegerValues: false),
        },
    };

    private readonly record struct Envelope(
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? SchemaVersion,
        [property: JsonRequired] VoyageCoastRevision Version,
        [property: JsonRequired] VoyageSnapshot Snapshot,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? EnvironmentSchema = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] JsonElement BaseSchemaVersion = default,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? HasHullMotion = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? HasOceanSwell = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? HasJournal = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? HasDeckFeet = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] JsonElement KeeperBaseSchemaVersion = default,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] JsonElement WrappedSchemaVersion = default,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] JsonElement SupplyBaseSchemaVersion = default,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] JsonElement VitalsBaseSchemaVersion = default,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? KeeperPunchSequence = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool KeeperCheckpointUsesResume = false,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] VoyageSnapshot? KeeperCheckpoint = null);

    private readonly record struct BaseHeader(int? SchemaVersion, int? EnvironmentSchema = null);

    private readonly string _primaryPath;
    private readonly string _directory;
    private readonly string _fileGateName;
    private readonly VoyageChart _chart;
    private readonly BoatFormat _boatFormat;
    private string BackupPath => _primaryPath + ".bak";

    public VoyageStorage(string path = DefaultPath) : this(path, null) { }

    internal VoyageStorage(string path, VoyageChart? chart, BoatFormat boatFormat = BoatFormat.Historical)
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
        _boatFormat = boatFormat;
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

    public void Save(VoyageSnapshot snapshot) => Save(snapshot, checkpoint: null, punch: false);

    internal Task<VoyageKeeperCheckpoint> WriteAsync(VoyageSnapshot snapshot, VoyageKeeperCheckpoint checkpoint, bool punch)
    {
        // The save caller can wait synchronously for the worker, so resolve the authored scene before handing off.
        WeatherDirector.PrepareAuthoredAutomaticCatalog();
        return Task.Run(() => Save(snapshot, checkpoint, punch)!);
    }

    internal void DeleteFiles()
    {
        using var gate = new Mutex(false, _fileGateName);
        EnterFileGate(gate);
        try
        {
            File.Delete(BackupPath);
            File.Delete(_primaryPath);
        }
        finally { gate.ReleaseMutex(); }
    }

    private VoyageKeeperCheckpoint? Save(VoyageSnapshot snapshot, VoyageKeeperCheckpoint? checkpoint, bool punch)
    {
        VoyageSnapshotValidation.ValidateStructure(snapshot);
        ValidateChart(snapshot);
        using var gate = new Mutex(false, _fileGateName);
        EnterFileGate(gate);
        try { return Write(snapshot, checkpoint, punch); }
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
        var primary = Read(VoyageSaveSource.Primary, out _);
        if (primary.HasSnapshot) return primary;
        var backup = Read(VoyageSaveSource.Backup, out _);
        string detail = $"{primary.Detail} {backup.Detail}";
        if (backup.HasSnapshot)
            return new(VoyageLoadStatus.RecoveredBackup, backup.Source, backup.Version, detail,
                backup.Snapshot, backup.LegacySupplySeed, backup.KeeperCheckpoint);
        var failure = SelectFailure(primary, backup);
        return new(failure.Status, failure.Source, failure.Version, detail);
    }

    private VoyageKeeperCheckpoint? Write(VoyageSnapshot snapshot, VoyageKeeperCheckpoint? checkpoint, bool punch)
    {
        Directory.CreateDirectory(_directory);
        var files = ReadWritableFiles(keepCheckpoint: checkpoint != null);
        var next = SelectCheckpoint(snapshot, checkpoint, files, punch);
        ValidateCheckpointForWrite(snapshot, next);
        string pending = NewPendingPath();
        bool published = false;
        try
        {
            WritePending(pending, snapshot, next);
            PublishSave(pending, files);
            published = true;
            return next;
        }
        finally
        {
            if (!published) File.Delete(pending);
        }
    }

    private readonly record struct SaveFiles(VoyageLoadResult Primary, byte[] PrimaryBytes,
        VoyageLoadResult Backup, byte[] BackupBytes);

    private SaveFiles ReadWritableFiles(bool keepCheckpoint)
    {
        // Recheck both files under the same gate as replacement so an earlier load cannot authorize rotation.
        var primary = Read(VoyageSaveSource.Primary, out var primaryBytes);
        if (primary.RequiresProtection)
            throw new VoyageProtectedSaveException(primary.Status, primary.Detail);
        RequireReadable(primary);
        if (!primary.HasSnapshot && !keepCheckpoint) return new(primary, primaryBytes, default, []);
        var backup = Read(VoyageSaveSource.Backup, out var backupBytes);
        RequireReadable(backup);
        return new(primary, primaryBytes, backup, backupBytes);
    }

    private void PublishSave(string pending, SaveFiles files)
    {
        if (files.Primary.HasSnapshot && !files.Backup.RequiresProtection)
        {
            ArchiveIfIncompatible(files.Backup, files.BackupBytes);
            File.Replace(pending, _primaryPath, BackupPath);
            return;
        }
        ArchiveIfIncompatible(files.Primary, files.PrimaryBytes);
        File.Move(pending, _primaryPath, overwrite: true);
    }

    private static void RequireReadable(VoyageLoadResult candidate)
    {
        if (candidate.Status == VoyageLoadStatus.Unavailable) throw new IOException(candidate.Detail);
    }

    private void ArchiveIfIncompatible(VoyageLoadResult candidate, ReadOnlySpan<byte> bytes)
    {
        if (candidate.Status != VoyageLoadStatus.InvalidContent) return;
        string archive = _primaryPath + IncompatibleArchiveSuffix + Convert.ToHexString(SHA256.HashData(bytes));
        if (HasMatchingArchive(archive, bytes)) return;

        // Publish a complete copy so a retry can reuse it after an interrupted save.
        string pending = NewPendingPath();
        try
        {
            using (var stream = new FileStream(pending, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }
            File.Move(pending, archive, overwrite: false);
        }
        finally
        {
            File.Delete(pending);
        }
    }

    private static bool HasMatchingArchive(string path, ReadOnlySpan<byte> bytes)
    {
        try
        {
            if (!bytes.SequenceEqual(ReadBounded(path)))
                throw new IOException($"The incompatible voyage archive '{path}' contains different bytes.");
            return true;
        }
        catch (FileNotFoundException) { return false; }
    }

    private string NewPendingPath() => $"{_primaryPath}.{Guid.NewGuid():N}.tmp";

    private static void WritePending(string path, VoyageSnapshot snapshot, VoyageKeeperCheckpoint? checkpoint)
    {
        using var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        // Older strict readers inspect the schema header before deserializing the snapshot.
        JsonSerializer.Serialize(stream, WrapKeeperVitals(snapshot, checkpoint), Format);
        if (stream.Length > SaveByteLimit(snapshot, checkpoint))
            throw new InvalidDataException("The voyage snapshot exceeds its storage limit.");
        stream.Flush(flushToDisk: true);
    }

    private static Envelope WrapSupplies(VoyageSnapshot snapshot)
    {
        var envelope = WrapWithHillWeatherStrength(snapshot);
        return snapshot.Supplies == null ? envelope : envelope with
        {
            SchemaVersion = SupplySchemaVersion,
            SupplyBaseSchemaVersion = JsonSerializer.SerializeToElement(envelope.SchemaVersion),
        };
    }

    private static Envelope WrapWithHillWeatherStrength(VoyageSnapshot snapshot)
    {
        var envelope = WrapKeeperHeader(snapshot);
        if (snapshot.Environment.OceanHills?.WeatherStrength == null) return envelope;
        int wrapped = envelope.SchemaVersion ??
            throw new InvalidOperationException("A voyage with hill weather strength requires a wrapped snapshot schema.");
        return envelope with
        {
            SchemaVersion = HillWeatherStrengthSchemaVersion,
            WrappedSchemaVersion = JsonSerializer.SerializeToElement(wrapped),
        };
    }

    private static Envelope WrapKeeperHeader(VoyageSnapshot snapshot)
    {
        var envelope = WrapPreviousSchema(snapshot);
        if (snapshot.Keeper == null) return envelope;
        return envelope with
        {
            SchemaVersion = KeeperSchemaVersion,
            KeeperBaseSchemaVersion = JsonSerializer.SerializeToElement(envelope.SchemaVersion),
        };
    }

    private static Envelope WrapPreviousSchema(VoyageSnapshot snapshot)
    {
        var header = DescribeBase(snapshot);
        var envelope = WrapBase(snapshot, header);
        if (snapshot.Boat.Propulsion == null) return envelope;
        return envelope with
        {
            SchemaVersion = PropulsionSchemaVersion,
            BaseSchemaVersion = JsonSerializer.SerializeToElement(header.SchemaVersion),
        };
    }

    private static Envelope WrapBase(VoyageSnapshot snapshot, BaseHeader header)
    {
        if (snapshot.Boat.Equipment != null)
            return new(snapshot.Offshore == null ? BoatEquipmentSchemaVersion : OffshoreSchemaVersion,
                WriteVersion, snapshot, header.EnvironmentSchema,
                JsonSerializer.SerializeToElement(header.SchemaVersion), snapshot.Boat.Motion != null,
                snapshot.Environment.OceanHills?.Swell != null, snapshot.Journal != null, snapshot.Player.DeckFeet != null);
        if (snapshot.Offshore == null && snapshot.Player.DeckFeet == null && snapshot.Journal == null)
            return new(header.SchemaVersion, WriteVersion, snapshot, header.EnvironmentSchema);
        int schema = snapshot.Offshore != null ? OffshoreSchemaVersion :
            snapshot.Player.DeckFeet == null ? InvestigationSchemaVersion : DeckSchemaVersion;
        return new(schema, WriteVersion, snapshot, header.EnvironmentSchema,
            JsonSerializer.SerializeToElement(header.SchemaVersion));
    }

    private static BaseHeader DescribeBase(VoyageSnapshot snapshot)
    {
        int? weather = EnvironmentSchema(snapshot.Environment);
        if (snapshot.Boat.BuoyMooring != null) return new(BuoyMooringSchemaVersion, weather);
        bool motion = snapshot.Boat.Motion != null;
        if (snapshot.Environment.OceanHills?.Swell != null)
            return new(motion ? HillSwellHullMotionSchemaVersion : HillSwellSchemaVersion, weather);
        return motion ? new(HullMotionSchemaVersion, weather) : new(weather);
    }

    private static int? EnvironmentSchema(VoyageEnvironmentState environment)
    {
        bool forming = environment.CloudWall is { FormationSeconds: > 0 };
        if (environment.OceanHills != null) return forming ? OceanHillFormationSchemaVersion : OceanHillSchemaVersion;
        if (environment.CloudWall == null) return null;
        return forming ? CloudWallFormationSchemaVersion : CloudWallSchemaVersion;
    }

    private VoyageLoadResult Read(VoyageSaveSource source, out byte[] bytes)
    {
        long? version = null;
        bytes = [];
        try
        {
            bytes = ReadBounded(PathFor(source));
            return ReadSnapshot(source, bytes, out version);
        }
        catch (FileNotFoundException) { return Result(source, VoyageLoadStatus.Missing, version, "No snapshot exists."); }
        catch (DirectoryNotFoundException) { return Result(source, VoyageLoadStatus.Missing, version, "No snapshot exists."); }
        catch (JsonException error) { return Result(source, VoyageLoadStatus.Invalid, version, error.Message); }
        catch (InvalidDataException error) { return Result(source, VoyageLoadStatus.Invalid, version, error.Message); }
        catch (IOException error) { return Result(source, VoyageLoadStatus.Unavailable, version, error.Message); }
        catch (UnauthorizedAccessException error) { return Result(source, VoyageLoadStatus.Unavailable, version, error.Message); }
    }

    private VoyageLoadResult ReadSnapshot(VoyageSaveSource source, ReadOnlySpan<byte> bytes, out long? version)
    {
        version = null;
        bool oversized = bytes.Length > MaximumSaveBytes;
        int? schema;
        bool fromNewerVersion;
        try { fromNewerVersion = InspectSnapshotHeader(bytes, out version, out schema); }
        catch (JsonException) when (oversized) { return OversizedCandidate(source, version); }
        if (fromNewerVersion)
            return Result(source, VoyageLoadStatus.FutureVersion, version, version.HasValue
                ? "Snapshot was written by a newer version."
                : "Snapshot was written by a newer version outside the supported integer range.");
        if (bytes.Length > HeaderByteLimit(schema) || (oversized && !MayExceedCoastalSize(schema)))
            return OversizedCandidate(source, version);
        if (version is not { } number)
            throw new InvalidDataException("The voyage snapshot requires an integer version.");
        return DecodeEnvelope(source, WithoutPreamble(bytes), number, bytes.Length);
    }

    private static bool InspectSnapshotHeader(ReadOnlySpan<byte> bytes, out long? version, out int? schema)
    {
        var prefix = bytes[..Math.Min(bytes.Length, MaximumSaveBytes + 1)];
        if (InspectFutureVersion(WithoutPreamble(prefix), out version, out schema)) return true;
        return bytes.Length > prefix.Length && MayExceedCoastalSize(schema) &&
            InspectFutureVersion(WithoutPreamble(bytes), out version, out schema);
    }

    private static bool PotentialOffshoreSchema(int? schema) =>
        schema is SupplySchemaVersion or HillWeatherStrengthSchemaVersion or KeeperSchemaVersion
            or PropulsionSchemaVersion or OffshoreSchemaVersion or InvestigationSchemaVersion;

    private static ReadOnlySpan<byte> WithoutPreamble(ReadOnlySpan<byte> bytes) =>
        bytes.StartsWith(Encoding.UTF8.Preamble) ? bytes[Encoding.UTF8.Preamble.Length..] : bytes;

    private VoyageLoadResult DecodeEnvelope(VoyageSaveSource source, ReadOnlySpan<byte> json, long version, int byteCount)
    {
        if (version != (int)VoyageCoastRevision.OriginalWatch && version != (int)WriteVersion)
            return Result(source, VoyageLoadStatus.UnsupportedVersion, version, "Unsupported snapshot version.");
        var envelope = JsonSerializer.Deserialize<Envelope>(json, Format);
        if (envelope.SchemaVersion is { } schema && schema is not
            (CloudWallSchemaVersion or CloudWallFormationSchemaVersion or OceanHillSchemaVersion or OceanHillFormationSchemaVersion
                or HullMotionSchemaVersion or HillSwellSchemaVersion or HillSwellHullMotionSchemaVersion
                or BuoyMooringSchemaVersion or InvestigationSchemaVersion or DeckSchemaVersion
                or BoatEquipmentSchemaVersion or OffshoreSchemaVersion or PropulsionSchemaVersion
                or KeeperSchemaVersion or HillWeatherStrengthSchemaVersion or SupplySchemaVersion or KeeperVitalsSchemaVersion))
            return Result(source, VoyageLoadStatus.UnsupportedVersion, schema, "Unsupported snapshot schema.");
        if (envelope.Snapshot == null)
            throw new InvalidDataException("The voyage snapshot body is missing.");
        var checkpoint = ReadKeeperCheckpoint(envelope);
        if (byteCount > SaveByteLimit(envelope.Snapshot, checkpoint))
            return OversizedCandidate(source, version);
        VoyageSnapshotValidation.ValidateStructure(envelope.Snapshot);
        ValidateStateHeader(envelope);
        int? legacySeed = envelope.Snapshot.Supplies == null
            ? BinaryPrimitives.ReadInt32LittleEndian(SHA256.HashData(json)) & int.MaxValue : null;
        return PrepareCandidate(source, envelope, legacySeed, checkpoint);
    }

    private static Envelope UnwrapSupplies(Envelope envelope)
    {
        // The standalone supply release used the same number as the hill weather schema.
        bool legacy = envelope.SchemaVersion == LegacySupplySchemaVersion && envelope.Snapshot.Supplies != null
            && envelope.Snapshot.Keeper == null;
        if (envelope.SchemaVersion != SupplySchemaVersion && !legacy)
        {
            if (envelope.Snapshot.Supplies != null || envelope.SupplyBaseSchemaVersion.ValueKind != JsonValueKind.Undefined)
                throw new InvalidDataException("Supplies and their base header require the supply snapshot schema.");
            return envelope;
        }
        if (envelope.Snapshot.Supplies == null || envelope.Version != WriteVersion)
            throw new InvalidDataException("The supply snapshot requires supplies and the current coast revision.");
        int? baseSchema = ReadBaseSchemaVersion(envelope.SupplyBaseSchemaVersion, "supply");
        int? expected = WrapWithHillWeatherStrength(envelope.Snapshot).SchemaVersion;
        if (legacy && expected == HillWeatherStrengthSchemaVersion) expected = LegacyHillWeatherStrengthSchemaVersion;
        if (baseSchema != expected)
            throw new InvalidDataException("The supply snapshot has the wrong base schema version.");
        return envelope with { SchemaVersion = baseSchema, SupplyBaseSchemaVersion = default };
    }

    private static Envelope UnwrapHillWeatherStrength(Envelope envelope)
    {
        var wrapped = envelope.WrappedSchemaVersion;
        bool hasStrength = envelope.Snapshot.Environment.OceanHills?.WeatherStrength != null;
        // Both branches used schema 16 before integration, with distinct wrapper headers.
        bool legacyHillWeather = envelope.SchemaVersion == LegacyHillWeatherStrengthSchemaVersion &&
            wrapped.ValueKind != JsonValueKind.Undefined && envelope.Snapshot.Keeper == null;
        if (envelope.SchemaVersion != HillWeatherStrengthSchemaVersion && !legacyHillWeather)
        {
            if (hasStrength || wrapped.ValueKind != JsonValueKind.Undefined)
                throw new InvalidDataException("Hill weather strength and the wrapped header require the hill weather strength schema.");
            return envelope;
        }
        if (!hasStrength || envelope.Version != WriteVersion || wrapped.ValueKind != JsonValueKind.Number ||
            !wrapped.TryGetInt32(out int schema) || schema != WrapKeeperHeader(envelope.Snapshot).SchemaVersion)
            throw new InvalidDataException("The hill weather strength snapshot requires the current coast revision, strength and matching wrapped schema.");
        return envelope with { SchemaVersion = schema, WrappedSchemaVersion = default };
    }

    private static void ValidateStateHeader(Envelope envelope)
    {
        envelope = UnwrapKeeperHeader(UnwrapHillWeatherStrength(UnwrapSupplies(UnwrapKeeperVitals(envelope))));
        if (ValidatePropulsionHeader(envelope)) return;
        if (ValidateOffshoreHeader(envelope)) return;
        if (envelope.SchemaVersion == BoatEquipmentSchemaVersion || IsLegacyEquipment(envelope))
        {
            ValidateEquipmentHeader(envelope);
            return;
        }
        if (envelope.Snapshot.Boat.Equipment != null || HasEquipmentFlags(envelope))
            throw new InvalidDataException("Boat equipment data requires the equipment snapshot schema.");
        ValidateDeckOrLegacyHeader(envelope);
    }

    private static Envelope UnwrapKeeperHeader(Envelope envelope)
    {
        if (envelope.SchemaVersion != KeeperSchemaVersion)
        {
            if (envelope.Snapshot.Keeper != null || envelope.KeeperBaseSchemaVersion.ValueKind != JsonValueKind.Undefined)
                throw new InvalidDataException("The keeper inventory and its base header require the keeper snapshot schema.");
            return envelope;
        }
        if (envelope.Version != WriteVersion || envelope.Snapshot.Keeper == null)
            throw new InvalidDataException("The keeper snapshot requires the current coast revision and inventory data.");
        int? schema = ReadBaseSchemaVersion(envelope.KeeperBaseSchemaVersion, "keeper");
        if (schema != WrapPreviousSchema(envelope.Snapshot).SchemaVersion)
            throw new InvalidDataException("The keeper snapshot does not match the recorded base schema.");
        return envelope with { SchemaVersion = schema, KeeperBaseSchemaVersion = default };
    }

    private static void ValidateDeckOrLegacyHeader(Envelope envelope)
    {
        bool hasDeckFeet = envelope.Snapshot.Player.DeckFeet != null;
        if (hasDeckFeet != (envelope.SchemaVersion == DeckSchemaVersion) || (hasDeckFeet && envelope.Version != WriteVersion))
            throw new InvalidDataException("Saved deck feet require the deck schema and the current coast revision.");
        if (hasDeckFeet)
        {
            ValidateBaseHeader(envelope, "deck");
            return;
        }
        if (envelope.SchemaVersion == InvestigationSchemaVersion || IsLegacyInvestigation(envelope))
        {
            ValidateJournalHeader(envelope);
            return;
        }
        if (envelope.Snapshot.Journal != null || envelope.BaseSchemaVersion.ValueKind != JsonValueKind.Undefined)
            throw new InvalidDataException("The investigation journal requires a protected snapshot schema.");
        if (envelope.SchemaVersion == BuoyMooringSchemaVersion)
        {
            ValidateBuoyMooringHeader(envelope);
            return;
        }
        if (envelope.Snapshot.Boat.BuoyMooring != null)
            throw new InvalidDataException("Buoy mooring requires a protected snapshot schema.");
        ValidateLegacyStateHeader(envelope);
    }

    private static bool ValidatePropulsionHeader(Envelope envelope)
    {
        var snapshot = envelope.Snapshot;
        bool current = envelope.SchemaVersion == PropulsionSchemaVersion;
        bool hasFault = snapshot.Boat.Propulsion != null;
        if (!current && !hasFault) return false;
        if (!hasFault || envelope.Version != WriteVersion)
            throw new InvalidDataException("The propulsion snapshot requires the current coast revision and a fault state.");
        // The obstacle trial assigned 12 before it was integrated with the deck schema.
        if (!current && (envelope.SchemaVersion != DeckSchemaVersion || snapshot.Offshore != null ||
            snapshot.Player.DeckFeet != null || snapshot.Boat.Equipment != null || HasEquipmentFlags(envelope)))
            throw new InvalidDataException("Propulsion data does not match the snapshot schema.");
        if (snapshot.Offshore != null)
            ValidateOffshoreHeader(envelope with { SchemaVersion = OffshoreSchemaVersion });
        else if (snapshot.Boat.Equipment != null)
            ValidateEquipmentHeader(envelope with { SchemaVersion = BoatEquipmentSchemaVersion });
        else if (HasEquipmentFlags(envelope))
            throw new InvalidDataException("The propulsion header records missing boat equipment.");
        else ValidateBaseHeader(envelope, "propulsion");
        return true;
    }

    private static bool ValidateOffshoreHeader(Envelope envelope)
    {
        var snapshot = envelope.Snapshot;
        if (envelope.SchemaVersion == OffshoreSchemaVersion)
        {
            if (envelope.Version != WriteVersion || snapshot.Offshore == null)
                throw new InvalidDataException("The offshore snapshot requires the current coast revision and encounter state.");
            if (snapshot.Boat.Equipment != null) ValidateEquipmentHeader(envelope);
            else if (HasEquipmentFlags(envelope)) throw new InvalidDataException("The offshore header records missing boat equipment.");
            else ValidateBaseHeader(envelope, "offshore");
            return true;
        }
        if (snapshot.Offshore == null) return false;
        // The standalone offshore build used 11 without the journal or base schema header.
        if (envelope.SchemaVersion != InvestigationSchemaVersion || envelope.Version != WriteVersion ||
            snapshot.Journal != null || snapshot.Player.DeckFeet != null || snapshot.Boat.Equipment != null ||
            HasEquipmentFlags(envelope) || envelope.BaseSchemaVersion.ValueKind != JsonValueKind.Undefined ||
            envelope.EnvironmentSchema != EnvironmentSchema(snapshot.Environment))
            throw new InvalidDataException("Offshore encounters do not match the snapshot schema.");
        return true;
    }

    private static bool HasEquipmentFlags(Envelope envelope) => envelope.HasHullMotion != null ||
        envelope.HasOceanSwell != null || envelope.HasJournal != null || envelope.HasDeckFeet != null;

    // The standalone investigation build used schema 10 before buoy mooring was integrated.
    private static bool IsLegacyInvestigation(Envelope envelope) =>
        envelope.SchemaVersion == BuoyMooringSchemaVersion && envelope.Snapshot.Journal != null
            && envelope.Snapshot.Boat.BuoyMooring == null;

    private static void ValidateJournalHeader(Envelope envelope)
    {
        if (envelope.Version != WriteVersion || envelope.Snapshot.Journal == null)
            throw new InvalidDataException("The investigation snapshot requires the current coast revision and a journal.");
        ValidateBaseHeader(envelope, "investigation");
    }

    private static void ValidateBaseHeader(Envelope envelope, string feature)
    {
        var expected = DescribeBase(envelope.Snapshot);
        int? version = ReadBaseSchemaVersion(envelope.BaseSchemaVersion, feature);
        if (version != expected.SchemaVersion || envelope.EnvironmentSchema != expected.EnvironmentSchema)
            throw new InvalidDataException($"The {feature} snapshot does not match the recorded weather and boat schemas.");
    }

    private static int? ReadBaseSchemaVersion(JsonElement recorded, string feature) => recorded.ValueKind switch
    {
        JsonValueKind.Null => null,
        JsonValueKind.Number when recorded.TryGetInt32(out int number) => number,
        _ => throw new InvalidDataException($"The {feature} snapshot requires a base schema version."),
    };

    // The standalone launch used schema 10 before buoy mooring and investigation were merged.
    private static bool IsLegacyEquipment(Envelope envelope) =>
        envelope.SchemaVersion == LegacyEquipmentSchemaVersion && envelope.Snapshot.Boat.Equipment != null &&
        envelope.Snapshot.Boat.BuoyMooring == null && envelope.Snapshot.Journal == null &&
        envelope.Snapshot.Player.DeckFeet == null && envelope.BaseSchemaVersion.ValueKind == JsonValueKind.Undefined &&
        envelope.HasJournal == null && envelope.HasDeckFeet == null;

    private static void ValidateEquipmentHeader(Envelope envelope)
    {
        var snapshot = envelope.Snapshot;
        if (snapshot.Boat.Equipment == null)
            throw new InvalidDataException("The equipment snapshot schema requires boat equipment data.");
        // The standalone equipment format stored weather outside a base header.
        bool legacy = envelope.SchemaVersion == LegacyEquipmentSchemaVersion;
        int? weatherSchema = legacy ? EnvironmentSchema(snapshot.Environment) : DescribeBase(snapshot).EnvironmentSchema;
        if (envelope.Version != WriteVersion || envelope.HasHullMotion != (snapshot.Boat.Motion != null) ||
            envelope.HasOceanSwell != (snapshot.Environment.OceanHills?.Swell != null) ||
            envelope.EnvironmentSchema != weatherSchema)
            throw new InvalidDataException("The hull motion, offshore swell or weather does not match the equipment snapshot header.");
        if (legacy) return;
        if (envelope.HasJournal != (snapshot.Journal != null) || envelope.HasDeckFeet != (snapshot.Player.DeckFeet != null))
            throw new InvalidDataException("The investigation or deck feet do not match the equipment snapshot header.");
        ValidateBaseHeader(envelope, "equipment");
    }

    private static void ValidateLegacyStateHeader(Envelope envelope)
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
        if (schema == CloudWallSchemaVersion && envelope.Snapshot.Environment.CloudWall == null)
            throw new InvalidDataException("The cloud-wall snapshot schema requires a cloud wall.");
        bool formingRecord = envelope.Snapshot.Environment.CloudWall is { FormationSeconds: > 0 };
        if (formingRecord != (envelope.SchemaVersion is CloudWallFormationSchemaVersion or OceanHillFormationSchemaVersion))
            throw new InvalidDataException("The cloud-wall formation duration does not match the snapshot schema.");
        if ((envelope.Snapshot.Environment.OceanHills != null) !=
            (envelope.SchemaVersion is OceanHillSchemaVersion or OceanHillFormationSchemaVersion))
            throw new InvalidDataException("The ocean hill state does not match the snapshot schema.");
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
        var bytes = new byte[Math.Min(stream.Length, MaximumKeeperSaveBytes + 1)];
        stream.ReadExactly(bytes);
        return bytes;
    }

    private static bool InspectFutureVersion(ReadOnlySpan<byte> json, out long? version, out int? schema)
    {
        version = null;
        schema = null;
        // Check the bounded header separately because newer schemas can add fields and exceed the current size limit.
        var reader = new Utf8JsonReader(json, isFinalBlock: false, state: default);
        if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject) return false;
        while (reader.Read() && reader.TokenType == JsonTokenType.PropertyName)
        {
            bool legacyKey = reader.ValueTextEquals("version"u8);
            bool schemaKey = reader.ValueTextEquals("schemaVersion"u8);
            if (!reader.Read()) return false;
            if (legacyKey || schemaKey)
            {
                int supported = legacyKey ? (int)WriteVersion : KeeperVitalsSchemaVersion;
                if (IsNewerVersion(ref reader, supported, out var number))
                {
                    version = number;
                    return true;
                }
                if (legacyKey && number.HasValue) version = number;
                if (schemaKey)
                    schema = reader.TokenType == JsonTokenType.Number && reader.TryGetInt32(out int parsed) ? parsed : null;
            }
            if (!reader.TrySkip()) return false;
        }
        return false;
    }

    private static bool IsNewerVersion(ref Utf8JsonReader reader, int supportedVersion, out long? version)
    {
        version = null;
        if (reader.TokenType != JsonTokenType.Number) return false;
        if (reader.TryGetInt64(out long number))
        {
            version = number;
            return number > supportedVersion;
        }

        // An overflowing positive integer is higher than every supported version.
        foreach (byte digit in reader.ValueSpan)
            if (digit < '0' || digit > '9') return false;
        return true;
    }

    private VoyageLoadResult PrepareCandidate(VoyageSaveSource source, Envelope envelope, int? legacySeed,
        VoyageKeeperCheckpoint? checkpoint)
    {
        var migrated = _boatFormat == BoatFormat.Historical
            ? WatchCoastMigration.Restore(envelope.Snapshot, envelope.Version, _chart.HomeBerth)
            : envelope.Snapshot;
        try
        {
            ValidateChart(migrated);
            if (checkpoint != null && !ReferenceEquals(checkpoint.Snapshot, migrated))
                ValidateChart(checkpoint.Snapshot);
        }
        catch (InvalidDataException error)
        {
            return Result(source, VoyageLoadStatus.InvalidContent, (int)envelope.Version, error.Message);
        }
        return Result(source, VoyageLoadStatus.Loaded, (int)envelope.Version, "Snapshot is recoverable.", migrated,
            legacySeed, checkpoint);
    }

    private void ValidateChart(VoyageSnapshot snapshot)
    {
        if (_boatFormat == BoatFormat.AnchorOnly &&
            (snapshot.Boat.Mooring is not (VoyageSaveMooring.Free or VoyageSaveMooring.Anchored) ||
             snapshot.Boat.TiedBerthId != null))
            throw new InvalidDataException("The anchor voyage requires a free or anchored boat.");
        VoyageSnapshotValidation.ValidateChart(snapshot, _chart);
    }

    private VoyageLoadResult Result(VoyageSaveSource source, VoyageLoadStatus status, long? version, string detail,
        VoyageSnapshot? snapshot = null, int? legacySeed = null, VoyageKeeperCheckpoint? checkpoint = null)
    {
        string revision = version is { } number ? $"version {number}" : "version unknown";
        return new(status, source, version, $"{source} voyage '{PathFor(source)}' ({revision}): {detail}", snapshot,
            legacySeed, checkpoint);
    }

    private string PathFor(VoyageSaveSource source) => source == VoyageSaveSource.Primary ? _primaryPath : BackupPath;

    private static VoyageLoadResult SelectFailure(VoyageLoadResult primary, VoyageLoadResult backup)
    {
        if (primary.RequiresProtection) return primary;
        if (backup.RequiresProtection || primary.Status == VoyageLoadStatus.Missing) return backup;
        return backup.Status == VoyageLoadStatus.Unavailable ? backup : primary;
    }
}
