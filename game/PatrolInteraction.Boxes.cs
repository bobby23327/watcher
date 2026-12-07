using Godot;
using System;
using System.Collections.Generic;

// Rusted lockers in the station: offers the pry while a marlinspike is in hand, then hands out the salvage
// into an empty hand first, an empty chest hook next, and otherwise refuses.
internal sealed partial class PatrolBoxSalvage : IDisposable
{
    private readonly PatrolPlayer _player;
    private readonly WatchStation _station;
    private readonly Action<Node3D> _forget;
    private readonly HashSet<RustedBox> _boxes = new();
    private readonly ScopedSceneNodes _scope;
    private readonly KeeperSalvageWorld _drops;
    private RustedBox _labelled;
    private readonly HandheldItem[] _pendingDrops = new HandheldItem[KeeperHands.All.Length];
    private VoyageRuntime _voyage;

    internal PatrolBoxSalvage(PatrolPlayer player, WatchStation station, Action<Node3D> forget)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(station);
        ArgumentNullException.ThrowIfNull(forget);
        (_player, _station, _forget) = (player, station, forget);
        _scope = new(station, node => node is RustedBox, Register, Remove);
        _drops = new(player, station);
    }

    internal static bool Handles(PatrolInteractionChoice choice) =>
        choice.Kind is PatrolInteractionKind.PryRustedBox or PatrolInteractionKind.TakeBoxItem or PatrolInteractionKind.TakeLooseItem;

    internal void BindVoyage(VoyageRuntime voyage)
    {
        _voyage = voyage;
        _drops.BindVoyage(voyage);
    }

    internal void Rebase(Vector3 shift) => _drops.Rebase(shift);

    internal void Step(float delta)
    {
        _scope.Flush();
        _drops.Step(delta);
        foreach (var hand in KeeperHands.All)
        {
            int slot = KeeperHands.Slot(hand);
            var item = _pendingDrops[slot];
            _pendingDrops[slot] = null;
            if (item != null && CanDrop && !_drops.TryDrop(hand, item)) Report("UI_SALVAGE_DROP_BLOCKED");
        }
    }

    internal bool QueueDrop(KeeperHand hand, HandheldItem item)
    {
        int slot = KeeperHands.Slot(hand);
        if (!CanDrop || _pendingDrops[slot] != null || !_player.Hands.CanReleaseSalvage(hand, item)) return false;
        _pendingDrops[slot] = item;
        return true;
    }

    private bool CanDrop => _player.HasControlInput && !_player.Piloting && !_player.PresentingBoatTransfer &&
        !_player.UsingHelmPanel && !_player.InspectingHooks && _player.CurrentMedium == SurveyWalker.Medium.Land &&
        _player.CurrentMovement != PatrolPlayer.Movement.Climbing;

    internal bool IsPrying
    {
        get
        {
            foreach (var box in _boxes)
                if (box.State == RustedBoxState.Prying) return true;
            return false;
        }
    }

    internal PatrolInteractionChoice Choice() => ReadChoices(null);

    internal void CollectChoices(List<PatrolInteractionChoice> choices)
    {
        ArgumentNullException.ThrowIfNull(choices);
        ReadChoices(choices);
    }

    private PatrolInteractionChoice ReadChoices(List<PatrolInteractionChoice> choices)
    {
        var medium = _player.CurrentMedium;
        if (medium == SurveyWalker.Medium.Diving) return default;
        var best = _drops.Choice(choices);
        if (medium == SurveyWalker.Medium.Surface) return best;
        var spike = SpikeHand();
        foreach (var box in _boxes)
        {
            if (box.IsQueuedForDeletion()) continue;
            var choice = box.Choice(_player, spike, choices);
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
            case PatrolInteractionKind.TakeLooseItem:
                TakeLoose((HandheldItem)choice.Target);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(choice), choice.Kind, "Not a locker interaction.");
        }
    }

    internal void Take(HandheldItem item)
    {
        var box = OwnerOf(item);
        if (!box.CanTake(_player, item)) return;
        if (Receive(item, false)) box.Surrender(item);
        else box.Refuse(UiText.Label("UI_SALVAGE_FULL"));
    }

    private void TakeLoose(HandheldItem item)
    {
        if (_player.CurrentMedium == SurveyWalker.Medium.Diving || !_drops.CanTake(item)) return;
        var afloat = _player.CurrentMedium == SurveyWalker.Medium.Surface;
        if (Receive(item, afloat)) _drops.FinishTake(item);
        else Report(afloat ? "UI_SALVAGE_WATER_FULL" : "UI_SALVAGE_FULL");
    }

    private bool Receive(HandheldItem item, bool afloat)
    {
        var hands = _player.Hands;
        if (!afloat)
        {
            foreach (var hand in KeeperHands.All)
            {
                if (!hands.CanTakeIntoHand(hand, item)) continue;
                hands.TakeIntoHand(hand, item);
                _player.PresentSalvagePickup(hand, false);
                return true;
            }
        }
        if (hands.FirstEmptyHook() is not { } hook) return false;
        hands.HangFromWorld(hook, item);
        var gesture = hook is ChestHook.Left or ChestHook.MiddleLeft ? KeeperHand.Left : KeeperHand.Right;
        _player.PresentSalvagePickup(gesture, afloat);
        return true;
    }

    private void Report(string key)
    {
        if (_voyage != null) _voyage.ShowInteractionNotice(UiText.Label(key));
        else _station.Audio.CaptionKey(key, _player.GlobalPosition, AcousticCaptionPriority.Interaction);
    }

    private RustedBox OwnerOf(HandheldItem item)
    {
        foreach (var box in _boxes)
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
        Array.Clear(_pendingDrops);
        _player.CancelSalvagePickup();
        foreach (var box in _boxes) box.Abort();
        Present(default);
    }

    private void Register(Node node)
    {
        var box = (RustedBox)node;
        box.BindPatrol(_station.Audio, _station.GetPathTo(node).ToString());
        if (!_boxes.Add(box)) throw new InvalidOperationException($"{box.Name} is already registered for patrol.");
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
        _drops.Dispose();
    }
}
