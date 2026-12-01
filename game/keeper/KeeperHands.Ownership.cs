using Godot;
using System;

public partial class KeeperHands
{
    internal bool CanReleaseSalvage(KeeperHand hand, HandheldItem expected) =>
        expected != null && HoldsAssignedItem(hand, expected) && expected.CanDropAsSalvage;

    internal HandheldItem ReleaseSalvage(KeeperHand hand, HandheldItem expected)
    {
        if (!CanReleaseSalvage(hand, expected)) throw new InvalidOperationException($"The {hand} hand cannot release this salvage.");
        var item = Unequip(hand);
        RestoreParked(_slots[Slot(hand)]);
        return item;
    }

    private bool HoldsAssignedItem(KeeperHand hand, HandheldItem item)
    {
        var slot = _slots[Slot(hand)];
        return slot.ReadyForTransfer && slot.Assigned?.Item == item && slot.Held == slot.Assigned &&
            item.GetParent() == slot.Socket && !item.IsQueuedForDeletion();
    }

    internal bool CanLoanMarlinspike(KeeperHand hand, MarlinspikeItem item) =>
        item != null && HoldsAssignedItem(hand, item) && _slots[Slot(hand)].Assigned.Holster != null;

    internal void LoanMarlinspike(KeeperHand hand, MarlinspikeItem item, Node3D mount)
    {
        ArgumentNullException.ThrowIfNull(mount);
        if (!mount.IsInsideTree() || mount.IsQueuedForDeletion())
            throw new ArgumentException("The marlinspike loan needs a live mount.", nameof(mount));
        if (!CanLoanMarlinspike(hand, item)) throw new InvalidOperationException($"The {hand} hand cannot lend this marlinspike.");
        var slot = _slots[Slot(hand)];
        var from = item.GetGlobalTransformInterpolated();
        StopUsing(slot);
        Attach(item, mount, true);
        item.GlobalTransform = from;
        item.ResetPhysicsInterpolation();
        (slot.Held, slot.LoanMount) = (null, mount);
    }

    internal void ReturnMarlinspike(KeeperHand hand, MarlinspikeItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var slot = _slots[Slot(hand)];
        var carry = slot.Assigned;
        if (slot.LoanMount == null || carry?.Item != item || item.GetParent() != slot.LoanMount)
            throw new InvalidOperationException($"The {hand} hand has no matching marlinspike loan.");
        slot.LoanMount = null;
        bool handFree = slot.Wanted == carry;
        var destination = handFree ? slot.Socket : carry.Holster;
        bool moving = item.IsInsideTree() && destination.IsInsideTree();
        if (handFree) Mount(carry, slot, hand, moving);
        else Park(carry, moving);
        if (item.IsInsideTree()) item.ResetPhysicsInterpolation();
    }
}
