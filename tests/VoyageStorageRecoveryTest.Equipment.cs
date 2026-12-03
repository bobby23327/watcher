using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Watcher.Domain.Investigation;

public partial class VoyageStorageRecoveryTest
{
    private void CheckBoatEquipmentStorage()
    {
        RestoreFiles();
        Require(_storage.Load().Snapshot.Boat.Equipment == null, "The legacy voyage did not load with an absent equipment record.");
        var equipment = new VoyageBoatEquipmentState(false, VoyageSaveWiperMode.High, true, true,
            -0.75f, 0.11f, 176.5f, 37.25f, 85.5f);
        var equipped = _primary with { Boat = _primary.Boat with { Equipment = equipment } };
        var envelope = CheckEquipmentRoundTrip(equipped, weatherSchema: null);
        CheckLegacyEquipment(envelope, equipped);
        CheckEquipmentHeaderRejections(envelope);
        CheckEquipmentPayloadRejections(envelope);
        RequireThrows<InvalidDataException>(() => _storage.Save(equipped with
        {
            Boat = equipped.Boat with { Equipment = equipment with { OilTemperatureC = float.NaN } },
        }), "Saving a non-finite equipment value must fail before replacing either candidate.");
        _storage.Save(equipped);
        Require(File.ReadAllText(BackupPath) == _primaryJson, "A damaged equipment snapshot replaced the last intact backup.");
        CheckFutureEquipmentSchema(envelope, equipped);
        RestoreFiles();
        CheckEquipmentWithWeatherAndMotion(equipped);
        RestoreFiles();
        CheckEquipmentWithBuoyAndJournal(equipped);
        RestoreFiles();
        CheckEquipmentWithCloudWall(equipped);
        RestoreFiles();
    }

    private string CheckEquipmentRoundTrip(VoyageSnapshot snapshot, int? weatherSchema)
    {
        _storage.Save(snapshot);
        string payload = File.ReadAllText(_path);
        var envelope = JsonNode.Parse(payload).AsObject();
        Require((int)envelope["schemaVersion"] == VoyageStorage.BoatEquipmentSchemaVersion &&
            (int?)envelope["environmentSchema"] == weatherSchema &&
            (bool)envelope["hasHullMotion"] == (snapshot.Boat.Motion != null) &&
            (bool)envelope["hasOceanSwell"] == (snapshot.Environment.OceanHills?.Swell != null) &&
            (bool)envelope["hasDeckFeet"] == (snapshot.Player.DeckFeet != null),
            "The equipment snapshot header lost a feature or its schema.");
        Require(_storage.Load().Snapshot == snapshot, "The boat equipment or coexisting voyage state changed on load.");
        return payload;
    }

    private void CheckEquipmentHeaderRejections(string payload)
    {
        RejectEquippedSnapshot(payload, root => root["snapshot"]["boat"].AsObject().Remove("equipment"), "requires boat equipment data");
        RejectEquippedSnapshot(payload, root => root.Remove("hasHullMotion"), "equipment snapshot header");
        RejectEquippedSnapshot(payload, root =>
        {
            root.Remove("schemaVersion");
            root.Remove("hasHullMotion");
            root.Remove("hasOceanSwell");
        }, "requires the equipment snapshot schema");
    }

    private void CheckLegacyEquipment(string payload, VoyageSnapshot equipped)
    {
        var envelope = JsonNode.Parse(payload).AsObject();
        envelope["schemaVersion"] = VoyageStorage.LegacyEquipmentSchemaVersion;
        envelope.Remove("baseSchemaVersion");
        envelope.Remove("hasJournal");
        envelope.Remove("hasDeckFeet");
        File.WriteAllText(_path, envelope.ToJsonString());
        Require(_storage.Load().Snapshot == equipped, "The standalone launch schema lost its equipment.");
    }

    private void CheckEquipmentWithBuoyAndJournal(VoyageSnapshot equipped)
    {
        var layout = _chart.BuoyLayout;
        var drum = layout.Placements.First(placement => placement.Kind == VoyageBuoyKind.MooringDrum);
        var boat = equipped.Boat with
        {
            Mooring = VoyageSaveMooring.TiedToBuoy, TiedBerthId = null,
            AnchorX = 0d, AnchorZ = 0d, AnchorLength = 0f,
            Motion = new(0.04f, -0.10f, new(0.02f, 0.03f, 0.04f)),
            BuoyMooring = new(layout.Revision, drum.Id, VoyageBuoyMooringState.MinimumRopeLength),
        };
        var journal = new InvestigationJournal();
        journal.RecordStationSeven(821);
        var combined = equipped with { Boat = boat, Journal = VoyageJournalState.Capture(journal) };
        string payload = CheckEquipmentRoundTrip(combined, weatherSchema: null);
        RejectEquippedSnapshot(payload, root => root["snapshot"].AsObject().Remove("journal"), "equipment snapshot header");
        RejectEquippedSnapshot(payload, root => root["baseSchemaVersion"] = VoyageStorage.HullMotionSchemaVersion,
            "recorded weather and boat schemas");
    }

    private void CheckEquipmentPayloadRejections(string payload)
    {
        RejectEquippedSnapshot(payload, root => EquipmentIn(root).Remove("engineRunning"), "engineRunning");
        RejectEquippedSnapshot(payload, root => EquipmentIn(root)["wiperMode"] = 2, "wiperMode");
        RejectEquippedSnapshot(payload, root => EquipmentIn(root)["searchlightYawRadians"] = 1.1f, "searchlight aim");
        RejectEquippedSnapshot(payload, root => EquipmentIn(root)["searchlightPitchRadians"] = -0.27f, "searchlight aim");
        RejectEquippedSnapshot(payload, root => EquipmentIn(root)["bilgeLiters"] = 301f, "bilge volume");
        RejectEquippedSnapshot(payload, root => EquipmentIn(root)["fuelLiters"] = 121f, "fuel volume");
        RejectEquippedSnapshot(payload, root => EquipmentIn(root)["oilTemperatureC"] = 201f, "oil temperature");
    }

