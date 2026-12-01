using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;

public partial class VoyageStorageRecoveryTest
{
    private void CheckHillStorage()
    {
        RestoreFiles();
        Require(ParsePrimary()["snapshot"]["environment"]["oceanHills"] == null && ParsePrimary()["schemaVersion"] == null,
            "An unedited voyage should retain the established environment envelope.");
        using var config = new OceanHillConfig { Seed = -729, HeightScale = 1.1f, Heterogeneity = 0.6f, MaximumSlopeLimitDegrees = 21.5f };
        var hill = new VoyageHillEvent(17, 3582.75f, -2710.5f, OceanHillArchetype.Ridge, 250.5f, 30f, 2, 250.5);
        var state = new VoyageHillState(VoyageHillSettings.From(config, new(266.375, 213.3)), [hill]);
        var environment = _primary.Environment with { WaveSeconds = 266.375f, OceanHills = state };
        var active = _primary with { Environment = environment };
        CheckHillSettingsStorage(active, config.MaximumSlopeLimitDegrees);
        CheckHillRejection(active, data => data["events"][0]["lifetimeSeconds"] = 2f, "invalid lifetime");
        CheckHillRejection(active, data => data["events"][0]["startSeconds"] = 300f, "future active hill");
        CheckHillRejection(active, data => data["settings"]["normalProjectionMix"] = 3f, "invalid profile");
        CheckHillRejection(active, data => data["settings"]["normalSlopeLimitDegrees"] = 19f, "invalid legacy slope limit");
        CheckHillRejection(active, data => data["settings"]["breathPhase"] = -9d, "negative phase");
        CheckHillRejection(active, data => data["events"].AsArray().Add(data["events"][0].DeepClone()), "duplicate hill");
        CheckHillEnvelope(active with { Environment = environment with { OceanHills = state with { Settings = null } } },
            VoyageStorage.OceanHillSchemaVersion);
        CheckHillEnvelope(active with { Environment = environment with { OceanHills = state with { Events = [] } } },
            VoyageStorage.OceanHillSchemaVersion);
        var wall = new VoyageCloudWallState(128f, 302.5, 3.25f, 8064, 7.5, 45);
        CheckHillEnvelope(active with { Environment = environment with { CloudWall = wall } }, VoyageStorage.OceanHillFormationSchemaVersion);
        CheckMissingHillMembers();
        CheckHillWeatherStorage(active);
        CheckKeeperAndHillWeatherStorage();
        CheckOffshoreHillWeatherStorage();
        RestoreFiles();
    }

    private void CheckHillSettingsStorage(VoyageSnapshot snapshot, float maximumSlope)
    {
        var envelope = CheckHillEnvelope(snapshot, VoyageStorage.OceanHillSchemaVersion);
        var wire = HillPayload(envelope)["settings"];
        Require((float)wire["normalSlopeLimitDegrees"] == 18f && (float)wire["stormSlopeLimitDegrees"] == maximumSlope,
            "Hill slope settings lost the legacy compatibility value or the active maximum.");
        wire["normalSlopeLimitDegrees"] = 12f;
        File.WriteAllText(_path, envelope.ToJsonString());
        var legacy = _storage.Load().Snapshot?.Environment.OceanHills?.Settings;
        Require(legacy?.NormalSlopeLimitDegrees == 12f, "A voyage with an edited legacy normal slope failed to load.");
        using var config = legacy.ToConfig();
        Require(config.MaximumSlopeLimitDegrees == maximumSlope, "The legacy normal slope changed the effective slope cap.");
    }

    private JsonObject CheckHillEnvelope(VoyageSnapshot snapshot, int schema)
    {
        RestoreFiles();
        _storage.Save(snapshot);
        var envelope = JsonNode.Parse(File.ReadAllText(_path)).AsObject();
        Require((int)envelope["schemaVersion"] == schema && _storage.Load().Snapshot == snapshot,
            "Ocean hill state or the surrounding voyage schema did not round-trip.");
        return envelope;
    }

    private void CheckHillRejection(VoyageSnapshot snapshot, Action<JsonObject> mutate, string subject) =>
        CheckHillEnvelopeRejection(CheckHillEnvelope(snapshot, VoyageStorage.OceanHillSchemaVersion).ToJsonString(),
            envelope => mutate(HillPayload(envelope)), subject);

