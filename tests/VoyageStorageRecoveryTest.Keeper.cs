using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;

public partial class VoyageStorageRecoveryTest
{
    private void CheckKeeperStorage()
    {
        RestoreFiles();
        Require(_storage.Load().Snapshot.Keeper == null && !ParsePrimary()["snapshot"].AsObject().ContainsKey("keeper"),
            "The older snapshot should leave keeper inventory to scene defaults.");
        var closed = _primary with { Keeper = ClosedKeeperFixture() };
        string closedPayload = WriteKeeperFixture(closed, baseSchema: null);
        CheckKeeperHeaderRejections(closedPayload);
        CheckKeeperClosedBoxRejections(closedPayload);
        CheckKeeperOrdinarySizeLimit(closedPayload);
        CheckInvalidKeeperWrite(closed);

        var open = _primary with { Keeper = OpenKeeperFixture() };
        string openPayload = WriteKeeperFixture(open, baseSchema: null);
        CheckKeeperSlotRejections(openPayload);
        CheckKeeperDropRejections(openPayload);
        CheckKeeperOffshoreStorage(open.Keeper);
        RestoreFiles();
    }

    private string WriteKeeperFixture(VoyageSnapshot snapshot, int? baseSchema)
    {
        RestoreFiles();
        _storage.Save(snapshot);
        var loaded = _storage.Load();
        Require(loaded.Status == VoyageLoadStatus.Loaded && loaded.Snapshot.Keeper is { } keeper &&
            keeper.BoxOpen == snapshot.Keeper.BoxOpen && keeper.Items.SequenceEqual(snapshot.Keeper.Items),
            "The keeper inventory, settings or dropped body state changed on load.");
        string payload = File.ReadAllText(_path);
        var header = JsonNode.Parse(payload).AsObject();
        Require((int)header["schemaVersion"] == VoyageStorage.KeeperSchemaVersion &&
            header.ContainsKey("keeperBaseSchemaVersion") && (int?)header["keeperBaseSchemaVersion"] == baseSchema &&
            (baseSchema != null || !header.ContainsKey("baseSchemaVersion")),
            "Keeper state should wrap the earlier schema and keep its base header separate.");
        return payload;
    }

    private void CheckKeeperHeaderRejections(string payload)
    {
        RejectKeeperSnapshot(payload, header => header["snapshot"].AsObject().Remove("keeper"), "inventory data");
        RejectKeeperSnapshot(payload, header => header.Remove("keeperBaseSchemaVersion"), "requires a base schema version");
        RejectKeeperSnapshot(payload, header => header["keeperBaseSchemaVersion"] = VoyageStorage.KeeperSchemaVersion,
            "recorded base schema");
        RejectKeeperSnapshot(payload, header => header["version"] = (int)VoyageCoastRevision.OriginalWatch, "coast revision");
        RejectKeeperSnapshot(payload, header =>
        {
            header.Remove("schemaVersion");
            header.Remove("keeperBaseSchemaVersion");
        }, "require the keeper snapshot schema");
        RejectKeeperSnapshot(payload, header =>
        {
            header.Remove("schemaVersion");
            header["snapshot"].AsObject().Remove("keeper");
        }, "require the keeper snapshot schema");
    }

    private void CheckKeeperClosedBoxRejections(string payload)
    {
        RejectKeeperSnapshot(payload, header => KeeperIn(header).Remove("boxOpen"), "boxOpen");
        RejectKeeperSnapshot(payload, header => KeeperIn(header)["items"].AsArray().RemoveAt(0), "exactly");
        RejectKeeperSnapshot(payload, header => KeeperItemIn(header, KeeperItemId.Marlinspike)["id"] = nameof(KeeperItemId.Keys),
            "duplicate item ID");
        RejectKeeperSnapshot(payload, header => KeeperItemIn(header, KeeperItemId.FuseBox)["id"] = 0, ".id");
        RejectKeeperSnapshot(payload, header =>
        {
            var item = KeeperItemIn(header, KeeperItemId.SpareValve);
            item["location"] = nameof(KeeperItemLocation.Hook);
            item["hook"] = nameof(ChestHook.Right);
        }, "conflicts with the rusted box");
        RejectKeeperSnapshot(payload, header => KeeperItemIn(header, KeeperItemId.Lantern).Remove("lit"), "lantern state");
        RejectKeeperSnapshot(payload, header => KeeperItemIn(header, KeeperItemId.Telescope).Remove("filter"), "filter state");
    }

    private void CheckKeeperOrdinarySizeLimit(string payload)
    {
        string oversized = payload + new string(' ', OversizedTextLength);
        File.WriteAllText(_path, oversized);
        var loaded = _storage.Load();
        Require(loaded.Status == VoyageLoadStatus.RecoveredBackup && loaded.Snapshot == _primary &&
            loaded.Detail.Contains("exceeds its storage limit", StringComparison.OrdinalIgnoreCase),
            "Keeper inventory alone should use the ordinary snapshot size limit.");
    }

