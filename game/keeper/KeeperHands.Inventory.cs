using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public partial class KeeperHands
{
    private readonly List<HandheldItem> _consumed = new();

    internal bool CanConsumeTreatment(KeeperHand hand, HealthTreatmentItem item) =>
        item != null && HoldsAssignedItem(hand, item);

    internal void ConsumeTreatment(KeeperHand hand, HealthTreatmentItem item)
    {
        if (!CanConsumeTreatment(hand, item)) throw new InvalidOperationException($"The {hand} hand cannot consume this treatment.");
        var consumed = Unequip(hand);
        RestoreParked(_slots[Slot(hand)]);
        StoreConsumed(consumed);
    }

    private void StoreConsumed(HandheldItem item)
    {
        if (item is not HealthTreatmentItem) throw new InvalidOperationException($"{item.Name} is not a treatment.");
        // The same instance may be repopulated by an earlier checkpoint.
        _suspendedMount.AddChild(item);
        _consumed.Add(item);
    }

    internal IEnumerable<HandheldItem> OwnedKeeperItems()
    {
        foreach (var slot in _slots)
        {
            if (slot.Assigned != null) yield return slot.Assigned.Item;
            foreach (var parked in slot.Parked) yield return parked.Item;
        }
        foreach (var item in _hookItems)
            if (item != null) yield return item;
        foreach (var item in _consumed) yield return item;
    }

    internal IEnumerable<KeeperSavedItem> CaptureKeeperItems()
    {
        foreach (var hand in All)
            foreach (var entry in CaptureHand(hand)) yield return entry;
        foreach (var hook in ChestHooks.All)
            if (OnHook(hook) is { } item) yield return CaptureItem(item, KeeperItemLocation.Hook, hook: hook);
        foreach (var item in _consumed) yield return CaptureItem(item, KeeperItemLocation.Consumed);
    }

    private IEnumerable<KeeperSavedItem> CaptureHand(KeeperHand hand)
    {
        var slot = _slots[Slot(hand)];
        if (slot.Assigned is { } carry)
        {
            // A hand temporarily at a device or on the spike's shaft keeps its original draw preference.
            var location = slot.Stowed ? KeeperItemLocation.Stowed : carry.Item.GetParent() == _suspendedMount
                ? KeeperItemLocation.Suspended : KeeperItemLocation.Held;
            yield return CaptureItem(carry.Item, location, hand, HolsterSide(carry));
        }
        int order = 0;
        foreach (var parked in slot.Parked)
            yield return CaptureItem(parked.Item, KeeperItemLocation.Parked, hand, HolsterSide(parked), parkedOrder: order++);
    }

    private KeeperHand? HolsterSide(Carry carry)
    {
        if (carry.Holster == null) return null;
        foreach (var side in All)
            if (_holsters[(int)carry.Item.Profile.Holster, Slot(side)] == carry.Holster) return side;
        throw new InvalidOperationException($"{carry.Item.DisplayLabel} has an unknown equipment mount.");
    }

    private static KeeperSavedItem CaptureItem(HandheldItem item, KeeperItemLocation location,
        KeeperHand? hand = null, KeeperHand? holsterSide = null, ChestHook? hook = null, int? parkedOrder = null)
    {
        var id = item.VoyageItemId ?? throw new InvalidOperationException($"{item.SceneFilePath} has no voyage item ID.");
        return new(id, location, hand, holsterSide, hook, parkedOrder,
            Lit: (item as HurricaneLanternItem)?.Lit, Filter: (item as TelescopeItem)?.Filter);
    }

    internal void DetachKeeperItemsForRestore()
    {
        var items = OwnedKeeperItems().ToArray();
        foreach (var hand in All)
        {
            int index = Slot(hand);
            var slot = _slots[index];
            SeatHookPickup(hand);
            StopUsing(slot);
            _slots[index] = new SlotState { Socket = slot.Socket, Reserved = slot.Reserved };
        }
        Array.Clear(_hookItems);
        _consumed.Clear();
        HoldGateOpen(null);
        foreach (var item in items) DetachItem(item);
    }

    private static HandheldItem DetachItem(HandheldItem item)
    {
        var parent = item.GetParent() ?? throw new InvalidOperationException($"{item.DisplayLabel} has no parent.");
        item.Use(false);
        item.Immerse(false);
        parent.RemoveChild(item);
        item.Transform = Transform3D.Identity;
        return item;
    }

    internal void RestoreKeeperItems(IReadOnlyList<KeeperSavedItem> entries, IReadOnlyDictionary<KeeperItemId, HandheldItem> items)
    {
        ArgumentNullException.ThrowIfNull(entries);
        ArgumentNullException.ThrowIfNull(items);
        if (OwnedKeeperItems().Any()) throw new InvalidOperationException("Detach the keeper inventory before restoring it.");
        // Saved order starts at the top of the stack. Push the bottom first.
        foreach (var entry in entries.OrderByDescending(entry => entry.ParkedOrder))
        {
            if (entry.Location is KeeperItemLocation.Box or KeeperItemLocation.Dropped) continue;
            RestoreItem(entry, items[entry.Id]);
        }
    }

    private void RestoreItem(KeeperSavedItem entry, HandheldItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        if (item.VoyageItemId != entry.Id || item.GetParent() != null || item.IsQueuedForDeletion())
            throw new ArgumentException($"Restore {entry.Id} with its detached scene instance.", nameof(item));
        item.BindMarkers();
        if (entry.Location == KeeperItemLocation.Consumed)
        {
            StoreConsumed(item);
            return;
        }
        if (entry.Location == KeeperItemLocation.Hook) HangItem(entry.Hook.Value, item, false);
        else RestoreCarry(entry, item);
        item.Immerse(_immersed);
        if (item is HurricaneLanternItem lantern) lantern.RestoreLit(entry.Lit.Value);
        if (item is TelescopeItem telescope) telescope.RestoreFilter(entry.Filter.Value);
        if (item is CompassItem compass) compass.ResetForRestore();
        item.ResetPhysicsInterpolation();
    }

    private void RestoreCarry(KeeperSavedItem entry, HandheldItem item)
    {
        var hand = entry.Hand.Value;
        item.Grip(hand);
        var slot = _slots[Slot(hand)];
        var holster = entry.HolsterSide is { } side ? _holsters[(int)item.Profile.Holster, Slot(side)] : null;
        var carry = new Carry(item, holster);
        if (entry.Location == KeeperItemLocation.Parked)
        {
            Park(carry, false);
            slot.Parked.Push(carry);
            return;
        }
        slot.Assigned = carry;
        slot.Stowed = entry.Location == KeeperItemLocation.Stowed;
        if (entry.Location == KeeperItemLocation.Held && slot.Wanted == carry) Mount(carry, slot, hand, false);
        else Stash(carry, false);
    }
}
