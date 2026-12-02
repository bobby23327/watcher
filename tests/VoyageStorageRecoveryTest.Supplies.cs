using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;

public partial class VoyageStorageRecoveryTest
{
    private void CheckSupplyStorage()
    {
        RestoreFiles();
        var legacy = _storage.Load();
        Require(legacy.Snapshot.Supplies == null && legacy.LegacySupplySeed == _storage.Load().LegacySupplySeed,
            "Opening the same legacy voyage changed its supply seed.");
        var inventory = new SupplyInventory(legacy.Snapshot.Supplies, legacy.LegacySupplySeed);
        Require(inventory.SaveCards == VoyageSupplyState.StarterCards, "A legacy voyage did not receive the starter cards.");
        CheckFailedPunch(inventory);
        CheckCommittedPunch(inventory);
        CheckRejectedSupplies();
        RestoreFiles();
    }

    private void CheckFailedPunch(SupplyInventory inventory)
    {
        using (new FileStream(_path, FileMode.Open, FileAccess.Read, FileShare.None))
            RequireThrows<IOException>(() => inventory.TrySaveWithCard(supplies => _storage.Save(_primary with { Supplies = supplies })),
                "Punching a card reported success with a locked primary.");
        Require(inventory.SaveCards == VoyageSupplyState.StarterCards, "A failed save changed the live card balance.");
        RequireOriginalFiles();
    }

    private void CheckCommittedPunch(SupplyInventory inventory)
    {
        const string source = VoyageSupplyState.WatchBoxId;
        const string card = VoyageSupplyState.SaveCardId;
        inventory.RecordBox(source, new(1, SupplyDropStatus.Unresolved));
        inventory.RecordBox(source, new(2, SupplyDropStatus.Unresolved));
        inventory.RecordBox(source, new(SupplyBoxState.BrokenDamage, SupplyDropStatus.Available, card));
        Require(inventory.TryClaimBoxDrop(source) && !inventory.TryClaimBoxDrop(source),
            "A physical supply could not be claimed exactly once.");
        inventory.RecordBox("unlisted_crate_3", new(1, SupplyDropStatus.Unresolved));
        var legacy = _primary with { Boat = _primary.Boat with { Equipment = VoyageBoatEquipmentState.Default } };
        int available = VoyageSupplyState.StarterCards + 1;
        while (available-- > 0)
            Require(inventory.TrySaveWithCard(supplies => _storage.Save(legacy with { Supplies = supplies })),
                "The punch clock rejected an available save card.");
        Require(!inventory.TrySaveWithCard(_ => throw new InvalidOperationException("Empty-card save reached storage.")),
            "The punch clock saved without a card.");
        var loaded = _storage.Load().Snapshot;
        var restored = new SupplyInventory(loaded.Supplies, null);
        Require(restored.RunSeed == inventory.RunSeed && restored.SaveCards == 0 &&
            restored.ReadBox(source).DropStatus == SupplyDropStatus.Claimed && !restored.TryClaimBoxDrop(source),
            "Reload granted starter cards again or recreated a claimed drop.");
        Require(loaded.Boat.Equipment == legacy.Boat.Equipment &&
            loaded.Supplies.Boxes.SequenceEqual(inventory.Capture().Boxes),
            "The supplies schema changed the crate or inner equipment state.");
    }

    private void CheckRejectedSupplies()
    {
        var payload = File.ReadAllText(_path);
        RejectSupplies(payload, root => root["supplyBaseSchemaVersion"] = VoyageStorage.OffshoreSchemaVersion);
        RejectSupplies(payload, root => root["snapshot"]["supplies"]["items"]["unknown_item"] = 1);
        RejectSupplies(payload, root => root["snapshot"]["supplies"]["items"][VoyageSupplyState.SaveCardId] = 4);
        RejectSupplies(payload, root =>
        {
            var boxes = root["snapshot"]["supplies"]["boxes"].AsObject();
            boxes["invalid/source"] = boxes[VoyageSupplyState.WatchBoxId].DeepClone();
        });
    }

    private void RejectSupplies(string payload, Action<JsonObject> corrupt)
    {
        var root = JsonNode.Parse(payload).AsObject();
        corrupt(root);
        File.WriteAllText(_path, root.ToJsonString());
        Require(_storage.Load().Status == VoyageLoadStatus.RecoveredBackup, "An invalid supply snapshot masked the valid backup.");
    }
}