    private void CheckInvalidKeeperWrite(VoyageSnapshot closed)
    {
        RestoreFiles();
        var duplicate = closed.Keeper.Items.ToArray();
        duplicate[^1] = duplicate[0];
        RequireThrows<InvalidDataException>(() => _storage.Save(closed with { Keeper = closed.Keeper with { Items = duplicate } }),
            "Saving duplicate equipment must fail before changing the candidate files.");
        RequireOriginalFiles();
    }

    private void CheckKeeperSlotRejections(string payload)
    {
        RejectKeeperSnapshot(payload, header => KeeperItemIn(header, KeeperItemId.Keys).Remove("holsterSide"), "invalid fields");
        RejectKeeperSnapshot(payload, header => KeeperItemIn(header, KeeperItemId.Telescope)["holsterSide"] = nameof(KeeperHand.Right),
            "invalid fields");
        RejectKeeperSnapshot(payload, header => KeeperItemIn(header, KeeperItemId.Telescope)["hand"] = nameof(KeeperHand.Right),
            "hand has multiple assignments");
        RejectKeeperSnapshot(payload, header => KeeperItemIn(header, KeeperItemId.MarineRadio)["holsterSide"] = nameof(KeeperHand.Left),
            "holster for");
        RejectKeeperSnapshot(payload, header => KeeperItemIn(header, KeeperItemId.BiscuitTin)["hook"] = nameof(ChestHook.Right),
            "hook carries multiple items");
        RejectKeeperSnapshot(payload, header => KeeperItemIn(header, KeeperItemId.MarineRadio)["parkedOrder"] = 1, "parked order");
        RejectKeeperSnapshot(payload, header => KeeperItemIn(header, KeeperItemId.Lantern)["parkedOrder"] = 2, "parked order");
        RejectKeeperSnapshot(payload, header =>
        {
            var item = KeeperItemIn(header, KeeperItemId.Marlinspike);
            item["location"] = nameof(KeeperItemLocation.Box);
            item.Remove("hook");
        }, "conflicts with the rusted box");
    }

    private void CheckKeeperDropRejections(string payload)
    {
        RejectKeeperSnapshot(payload, header => KeeperDropIn(header, KeeperItemId.SpareValve).Remove("sleeping"), "sleeping");
        RejectKeeperSnapshot(payload, header => KeeperDropIn(header, KeeperItemId.SpareValve)["rotation"]["w"] = 0f,
            "invalid dropped rotation");
        RejectKeeperSnapshot(payload, header => KeeperDropIn(header, KeeperItemId.FuseBox)["position"]["x"] = double.MaxValue,
            "invalid dropped position");
        RejectKeeperSnapshot(payload, header => KeeperDropIn(header, KeeperItemId.FuseBox)["angularVelocity"]["z"] = float.MaxValue,
            "invalid dropped velocity");
        RejectKeeperSnapshot(payload, header => KeeperDropIn(header, KeeperItemId.SpareValve)["position"]["x"] =
            _chart.Bounds.End.X + VoyageSnapshotValidation.DroppedItemChartMarginMeters + 1, "lies outside the chart");
    }

    private void CheckKeeperOffshoreStorage(KeeperVoyageState keeper)
    {
        var active = OffshoreFixture();
        var fault = new VoyagePropulsionState(VoyageSavePropulsion.Recovering, 0.35f);
        var saved = active with { Keeper = keeper, Boat = active.Boat with { Propulsion = fault } };
        string payload = WriteKeeperFixture(saved, VoyageStorage.PropulsionSchemaVersion);
        var header = JsonNode.Parse(payload).AsObject();
        var restored = _storage.Load().Snapshot;
        Require(payload.Length > OversizedTextLength && (int)header["baseSchemaVersion"] == VoyageStorage.BuoyMooringSchemaVersion &&
            (int)header["environmentSchema"] == VoyageStorage.OceanHillFormationSchemaVersion &&
            (bool)header["hasHullMotion"] && (bool)header["hasOceanSwell"] && (bool)header["hasJournal"] && (bool)header["hasDeckFeet"] &&
            restored.Boat == saved.Boat && restored.Player == saved.Player &&
            restored.Offshore.CollectedIds.SequenceEqual(saved.Offshore.CollectedIds),
            "The extended keeper snapshot lost coexisting schema flags or offshore records.");
        RejectKeeperSnapshot(payload, root => root["keeperBaseSchemaVersion"] = VoyageStorage.OffshoreSchemaVersion, "recorded base schema");
        RejectKeeperSnapshot(payload, root => root["baseSchemaVersion"] = VoyageStorage.HullMotionSchemaVersion, "recorded weather and boat schemas");
        RejectKeeperSnapshot(payload, root => root["hasJournal"] = false, "equipment snapshot header");
        CheckFutureKeeperProtection(header, saved);
    }