    private void CheckEquipmentWithWeatherAndMotion(VoyageSnapshot equipped)
    {
        var boat = equipped.Boat with { Mooring = VoyageSaveMooring.Free, TiedBerthId = null,
            Velocity = new(12, 0.1f, 0), Motion = new(0.04f, -0.1f, new(0.02f, 0.03f, 0.04f)) };
        var hills = new VoyageHillState(null,
            [new(27, -4100, 3100, OceanHillArchetype.Ridge, 5, 30, 0, 5)], new(0.65f, 1.88f, 7.5));
        var weather = equipped.Environment with { WaveSeconds = 19.25f, OceanHills = hills,
            CloudWall = new(180, 70, 6, 27, 8, 90) };
        string active = CheckEquipmentRoundTrip(equipped with { Boat = boat, Environment = weather },
            VoyageStorage.OceanHillFormationSchemaVersion);
        RejectEquippedSnapshot(active, root => root["snapshot"]["boat"].AsObject().Remove("motion"), "equipment snapshot header");
        RejectEquippedSnapshot(active, root => root["snapshot"]["environment"]["oceanHills"].AsObject().Remove("swell"), "equipment snapshot header");
        RejectEquippedSnapshot(active, root => root["snapshot"]["environment"]["cloudWall"].AsObject().Remove("formationSeconds"),
            "equipment snapshot header");
    }

    private void CheckEquipmentWithCloudWall(VoyageSnapshot equipped)
    {
        var wall = new VoyageCloudWallState(270f, 3100d, 8f, 40352, 2d);
        var snapshot = equipped with { Environment = equipped.Environment with { CloudWall = wall } };
        string current = CheckEquipmentCloudWallEnvelope(snapshot, VoyageStorage.BoatEquipmentSchemaVersion);
        var legacy = JsonNode.Parse(current).AsObject();
        legacy["environmentSchema"] = VoyageStorage.CloudWallSchemaVersion;
        CheckLegacyEquipment(legacy.ToJsonString(), snapshot);

        var offshore = OffshoreFixture().Offshore with { CollectedIds = [], RetiringItems = [] };
        CheckEquipmentCloudWallEnvelope(snapshot with { Offshore = offshore }, VoyageStorage.OffshoreSchemaVersion);
        var fault = new VoyagePropulsionState(VoyageSavePropulsion.Recovering, 0.35f);
        CheckEquipmentCloudWallEnvelope(snapshot with { Boat = snapshot.Boat with { Propulsion = fault } },
            VoyageStorage.PropulsionSchemaVersion);
    }

    private string CheckEquipmentCloudWallEnvelope(VoyageSnapshot snapshot, int schema)
    {
        _storage.Save(snapshot);
        string payload = File.ReadAllText(_path);
        var envelope = JsonNode.Parse(payload).AsObject();
        Require((int)envelope["schemaVersion"] == schema &&
            (int)envelope["baseSchemaVersion"] == VoyageStorage.CloudWallSchemaVersion && envelope["environmentSchema"] == null,
            $"Schema {schema} did not record the cloud wall in its base schema.");
        var loaded = _storage.Load();
        Require(loaded.Status == VoyageLoadStatus.Loaded && loaded.Snapshot.Boat == snapshot.Boat &&
            loaded.Snapshot.Environment == snapshot.Environment && (loaded.Snapshot.Offshore == null) == (snapshot.Offshore == null),
            $"Schema {schema} did not restore the boat equipment and cloud wall. {loaded.Detail}");
        return payload;
    }

    private void CheckFutureEquipmentSchema(string payload, VoyageSnapshot equipped)
    {
        var envelope = JsonNode.Parse(payload).AsObject();
        envelope["schemaVersion"] = FutureSchema;
        envelope["snapshot"] = "unknown future data";
        string future = envelope.ToJsonString();
        File.WriteAllText(_path, future);
        var recovered = _storage.Load();
        Require(recovered.Status == VoyageLoadStatus.RecoveredBackup && recovered.Snapshot == _primary &&
            recovered.Detail.Contains("written by a newer version"), "A newer save was parsed as a corrupted schema 10.");
        RequireThrows<VoyageProtectedSaveException>(() => _storage.Save(equipped), "Saving overwrote a newer equipment schema.");
        Require(File.ReadAllText(_path) == future && File.ReadAllText(BackupPath) == _primaryJson,
            "Saving changed the protected primary or its backup.");
    }

    private void RejectEquippedSnapshot(string payload, Action<JsonObject> alter, string reason)
    {
        var envelope = JsonNode.Parse(payload).AsObject();
        alter(envelope);
        File.WriteAllText(_path, envelope.ToJsonString());
        var recovered = _storage.Load();
        Require(recovered.Status == VoyageLoadStatus.RecoveredBackup && recovered.Snapshot == _primary &&
            recovered.Detail.Contains(reason, StringComparison.OrdinalIgnoreCase),
            $"Invalid equipment snapshot did not recover the previous primary for {reason}. {recovered.Detail}");
    }

    private static JsonObject EquipmentIn(JsonObject envelope) => envelope["snapshot"]["boat"]["equipment"].AsObject();
}
