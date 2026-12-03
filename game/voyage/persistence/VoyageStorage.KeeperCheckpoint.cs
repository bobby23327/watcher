#nullable enable
using System.IO;
using System.Text.Json;

public sealed partial class VoyageStorage
{
    internal const int KeeperVitalsSchemaVersion = 19;
    private const int MaximumKeeperSaveBytes = 2 * MaximumOffshoreSaveBytes;

    internal VoyageKeeperCheckpoint SaveResume(VoyageSnapshot snapshot, VoyageKeeperCheckpoint checkpoint) =>
        Save(snapshot, checkpoint, punch: false)!;

    internal VoyageKeeperCheckpoint SavePunch(VoyageSnapshot snapshot, VoyageKeeperCheckpoint checkpoint) =>
        Save(snapshot, checkpoint, punch: true)!;

    private static VoyageKeeperCheckpoint? SelectCheckpoint(VoyageSnapshot snapshot, VoyageKeeperCheckpoint? known,
        SaveFiles files, bool punch)
    {
        if (known == null) return null;
        if (known.PunchSequence < 0) throw new InvalidDataException("A punch sequence cannot be negative.");
        var stored = files.Primary.HasSnapshot ? files.Primary.KeeperCheckpoint : files.Backup.KeeperCheckpoint;
        if (stored != null && stored.PunchSequence > known.PunchSequence)
            throw new IOException($"The keeper checkpoint advanced from punch {known.PunchSequence} to {stored.PunchSequence}. Reopen the voyage before saving.");
        var current = stored != null && stored.PunchSequence == known.PunchSequence ? stored : known;
        return punch ? new(snapshot, checked(current.PunchSequence + 1)) : current;
    }

    private static Envelope WrapKeeperVitals(VoyageSnapshot snapshot, VoyageKeeperCheckpoint? checkpoint)
    {
        var envelope = WrapSupplies(snapshot);
        if (snapshot.Player.Health == null && snapshot.Environment.WeatherResume == null && checkpoint == null) return envelope;
        RequireSavedHealth(snapshot);
        return envelope with
        {
            SchemaVersion = KeeperVitalsSchemaVersion,
            VitalsBaseSchemaVersion = JsonSerializer.SerializeToElement(envelope.SchemaVersion),
            KeeperPunchSequence = checkpoint?.PunchSequence,
            KeeperCheckpointUsesResume = ReferenceEquals(snapshot, checkpoint?.Snapshot),
            KeeperCheckpoint = DistinctCheckpoint(snapshot, checkpoint),
        };
    }

    private static VoyageKeeperCheckpoint? ReadKeeperCheckpoint(Envelope envelope)
    {
        var checkpoint = envelope.KeeperCheckpoint;
        var sequence = envelope.KeeperPunchSequence;
        bool usesResume = envelope.KeeperCheckpointUsesResume;
        if (envelope.SchemaVersion != KeeperVitalsSchemaVersion)
        {
            if (checkpoint != null || sequence.HasValue || usesResume || envelope.Snapshot.Player?.Health != null ||
                envelope.Snapshot.Environment?.WeatherResume != null ||
                envelope.VitalsBaseSchemaVersion.ValueKind != JsonValueKind.Undefined)
                throw new InvalidDataException("Keeper health, checkpoints and environment weather require the vitals snapshot schema.");
            return null;
        }
        RequireSavedHealth(envelope.Snapshot);
        if (envelope.Version != WriteVersion || sequence is < 0 || sequence == null && (checkpoint != null || usesResume))
            throw new InvalidDataException("The keeper checkpoint requires the current coast revision and a valid punch sequence.");
        if (sequence is not { } punch) return null;
        if (usesResume == (checkpoint != null))
            throw new InvalidDataException("The keeper checkpoint must contain a snapshot or refer to the resume snapshot.");
        if (checkpoint != null)
            VoyageSnapshotValidation.ValidateStructure(checkpoint);
        var snapshot = checkpoint ?? envelope.Snapshot;
        RequireCheckpointState(snapshot);
        return new(snapshot, punch);
    }

    private void ValidateCheckpointForWrite(VoyageSnapshot resume, VoyageKeeperCheckpoint? checkpoint)
    {
        if (checkpoint == null) return;
        RequireCheckpointState(checkpoint.Snapshot);
        if (ReferenceEquals(resume, checkpoint.Snapshot)) return;
        VoyageSnapshotValidation.ValidateStructure(checkpoint.Snapshot);
        VoyageSnapshotValidation.ValidateChart(checkpoint.Snapshot, _chart);
    }

    private static void RequireCheckpointState(VoyageSnapshot snapshot)
    {
        RequireSavedHealth(snapshot);
        if (snapshot.Supplies == null) throw new InvalidDataException("A keeper checkpoint requires its supply state.");
    }

    private static void RequireSavedHealth(VoyageSnapshot snapshot)
    {
        if (snapshot.Player?.Health == null)
            throw new InvalidDataException("The vitals snapshot requires the keeper's health.");
    }

    private static Envelope UnwrapKeeperVitals(Envelope envelope)
    {
        if (envelope.SchemaVersion != KeeperVitalsSchemaVersion) return envelope;
        int? baseSchema = ReadBaseSchemaVersion(envelope.VitalsBaseSchemaVersion, "keeper vitals");
        if (baseSchema != WrapSupplies(envelope.Snapshot).SchemaVersion)
            throw new InvalidDataException("The vitals snapshot has the wrong base schema version.");
        return envelope with { SchemaVersion = baseSchema, VitalsBaseSchemaVersion = default };
    }

    private static VoyageSnapshot? DistinctCheckpoint(VoyageSnapshot resume, VoyageKeeperCheckpoint? checkpoint) =>
        ReferenceEquals(resume, checkpoint?.Snapshot) ? null : checkpoint?.Snapshot;

    private static int SaveByteLimit(VoyageSnapshot snapshot, VoyageKeeperCheckpoint? checkpoint) =>
        SnapshotByteLimit(snapshot) + (DistinctCheckpoint(snapshot, checkpoint) is { } saved ? SnapshotByteLimit(saved) : 0);

    private static int SnapshotByteLimit(VoyageSnapshot snapshot) =>
        snapshot.Offshore == null ? MaximumSaveBytes : MaximumOffshoreSaveBytes;

    private static int HeaderByteLimit(int? schema) =>
        schema == KeeperVitalsSchemaVersion ? MaximumKeeperSaveBytes : MaximumOffshoreSaveBytes;

    private static bool MayExceedCoastalSize(int? schema) =>
        schema == KeeperVitalsSchemaVersion || PotentialOffshoreSchema(schema);
}
