#nullable enable
using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

public sealed partial record KeeperVoyageState
{
    private static readonly KeeperItemId[] AllItems = Enum.GetValues<KeeperItemId>();
    private static readonly KeeperItemId[] OriginalItems = AllItems.Where(id => !id.IsAddedAfterInitialKeeperSave()).ToArray();

    internal KeeperVoyageState WithStartingTreatments()
    {
        if (Items.Length == AllItems.Length) return this;
        var list = Items.ToList();
        foreach (var id in AllItems)
        {
            if (list.Any(item => item.Id == id)) continue;
            if (id.IsTreatment()) list.Add(new KeeperSavedItem(id, KeeperItemLocation.Box));
            else if (id == KeeperItemId.Compass) AddMigratedCompass(list);
        }
        return this with { Items = list.ToArray() };
    }

    private static void AddMigratedCompass(List<KeeperSavedItem> items)
    {
        var usedHooks = items.Where(i => i.Hook.HasValue).Select(i => i.Hook!.Value).ToHashSet();
        if (!usedHooks.Contains(ChestHook.Right))
        {
            items.Add(new KeeperSavedItem(KeeperItemId.Compass, KeeperItemLocation.Hook, Hook: ChestHook.Right));
            return;
        }
        foreach (var hook in ChestHooks.All)
        {
            if (usedHooks.Contains(hook)) continue;
            items.Add(new KeeperSavedItem(KeeperItemId.Compass, KeeperItemLocation.Hook, Hook: hook));
            return;
        }
        var usedChestHolsters = items
            .Where(i => i.HolsterSide.HasValue && HolsterStyle(i.Id) == KeeperHolster.Chest)
            .Select(i => i.HolsterSide!.Value).ToHashSet();
        var freeHolster = KeeperHands.All.Cast<KeeperHand?>().FirstOrDefault(h => !usedChestHolsters.Contains(h!.Value));
        var usedHands = items.Where(i => i.Hand.HasValue && i.Location != KeeperItemLocation.Parked)
            .Select(i => i.Hand!.Value).ToHashSet();
        var freeHand = KeeperHands.All.Cast<KeeperHand?>().FirstOrDefault(h => !usedHands.Contains(h!.Value));
        if (freeHand is { } hand)
        {
            items.Add(new KeeperSavedItem(KeeperItemId.Compass, KeeperItemLocation.Held, Hand: hand, HolsterSide: freeHolster));
            return;
        }
        if (freeHolster is { } holster)
        {
            int nextOrder = items.Count(i => i.Hand == holster && i.Location == KeeperItemLocation.Parked);
            items.Add(new KeeperSavedItem(KeeperItemId.Compass, KeeperItemLocation.Parked, Hand: holster,
                HolsterSide: holster, ParkedOrder: nextOrder));
            return;
        }
        ReplaceCarriedSalvageWithCompass(items);
    }

    private static void ReplaceCarriedSalvageWithCompass(List<KeeperSavedItem> items)
    {
        // A full inventory must carry salvage, but the four hooks may all hold starting equipment.
        int index = items.FindIndex(i => i.Hook.HasValue && i.Id.IsSalvage());
        if (index < 0) index = items.FindIndex(i => i.Hand.HasValue && i.Location != KeeperItemLocation.Parked && i.Id.IsSalvage());
        if (index < 0) index = items.FindIndex(i => i.Location == KeeperItemLocation.Parked && i.Id.IsSalvage());
        if (index < 0) throw new InvalidDataException("A full pre-compass inventory requires a carried salvage item.");

        var salvage = items[index];
        var compassLocation = salvage.Location is KeeperItemLocation.Hook or KeeperItemLocation.Parked
            ? salvage.Location : KeeperItemLocation.Held;
        items[index] = new KeeperSavedItem(salvage.Id, KeeperItemLocation.Box);
        items.Add(new KeeperSavedItem(KeeperItemId.Compass, compassLocation,
            salvage.Hand, salvage.HolsterSide, salvage.Hook, salvage.ParkedOrder));
    }

    internal void Validate()
    {
        ValidateItems();
        ValidateSlotOccupancy();
        ValidateParkedOrder(KeeperHand.Left);
        ValidateParkedOrder(KeeperHand.Right);
    }

    private void ValidateItems()
    {
        if (Items == null || Items.Length < OriginalItems.Length || Items.Length > AllItems.Length)
            throw new InvalidDataException($"The saved keeper inventory requires exactly {OriginalItems.Length} original items and may include newer treatments.");
        var ids = new HashSet<KeeperItemId>();
        foreach (var item in Items)
        {
            if (item == null || !Enum.IsDefined(item.Id) || !ids.Add(item.Id))
                throw new InvalidDataException("The saved keeper inventory contains a missing, unknown or duplicate item ID.");
            ValidatePlacement(item);
            ValidateBox(item);
            ValidateDevice(item);
            if (item.Drop is { } drop) ValidateDrop(item.Id, drop);
        }
        if (OriginalItems.Any(id => !ids.Contains(id)))
            throw new InvalidDataException("The saved keeper inventory is missing an original item.");
    }

