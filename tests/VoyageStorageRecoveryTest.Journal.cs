using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Watcher.Domain.Investigation;

public partial class VoyageStorageRecoveryTest
{
    private void CheckJournalStorage()
    {
        RestoreFiles();
        Require(_storage.Load().Snapshot.Journal == null, "A legacy voyage should load without investigation facts.");
        var journal = new InvestigationJournal();
        journal.RecordStationSeven(821);
        var snapshot = _primary with { Journal = VoyageJournalState.Capture(journal) };
        CheckJournalEnvelope(snapshot, null);
        CheckLegacyJournal(snapshot);
        CheckJournalWeatherAndHull(snapshot);
        CheckJournalRejection(snapshot);
        RestoreFiles();
    }

    private void CheckJournalWeatherAndHull(VoyageSnapshot snapshot)
    {
        var wall = new VoyageCloudWallState(128f, 302.5, 3.25f, 8064, 7.5);
        var hill = new VoyageHillEvent(3, 200f, -110f, OceanHillArchetype.Ridge, 5f, 30f, 0, 5);
        var hills = new VoyageHillState(null, [hill]);
        var weather = snapshot.Environment with { WaveSeconds = 29f, CloudWall = wall };
        CheckJournalEnvelope(snapshot with { Environment = weather }, VoyageStorage.CloudWallSchemaVersion);
        weather = weather with { CloudWall = wall with { FormationSeconds = 45f } };
        CheckJournalEnvelope(snapshot with { Environment = weather }, VoyageStorage.CloudWallFormationSchemaVersion);
        CheckJournalEnvelope(snapshot with { Environment = weather with { CloudWall = wall, OceanHills = hills } },
            VoyageStorage.OceanHillSchemaVersion);
        weather = weather with { OceanHills = hills };
        CheckJournalEnvelope(snapshot with { Environment = weather }, VoyageStorage.OceanHillFormationSchemaVersion);
        var boat = snapshot.Boat with { Mooring = VoyageSaveMooring.Free, TiedBerthId = null,
            Velocity = new(2, -0.15f, 0), Motion = new(-0.14f, 0.19f, new(-0.02f, 0.05f, -0.06f)) };
        CheckJournalEnvelope(snapshot with { Environment = weather, Boat = boat },
            VoyageStorage.HullMotionSchemaVersion, VoyageStorage.OceanHillFormationSchemaVersion);
        weather = weather with { OceanHills = hills with { Swell = new(0.65f, 1.88f, 7.5) } };
        CheckJournalEnvelope(snapshot with { Environment = weather },
            VoyageStorage.HillSwellSchemaVersion, VoyageStorage.OceanHillFormationSchemaVersion);
        CheckJournalEnvelope(snapshot with { Environment = weather, Boat = boat },
            VoyageStorage.HillSwellHullMotionSchemaVersion, VoyageStorage.OceanHillFormationSchemaVersion);
        CheckJournalBuoyMooring(snapshot with { Environment = weather, Boat = boat });
    }

    private void CheckLegacyJournal(VoyageSnapshot snapshot)
    {
        const int legacyJournalSchema = 10;
        var envelope = JsonNode.Parse(File.ReadAllText(_path)).AsObject();
        envelope["schemaVersion"] = legacyJournalSchema;
        File.WriteAllText(_path, envelope.ToJsonString());
        Require(_storage.Load().Snapshot == snapshot, "A journal from the standalone investigation build did not recover.");
    }

    private void CheckJournalBuoyMooring(VoyageSnapshot snapshot)
    {
        var layout = _chart.BuoyLayout;
        var drum = layout.Placements.First(placement => placement.Kind == VoyageBuoyKind.MooringDrum);
        var boat = snapshot.Boat with
        {
            Mooring = VoyageSaveMooring.TiedToBuoy,
            AnchorX = 0d, AnchorZ = 0d, AnchorLength = 0f,
            BuoyMooring = new(layout.Revision, drum.Id, VoyageBuoyMooringState.MinimumRopeLength),
        };
        var moored = snapshot with { Boat = boat };
        CheckJournalEnvelope(moored, VoyageStorage.BuoyMooringSchemaVersion,
            VoyageStorage.OceanHillFormationSchemaVersion);
        CheckRejectedJournal(File.ReadAllText(_path), node => node["schemaVersion"] = VoyageStorage.BuoyMooringSchemaVersion);
        CheckDeckEnvelope(moored with { Player = moored.Player with { DeckFeet = new VoyageDeckFeet(0.2f, 0.46f, 1.56f) } },
            VoyageStorage.BuoyMooringSchemaVersion, VoyageStorage.OceanHillFormationSchemaVersion);
    }

    private void CheckJournalEnvelope(VoyageSnapshot snapshot, int? baseSchema, int? environmentSchema = null)
    {
        RestoreFiles();
        _storage.Save(snapshot);
        var envelope = JsonNode.Parse(File.ReadAllText(_path)).AsObject();
        Require((int)envelope["schemaVersion"] == VoyageStorage.InvestigationSchemaVersion &&
            envelope.TryGetPropertyValue("baseSchemaVersion", out var recordedBase) && recordedBase?.GetValue<int>() == baseSchema &&
            envelope["environmentSchema"]?.GetValue<int>() == environmentSchema && _storage.Load().Snapshot == snapshot,
            $"The investigation journal failed to round-trip with base schema {baseSchema} and weather schema {environmentSchema}.");
    }

    private void CheckJournalRejection(VoyageSnapshot snapshot)
    {
        CheckJournalEnvelope(snapshot, null);
        string valid = File.ReadAllText(_path);
        CheckRejectedJournal(valid, node => node.Remove("baseSchemaVersion"));
        CheckRejectedJournal(valid, node => node["baseSchemaVersion"] = VoyageStorage.HullMotionSchemaVersion);
        CheckRejectedJournal(valid, node => { node.Remove("baseSchemaVersion"); node.Remove("schemaVersion"); });
        CheckRejectedJournal(valid, node => node["snapshot"].AsObject().Remove("journal"));
        CheckRejectedJournal(valid, node => SavedFacts(node).Clear());
        CheckRejectedJournal(valid, node => SavedFacts(node).Add(SavedFacts(node)[0].DeepClone()));
        CheckRejectedJournal(valid, node => SavedFacts(node)[0]["id"] = "different.station");
        CheckRejectedJournal(valid, node => SavedFacts(node)[0]["source"] = "handheld.radio");
        CheckRejectedJournal(valid, node => SavedFacts(node)[0]["storyMinuteOfDay"] = 1440);
        CheckRejectedJournal(valid, node => SavedFacts(node)[0].AsObject().Remove("storyMinuteOfDay"));
        var invalid = snapshot with { Journal = new([]) };
        RequireThrows<InvalidDataException>(() => _storage.Save(invalid), "An empty investigation record reached storage.");
    }

    private void CheckRejectedJournal(string valid, Action<JsonObject> alter)
    {
        var envelope = JsonNode.Parse(valid).AsObject();
        alter(envelope);
        File.WriteAllText(_path, envelope.ToJsonString());
        var recovered = _storage.Load();
        Require(recovered.Status == VoyageLoadStatus.RecoveredBackup && recovered.Snapshot == _primary,
            "An invalid investigation record suppressed the intact voyage backup.");
    }

    private static JsonArray SavedFacts(JsonObject envelope) => envelope["snapshot"]["journal"]["facts"].AsArray();
}