    private void CheckHillEnvelopeRejection(string json, Action<JsonObject> mutate, string subject)
    {
        var envelope = JsonNode.Parse(json).AsObject();
        mutate(envelope);
        File.WriteAllText(_path, envelope.ToJsonString());
        var recovered = _storage.Load();
        Require(recovered.Status == VoyageLoadStatus.RecoveredBackup && recovered.Snapshot == _primary,
            $"The {subject} failed to restore the earlier intact voyage.");
    }

    private static JsonObject HillPayload(JsonObject envelope) => envelope["snapshot"]["environment"]["oceanHills"].AsObject();

    private void CheckHillWeatherStorage(VoyageSnapshot edited)
    {
        var hills = new VoyageHillState(null, [], WeatherStrength: 0f);
        var calm = _primary with { Environment = _primary.Environment with { OceanHills = hills } };
        var envelope = CheckHillEnvelope(calm, VoyageStorage.HillWeatherStrengthSchemaVersion);
        Require((float)HillPayload(envelope)["weatherStrength"] == 0f && !HillPayload(envelope).ContainsKey("swell") &&
            (int)envelope["wrappedSchemaVersion"] == VoyageStorage.OceanHillSchemaVersion,
            "A calm weather strength lost its explicit strength or wrapped schema.");
        CheckHillWeatherRejections(envelope.ToJsonString(), calm);
        CheckLegacyHillWeatherStorage(envelope, calm);

        var wall = new VoyageCloudWallState(128f, 302.5, 3.25f, 8064, 7.5, 45);
        var environment = edited.Environment with { OceanHills = edited.Environment.OceanHills with { WeatherStrength = 1f }, CloudWall = wall };
        var forming = CheckHillEnvelope(edited with { Environment = environment }, VoyageStorage.HillWeatherStrengthSchemaVersion);
        Require((int)forming["wrappedSchemaVersion"] == VoyageStorage.OceanHillFormationSchemaVersion,
            "The weather strength schema lost the forming cloud wall's schema.");
        CheckHillEnvelopeRejection(forming.ToJsonString(), data =>
            data["snapshot"]["environment"]["cloudWall"].AsObject().Remove("formationSeconds"), "missing cloud-wall formation duration");
    }

    private void CheckLegacyHillWeatherStorage(JsonObject envelope, VoyageSnapshot expected)
    {
        envelope["schemaVersion"] = VoyageStorage.LegacyHillWeatherStrengthSchemaVersion;
        File.WriteAllText(_path, envelope.ToJsonString());
        var loaded = _storage.Load();
        Require(loaded.Status == VoyageLoadStatus.Loaded && loaded.Snapshot == expected,
            "The original hill weather schema did not load.");
    }

    private void CheckKeeperAndHillWeatherStorage()
    {
        RestoreFiles();
        var keeper = ClosedKeeperFixture();
        var environment = _primary.Environment with { OceanHills = new(null, [], WeatherStrength: 0.625f) };
        var saved = _primary with { Keeper = keeper, Environment = environment };
        _storage.Save(saved);
        string json = File.ReadAllText(_path);
        var envelope = JsonNode.Parse(json).AsObject();
        var loaded = _storage.Load();
        Require(loaded.Status == VoyageLoadStatus.Loaded && loaded.Snapshot.Keeper is { } restored &&
            restored.BoxOpen == keeper.BoxOpen && restored.Items.SequenceEqual(keeper.Items) &&
            loaded.Snapshot with { Keeper = null } == saved with { Keeper = null },
            "Keeper inventory and hill weather strength did not survive the same snapshot.");
        Require((int)envelope["schemaVersion"] == VoyageStorage.HillWeatherStrengthSchemaVersion &&
            (int)envelope["wrappedSchemaVersion"] == VoyageStorage.KeeperSchemaVersion &&
            (int)envelope["keeperBaseSchemaVersion"] == VoyageStorage.OceanHillSchemaVersion,
            "The combined snapshot did not preserve both schema headers.");
        CheckHillEnvelopeRejection(json, data => data["schemaVersion"] = VoyageStorage.LegacyHillWeatherStrengthSchemaVersion,
            "keeper and weather payloads in the pre-integration schema");
        CheckHillEnvelopeRejection(json, data => data.Remove("keeperBaseSchemaVersion"), "missing nested keeper header");
    }

