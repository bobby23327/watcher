using Godot;
using System;
using System.Collections.Generic;

// Rusted lockers in the station: offers the pry while a marlinspike is in hand, then hands out the salvage
// into an empty hand first, an empty chest hook next, and otherwise refuses.
internal sealed class PatrolBoxSalvage : IDisposable
{
    private readonly PatrolPlayer _player;
    private readonly WatchStation _station;
    private readonly Action<Node3D> _forget;
    private readonly Dictionary<RustedBox, string> _boxes = new();
    private readonly ScopedSceneNodes _scope;
    private RustedBox _labelled;

    internal PatrolBoxSalvage(PatrolPlayer player, WatchStation station, Action<Node3D> forget)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(station);
        ArgumentNullException.ThrowIfNull(forget);
        (_player, _station, _forget) = (player, station, forget);
        _scope = new(station, node => node is RustedBox, Register, Remove);
    }

    internal static bool Handles(PatrolInteractionChoice choice) =>
        choice.Kind is PatrolInteractionKind.PryRustedBox or PatrolInteractionKind.TakeBoxItem;

    internal void Flush() => _scope.Flush();

    internal PatrolInteractionChoice Choice()
    {
        bool spike = SpikeHand().HasValue;
        PatrolInteractionChoice best = default;
        foreach (var (box, stableId) in _boxes)
        {
            if (box.IsQueuedForDeletion()) continue;
            var choice = box.Choice(_player.Lens, stableId, spike);
            if (choice.Outranks(best)) best = choice;
        }
        return best;
    }

    internal KeeperHand? SpikeHand()
    {
        foreach (var hand in KeeperHands.All)
            if (_player.Hands.GetHeld(hand) is MarlinspikeItem spike && _player.Hands.GetEquipped(hand) == spike) return hand;
        return null;
    }

    internal void Execute(PatrolInteractionChoice choice)
    {
        switch (choice.Kind)
        {
            case PatrolInteractionKind.PryRustedBox:
                var hand = SpikeHand() ?? throw new InvalidOperationException("The pry was offered without a marlinspike in hand.");
                ((RustedBox)choice.Target).BeginPry(_player, hand);
                break;
            case PatrolInteractionKind.TakeBoxItem:
                Take((HandheldItem)choice.Target);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(choice), choice.Kind, "Not a locker interaction.");
        }
    }

    internal void Take(HandheldItem item)
    {
        var box = OwnerOf(item);
        var hands = _player.Hands;
        foreach (var hand in KeeperHands.All)
        {
            if (!hands.CanTakeIntoHand(hand, item)) continue;
            box.Surrender(item);
            hands.TakeIntoHand(hand, item);
            return;
        }
        if (hands.FirstEmptyHook() is not { } hook)
        {
            box.Refuse();
            return;
        }
        box.Surrender(item);
        hands.HangFromWorld(hook, item);
    }

    private RustedBox OwnerOf(HandheldItem item)
    {
        foreach (var box in _boxes.Keys)
            if (box.Holds(item)) return box;
        throw new InvalidOperationException($"{item.DisplayLabel} is not salvage in any locker.");
    }

    // Names the focused salvage over the locker, since the prompt itself only says 取出物品.
    internal void Present(PatrolInteractionChoice focus)
    {
        var item = focus.Kind == PatrolInteractionKind.TakeBoxItem ? focus.Target as HandheldItem : null;
        var box = item == null ? null : OwnerOf(item);
        if (!ReferenceEquals(box, _labelled) && GodotObject.IsInstanceValid(_labelled)) _labelled.ShowLabel(null);
        _labelled = box;
        box?.ShowLabel(item);
    }

    internal void Cancel()
    {
        foreach (var box in _boxes.Keys) box.Abort();
        Present(default);
    }

    private void Register(Node node)
    {
        var box = (RustedBox)node;
        box.BindAudio(_station.Audio);
        _boxes.Add(box, _station.GetPathTo(node).ToString());
    }

    private void Remove(Node node)
    {
        var box = (RustedBox)node;
        if (!_boxes.Remove(box)) return;
        box.Abort();
        _forget(box);
        foreach (var item in box.Contents) _forget(item);
        if (ReferenceEquals(_labelled, box)) _labelled = null;
    }

    public void Dispose()
    {
        Cancel();
        _scope.Dispose();
    }
}