    private void CheckFutureKeeperProtection(JsonObject header, VoyageSnapshot saved)
    {
        header["schemaVersion"] = FutureSchema;
        string future = header.ToJsonString();
        File.WriteAllText(_path, future);
        var loaded = _storage.Load();
        Require(loaded.Status == VoyageLoadStatus.RecoveredBackup && loaded.Snapshot == _primary &&
            loaded.Detail.Contains("newer version", StringComparison.OrdinalIgnoreCase),
            "The next keeper schema should be identified before decoding an oversized body.");
        RequireThrows<VoyageProtectedSaveException>(() => _storage.Save(saved), "Saving replaced a future keeper snapshot.");
        Require(File.ReadAllText(_path) == future && File.ReadAllText(BackupPath) == _primaryJson,
            "The future keeper snapshot or its backup changed after a refused save.");
    }

    private static KeeperVoyageState ClosedKeeperFixture() => new(false,
    [
        new(KeeperItemId.MarineRadio, KeeperItemLocation.Held, KeeperHand.Left, KeeperHand.Left),
        new(KeeperItemId.Lantern, KeeperItemLocation.Held, KeeperHand.Right, KeeperHand.Right, Lit: true),
        new(KeeperItemId.Keys, KeeperItemLocation.Hook, Hook: ChestHook.Left),
        new(KeeperItemId.Telescope, KeeperItemLocation.Hook, Hook: ChestHook.MiddleLeft, Filter: TelescopeFilter.Clear),
        new(KeeperItemId.Marlinspike, KeeperItemLocation.Hook, Hook: ChestHook.MiddleRight),
        new(KeeperItemId.SpareValve, KeeperItemLocation.Box),
        new(KeeperItemId.FuseBox, KeeperItemLocation.Box),
        new(KeeperItemId.Spanner, KeeperItemLocation.Box),
        new(KeeperItemId.BiscuitTin, KeeperItemLocation.Box),
    ]);

    private KeeperVoyageState OpenKeeperFixture()
    {
        var edge = _primary.Player.Position with { X = _chart.Bounds.End.X + VoyageSnapshotValidation.DroppedItemChartMarginMeters / 2 };
        var worldDrop = new KeeperSavedDrop(edge, new(0, 0.6f, 0, 0.8f), new(1, 0, -1), new(0.1f, 0, 0), false, false);
        var deckDrop = new KeeperSavedDrop(new(0.1, 0.5f, -1.4), new(0, 0, 0, 1), default, default, true, true);
        return new(true,
        [
            new(KeeperItemId.MarineRadio, KeeperItemLocation.Parked, KeeperHand.Left, KeeperHand.Right, ParkedOrder: 0),
            new(KeeperItemId.Lantern, KeeperItemLocation.Parked, KeeperHand.Left, KeeperHand.Left, ParkedOrder: 1, Lit: false),
            new(KeeperItemId.Keys, KeeperItemLocation.Stowed, KeeperHand.Right, KeeperHand.Left),
            new(KeeperItemId.Telescope, KeeperItemLocation.Suspended, KeeperHand.Left, Filter: TelescopeFilter.Polarized),
            new(KeeperItemId.Marlinspike, KeeperItemLocation.Hook, Hook: ChestHook.Right),
            new(KeeperItemId.SpareValve, KeeperItemLocation.Dropped, Drop: worldDrop),
            new(KeeperItemId.FuseBox, KeeperItemLocation.Dropped, Drop: deckDrop),
            new(KeeperItemId.Spanner, KeeperItemLocation.Box),
            new(KeeperItemId.BiscuitTin, KeeperItemLocation.Hook, Hook: ChestHook.MiddleLeft),
        ]);
    }

    private void RejectKeeperSnapshot(string payload, Action<JsonObject> change, string reason)
    {
        var header = JsonNode.Parse(payload).AsObject();
        change(header);
        File.WriteAllText(_path, header.ToJsonString());
        var recovered = _storage.Load();
        Require(recovered.Status == VoyageLoadStatus.RecoveredBackup && recovered.Snapshot == _primary &&
            recovered.Detail.Contains(reason, StringComparison.OrdinalIgnoreCase),
            $"Expected the prior voyage after rejecting keeper state for {reason}. {recovered.Detail}");
    }

    private static JsonObject KeeperIn(JsonObject header) => header["snapshot"]["keeper"].AsObject();

    private static JsonObject KeeperItemIn(JsonObject header, KeeperItemId id) =>
        KeeperIn(header)["items"].AsArray().Single(item => (string)item["id"] == id.ToString()).AsObject();

    private static JsonObject KeeperDropIn(JsonObject header, KeeperItemId id) => KeeperItemIn(header, id)["drop"].AsObject();
}