    private void CheckHillWeatherRejections(string json, VoyageSnapshot calm)
    {
        CheckHillEnvelopeRejection(json, data => HillPayload(data).Remove("weatherStrength"), "missing weather strength");
        CheckHillEnvelopeRejection(json, data => HillPayload(data)["weatherStrength"] = null, "null weather strength");
        CheckHillEnvelopeRejection(json, data => HillPayload(data)["weatherStrength"] = -0.01f, "negative weather strength");
        CheckHillEnvelopeRejection(json, data => HillPayload(data)["weatherStrength"] = 1.01f, "excess weather strength");
        CheckHillEnvelopeRejection(json, data => HillPayload(data)["weatherStrength"] = JsonNode.Parse("1e40"), "non-finite weather strength");
        CheckHillEnvelopeRejection(json, data => HillPayload(data)["swell"] = new JsonObject
            { ["startRmsMeters"] = 0.65f, ["targetRmsMeters"] = 1.88f, ["elapsedSeconds"] = 7.5 }, "mixed weather strength and legacy swell");
        CheckHillEnvelopeRejection(json, data => data.Remove("wrappedSchemaVersion"), "missing wrapped schema");
        CheckHillEnvelopeRejection(json, data => data["wrappedSchemaVersion"] = VoyageStorage.HullMotionSchemaVersion, "wrong wrapped schema");
        CheckHillEnvelopeRejection(json, data =>
        {
            data["schemaVersion"] = VoyageStorage.OceanHillSchemaVersion;
            data.Remove("wrappedSchemaVersion");
        }, "weather strength in a legacy schema");
        CheckHillEnvelopeRejection(_primaryJson, data => data["wrappedSchemaVersion"] = null, "wrapped header in a legacy schema");

        var hills = calm.Environment.OceanHills with { WeatherStrength = float.NaN };
        RequireThrows<InvalidDataException>(() => _storage.Save(calm with { Environment = calm.Environment with { OceanHills = hills } }),
            "A non-finite weather strength reached the save writer.");
    }

    private void CheckOffshoreHillWeatherStorage()
    {
        RestoreFiles();
        var active = OffshoreFixture();
        var fault = new VoyagePropulsionState(VoyageSavePropulsion.Recovering, 0.35f);
        active = active with
        {
            Boat = active.Boat with { Propulsion = fault },
            Environment = active.Environment with { OceanHills = new(null, [], WeatherStrength: 0.625f) },
        };
        _storage.Save(active);
        var json = File.ReadAllText(_path);
        var envelope = JsonNode.Parse(json).AsObject();
        var restored = _storage.Load().Snapshot;
        Require(json.Length > OversizedTextLength && (int)envelope["schemaVersion"] == VoyageStorage.HillWeatherStrengthSchemaVersion &&
            (int)envelope["wrappedSchemaVersion"] == VoyageStorage.PropulsionSchemaVersion &&
            restored?.Offshore is { } offshore && restored with { Offshore = null } == active with { Offshore = null } &&
            offshore.CollectedIds.AsSpan().SequenceEqual(active.Offshore.CollectedIds),
            "A full offshore voyage lost its hill weather strength, propulsion state or expanded size limit.");
        CheckHillEnvelopeRejection(json, data => data["snapshot"]["boat"].AsObject().Remove("propulsion"), "missing wrapped propulsion state");
        CheckHillEnvelopeRejection(json, data => data["hasDeckFeet"] = false, "wrong equipment flag in a wrapped header");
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
        var json = File.ReadAllText(_path);
        CheckHillEnvelopeRejection(json, data => HillPayload(data)["swell"]["elapsedSeconds"] = -0.01, "negative legacy swell phase");
        CheckHillEnvelopeRejection(json, data => HillPayload(data)["swell"]["elapsedSeconds"] = 24.01, "excess legacy swell phase");
        RestoreFiles();
    }
}
