using System;
using System.IO;
using System.Text.Json.Nodes;

public partial class VoyageStorageRecoveryTest
{
    private void CheckHillStorage()
    {
        RestoreFiles();
        Require(ParsePrimary()["snapshot"]["environment"]["oceanHills"] == null && ParsePrimary()["schemaVersion"] == null,
            "An unedited voyage should retain the established environment envelope.");
        using var config = new OceanHillConfig { Seed = -729, HeightScale = 1.1f, Heterogeneity = 0.6f };
        var hill = new VoyageHillEvent(17, 3582.75f, -2710.5f, OceanHillArchetype.Ridge, 250.5f, 30f, 2, 250.5);
        var state = new VoyageHillState(VoyageHillSettings.From(config, new(266.375, 213.3)), [hill]);
        var environment = _primary.Environment with { WaveSeconds = 266.375f, OceanHills = state };
        var active = _primary with { Environment = environment };
        CheckHillEnvelope(active, VoyageStorage.OceanHillSchemaVersion);
        CheckHillRejection(active, data => data["events"][0]["lifetimeSeconds"] = 2f, "invalid lifetime");
        CheckHillRejection(active, data => data["events"][0]["startSeconds"] = 300f, "future active hill");
        CheckHillRejection(active, data => data["settings"]["normalProjectionMix"] = 3f, "invalid profile");
        CheckHillRejection(active, data => data["settings"]["breathPhase"] = -9d, "negative phase");
        CheckHillRejection(active, data => data["events"].AsArray().Add(data["events"][0].DeepClone()), "duplicate hill");
        CheckHillEnvelope(active with { Environment = environment with { OceanHills = state with { Settings = null } } },
            VoyageStorage.OceanHillSchemaVersion);
        CheckHillEnvelope(active with { Environment = environment with { OceanHills = state with { Events = [] } } },
            VoyageStorage.OceanHillSchemaVersion);
        var wall = new VoyageCloudWallState(128f, 302.5, 3.25f, 8064, 7.5, 45);
        CheckHillEnvelope(active with { Environment = environment with { CloudWall = wall } }, VoyageStorage.OceanHillFormationSchemaVersion);
        CheckMissingHillMembers();
        RestoreFiles();
    }

    private void CheckHillEnvelope(VoyageSnapshot snapshot, int schema)
    {
        RestoreFiles();
        _storage.Save(snapshot);
        var envelope = JsonNode.Parse(File.ReadAllText(_path));
        Require((int)envelope["schemaVersion"] == schema && _storage.Load().Snapshot == snapshot,
            "Ocean hill seed, event geometry, phase or the cloud-wall schema did not round-trip.");
    }

    private void CheckHillRejection(VoyageSnapshot snapshot, Action<JsonObject> mutate, string subject)
    {
        CheckHillEnvelope(snapshot, VoyageStorage.OceanHillSchemaVersion);
        var envelope = JsonNode.Parse(File.ReadAllText(_path));
        mutate(envelope["snapshot"]["environment"]["oceanHills"].AsObject());
        File.WriteAllText(_path, envelope.ToJsonString());
        var recovered = _storage.Load();
        Require(recovered.Status == VoyageLoadStatus.RecoveredBackup && recovered.Snapshot == _primary,
            $"The {subject} failed to restore the earlier intact voyage.");
    }

    private void CheckMissingHillMembers()
    {
        var envelope = JsonNode.Parse(File.ReadAllText(_path));
        string both = envelope.ToJsonString();
        envelope["snapshot"]["environment"]["cloudWall"].AsObject().Remove("formationSeconds");
        File.WriteAllText(_path, envelope.ToJsonString());
        Require(_storage.Load().Status == VoyageLoadStatus.RecoveredBackup,
            "A saved forming cloud wall lost its formation time when hills were active.");
        envelope = JsonNode.Parse(both);
        envelope["snapshot"]["environment"].AsObject().Remove("oceanHills");
        File.WriteAllText(_path, envelope.ToJsonString());
        Require(_storage.Load().Status == VoyageLoadStatus.RecoveredBackup,
            "The ocean-hill schema silently accepted a missing hill state.");
    }

    private void CheckHullMotionStorage()
    {
        var floating = _primary.Boat with { Mooring = VoyageSaveMooring.Free, TiedBerthId = null,
            Velocity = new(2, 0.4f, -1), Motion = new(0.21f, -0.1f, new(0.07f, 0.08f, 0.09f)) };
        var hills = new VoyageHillState(null, [new(27, -4100, 3100, OceanHillArchetype.Ridge, 5, 30, 0, 5)]);
        var environment = _primary.Environment with { WaveSeconds = 19.25f, OceanHills = hills,
            CloudWall = new(180, 70, 6, 27, 8, 90) };
        var active = _primary with { Boat = floating, Environment = environment };
        _storage.Save(active);
        var envelope = JsonNode.Parse(File.ReadAllText(_path));
        Require((int)envelope["schemaVersion"] == VoyageStorage.HullMotionSchemaVersion &&
            (int)envelope["environmentSchema"] == VoyageStorage.OceanHillFormationSchemaVersion &&
            _storage.Load().Snapshot == active, "The full hull motion lost its protected weather or attitude.");
        string original = envelope.ToJsonString();
        envelope["snapshot"]["boat"].AsObject().Remove("motion");
        File.WriteAllText(_path, envelope.ToJsonString());
        Require(_storage.Load().Status == VoyageLoadStatus.RecoveredBackup, "A missing hull attitude lost the backup.");
        envelope = JsonNode.Parse(original);
        envelope["snapshot"]["environment"]["cloudWall"].AsObject().Remove("formationSeconds");
        File.WriteAllText(_path, envelope.ToJsonString());
        Require(_storage.Load().Status == VoyageLoadStatus.RecoveredBackup, "A recorded forming cloud wall lost its clock.");
        var tied = active with { Boat = _primary.Boat with { Motion = floating.Motion } };
        RequireThrows<InvalidDataException>(() => _storage.Save(tied), "A tied hull retained its underway motion.");
        RestoreFiles();
    }

    private void CheckHillSwellStorage()
    {
        var level = new VoyageHillSwellState(0.65f, 1.88f, 7.5);
        var hills = new VoyageHillState(null, [], level);
        var state = _primary with { Environment = _primary.Environment with { WaveSeconds = 29f, OceanHills = hills } };
        CheckHillEnvelope(state, VoyageStorage.HillSwellSchemaVersion);
        var motion = new VoyageHullMotionState(-0.14f, 0.19f, new(-0.02f, 0.05f, -0.06f));
        var boat = state.Boat with { Motion = motion, Mooring = VoyageSaveMooring.Free, TiedBerthId = null };
        CheckHillEnvelope(state with { Boat = boat }, VoyageStorage.HillSwellHullMotionSchemaVersion);
        var envelope = JsonNode.Parse(File.ReadAllText(_path));
        envelope["snapshot"]["environment"]["oceanHills"]["swell"]["elapsedSeconds"] = -0.01;
        File.WriteAllText(_path, envelope.ToJsonString());
        Require(_storage.Load().Status == VoyageLoadStatus.RecoveredBackup, "A corrupted swell phase discarded the backup.");
        RestoreFiles();
    }
}
