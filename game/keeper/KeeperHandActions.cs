using Godot;
using System;

public interface IKeeperHandAction
{
    bool RetainsHeldItem => false;
    bool TryGetContact(PatrolPlayer player, KeeperHand hand, out KeeperHandContact contact);
    void Released(KeeperHand hand);
}

// A registered action owns its contact until it yields, is canceled, or the actor
// leaves the world. Each hand has a separate owner.
public sealed class KeeperHandActions
{
    private readonly IKeeperHandAction[] _owners = new IKeeperHandAction[2];
    private readonly Action[] _onExit;

    public KeeperHandActions() =>
        _onExit = [() => Release(KeeperHand.Left), () => Release(KeeperHand.Right)];

    internal bool IsFree(KeeperHand hand) => _owners[KeeperHands.Slot(hand)] == null;

    internal bool RetainsHeldItem(KeeperHand hand) => _owners[KeeperHands.Slot(hand)]?.RetainsHeldItem == true;

    public void Begin(KeeperHand hand, IKeeperHandAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        int index = KeeperHands.Slot(hand);
        if (_owners[index] != null) throw new InvalidOperationException($"{hand} already has a hand action.");
        if (action is Node node)
        {
            if (!node.IsInsideTree() || node.IsQueuedForDeletion())
                throw new ArgumentException("The action node must belong to a live scene.", nameof(action));
            node.TreeExiting += _onExit[index];
        }
        _owners[index] = action;
    }

    public void End(KeeperHand hand, IKeeperHandAction action)
    {
        ArgumentNullException.ThrowIfNull(action);
        int index = KeeperHands.Slot(hand);
        if (!ReferenceEquals(_owners[index], action)) throw new InvalidOperationException($"{hand} is owned by another action.");
        Release(hand);
    }

    internal bool Sample(PatrolPlayer player, KeeperHand hand, out KeeperHandContact contact)
    {
        contact = default;
        var owner = _owners[KeeperHands.Slot(hand)];
        if (owner == null) return false;
        if (owner is GodotObject node && !GodotObject.IsInstanceValid(node))
            throw new InvalidOperationException($"{hand}'s action was freed before releasing its hand.");
        if (owner.TryGetContact(player, hand, out contact))
        {
            if (!contact.WorldPalm.IsFinite() || contact.WorldPalm.Basis.Determinant() < .0001f ||
                !Enum.IsDefined(contact.Grip) || !float.IsFinite(contact.Radius) || contact.Radius <= 0 ||
                !float.IsFinite(contact.Press) || contact.Press is < 0 or > 1)
                throw new ArgumentException($"{hand}'s action supplied an invalid contact.", nameof(owner));
            return true;
        }
        Release(hand);
        return false;
    }

    internal void Release(KeeperHand hand)
    {
        int index = KeeperHands.Slot(hand);
        var owner = _owners[index];
        _owners[index] = null;
        if (owner is Node node && GodotObject.IsInstanceValid(node)) node.TreeExiting -= _onExit[index];
        owner?.Released(hand);
    }

    internal void Clear()
    {
        Release(KeeperHand.Left);
        Release(KeeperHand.Right);
    }
}