    private static void ValidatePlacement(KeeperSavedItem item)
    {
        if (!Enum.IsDefined(item.Location) ||
            item.Hand is { } hand && !Enum.IsDefined(hand) ||
            item.HolsterSide is { } side && !Enum.IsDefined(side) ||
            item.Hook is { } hook && !Enum.IsDefined(hook))
            throw new InvalidDataException($"The saved keeper item {item.Id} has an unknown location or slot.");

        bool usesHolster = item.Location is KeeperItemLocation.Stowed or KeeperItemLocation.Parked;
        bool usesHand = usesHolster || item.Location is KeeperItemLocation.Held or KeeperItemLocation.Suspended;
        bool holsterMatches = item.Location == KeeperItemLocation.Held || item.HolsterSide.HasValue == usesHolster;
        if (item.Hand.HasValue != usesHand || !holsterMatches ||
            item.Hook.HasValue != (item.Location == KeeperItemLocation.Hook) ||
            item.ParkedOrder.HasValue != (item.Location == KeeperItemLocation.Parked) ||
            (item.Drop != null) != (item.Location == KeeperItemLocation.Dropped))
            throw new InvalidDataException($"The saved keeper item {item.Id} has invalid fields for location {item.Location}.");
    }

    private void ValidateBox(KeeperSavedItem item)
    {
        bool salvage = item.Id.IsSalvage();
        bool inBox = item.Location == KeeperItemLocation.Box;
        if ((inBox && !salvage) || (!BoxOpen && salvage && !inBox))
            throw new InvalidDataException($"The saved keeper item {item.Id} conflicts with the rusted box and its seal.");
        if (item.Location == KeeperItemLocation.Consumed && !item.Id.IsTreatment())
            throw new InvalidDataException($"The saved keeper item {item.Id} is not a consumable treatment.");
    }

    private static void ValidateDevice(KeeperSavedItem item)
    {
        if (item.Lit.HasValue != (item.Id == KeeperItemId.Lantern))
            throw new InvalidDataException($"The saved keeper item {item.Id} has invalid lantern state.");
        if (item.Filter.HasValue != (item.Id == KeeperItemId.Telescope) ||
            item.Filter is { } filter && !Enum.IsDefined(filter))
            throw new InvalidDataException($"The saved keeper item {item.Id} has invalid telescope filter state.");
    }

    private static void ValidateDrop(KeeperItemId id, KeeperSavedDrop drop)
    {
        var position = drop.Position;
        if (!double.IsFinite(position.X) || !float.IsFinite(position.Y * position.Y) || !double.IsFinite(position.Z) ||
            drop.BoatRelative && !float.IsFinite(new Vector3((float)position.X, position.Y, (float)position.Z).LengthSquared()))
            throw new InvalidDataException($"The saved keeper item {id} has an invalid dropped position.");
        var rotation = drop.Rotation;
        var orientation = new Quaternion(rotation.X, rotation.Y, rotation.Z, rotation.W);
        if (!orientation.IsFinite() || !orientation.IsNormalized())
            throw new InvalidDataException($"The saved keeper item {id} has an invalid dropped rotation.");
        if (!HasFiniteSpeed(drop.LinearVelocity) || !HasFiniteSpeed(drop.AngularVelocity))
            throw new InvalidDataException($"The saved keeper item {id} has an invalid dropped velocity.");
    }

    private static bool HasFiniteSpeed(VoyageSaveVelocity velocity) =>
        float.IsFinite(new Vector3(velocity.X, velocity.Y, velocity.Z).LengthSquared());

    private void ValidateSlotOccupancy()
    {
        var hands = new HashSet<KeeperHand>();
        var holsters = new HashSet<(KeeperHolster Style, KeeperHand Side)>();
        var hooks = new HashSet<ChestHook>();
        foreach (var item in Items)
        {
            if (item.Hand is { } hand && item.Location != KeeperItemLocation.Parked && !hands.Add(hand))
                throw new InvalidDataException($"The saved keeper {hand} hand has multiple assignments.");
            if (item.HolsterSide is { } side && !holsters.Add((HolsterStyle(item.Id), side)))
                throw new InvalidDataException($"The saved keeper holster for {item.Id} has multiple assignments.");
            if (item.Hook is { } hook && !hooks.Add(hook))
                throw new InvalidDataException($"The saved keeper {hook} hook carries multiple items.");
        }
    }

    private static KeeperHolster HolsterStyle(KeeperItemId id) =>
        id == KeeperItemId.Lantern ? KeeperHolster.Belt : KeeperHolster.Chest;

    private void ValidateParkedOrder(KeeperHand hand)
    {
        var order = Items.Where(item => item.Hand == hand && item.Location == KeeperItemLocation.Parked)
            .Select(item => item.ParkedOrder!.Value).Order().ToArray();
        for (int i = 0; i < order.Length; i++)
            if (order[i] != i)
                throw new InvalidDataException($"The saved keeper {hand} parked order must run from the top of the stack without gaps.");
    }
}
