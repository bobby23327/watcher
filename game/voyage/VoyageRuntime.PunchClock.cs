using Godot;
using System;
using Kind = PatrolInteractionKind;

internal sealed partial class VoyageRuntime
{
    private const string WatchQuarters = "LighthouseSite/Quarters";
    private const string WatchDesk = "WatchRoom/ObservationDesk";
    private const string SaveClockScene = "res://world/quarters/save_punch_clock.tscn";
    private const float PunchReachMeters = 1.65f;
    private const float PunchFacingCosine = .82f;
    private SavePunchClock _saveClock;
    internal event Action PunchClockSaved;

    private void PrepareSaveClock()
    {
        _station.RegionActorAdded += MountSaveClock;
        _station.Clock.StoryMinuteChanged += ShowPunchClockTime;
        if (_station.GetNodeOrNull<Quarters>(WatchQuarters) is { } quarters) MountSaveClock(quarters);
    }

    private void MountSaveClock(Node3D region)
    {
        if (region is not Quarters || region != _station.GetNodeOrNull<Quarters>(WatchQuarters)) return;
        if (IsInstanceValid(_saveClock) && !_saveClock.IsQueuedForDeletion()) return;
        var scene = GD.Load<PackedScene>(SaveClockScene)
            ?? throw new InvalidOperationException($"Cannot load {SaveClockScene}.");
        var desk = region.GetNode<Node3D>(WatchDesk);
        _saveClock = scene.Instantiate<SavePunchClock>();
        desk.AddChild(_saveClock);
        _saveClock.BindAudio(_station.Audio);
        ShowPunchClockTime(_station.Clock.StoryMinuteOfDay);
    }

    private void ReleaseSaveClock()
    {
        if (IsInstanceValid(_station))
        {
            _station.RegionActorAdded -= MountSaveClock;
            if (IsInstanceValid(_station.Clock)) _station.Clock.StoryMinuteChanged -= ShowPunchClockTime;
        }
        if (IsInstanceValid(_saveClock) && !_saveClock.IsQueuedForDeletion()) _saveClock.QueueFree();
    }

    private void ShowPunchClockTime(int minuteOfDay)
    {
        if (IsInstanceValid(_saveClock) && !_saveClock.IsQueuedForDeletion()) _saveClock.ShowTime(minuteOfDay);
    }

    private PatrolInteractionChoice PunchClockChoice()
    {
        if (!IsInstanceValid(_saveClock) || !_saveClock.IsInsideTree() || _saveClock.IsQueuedForDeletion() ||
            _saveClock.Stamping || _saveWrite != null || _player.Piloting || _player.PresentingBoatTransfer) return default;
        var point = _saveClock.Aim.GlobalPosition;
        var choice = AimAt(Kind.PunchSaveClock, _saveClock, point, "watch_duty_punch_clock");
        if (choice.DistanceSquared > PunchReachMeters * PunchReachMeters || choice.Facing < PunchFacingCosine)
            return default;
        return ClearHookRay(_player.Lens.GlobalPosition, point) ? choice : default;
    }

    private void PunchSaveClock(Node3D target)
    {
        if (!ReferenceEquals(PunchClockChoice().Target, target) || target is not SavePunchClock clock) return;
        int minute = _station.Clock.StoryMinuteOfDay;
        var rejected = BeginSave(SavePayment.Card, result => PresentPunchReceipt(clock, minute, result));
        if (rejected is { } outcome) PresentPunchReceipt(clock, minute, outcome);
    }

    private void PresentPunchReceipt(SavePunchClock clock, int minute, SaveOutcome result)
    {
        if (result == SaveOutcome.Saved && IsInstanceValid(clock) && clock.IsInsideTree())
        {
            clock.PresentStamp(minute);
            PunchClockSaved?.Invoke();
        }
        NotifyPlayer(result == SaveOutcome.Saved
            ? UiText.Format("UI_SAVE_CARD_PUNCHED", Supplies.SaveCards) : SaveNotice(result));
    }

    internal bool TryPunchContact(KeeperHand hand, out KeeperHandContact contact)
    {
        contact = default;
        if (!IsInstanceValid(_saveClock) || !_saveClock.Stamping || _player.Hands.GetHeld(hand) != null) return false;
        if (hand == KeeperHand.Left && _player.Hands.GetHeld(KeeperHand.Right) == null &&
            _player.CanTouch(KeeperHand.Right, _saveClock.Contact(KeeperHand.Right))) return false;
        contact = _saveClock.Contact(hand);
        return _player.CanTouch(hand, contact);
    }
}
