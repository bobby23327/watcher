using Godot;
using System;
using Kind = PatrolInteractionKind;

internal sealed partial class VoyageRuntime
{
    private const float HelmReach = 2.3f;
    private static readonly float HelmBoardingPitch = Mathf.DegToRad(-17f);
    private const float DeckArrivalTolerance = 0.24f;
    private const float InstrumentRange = 5f;

    private VoyageBeacon? _tunedBeacon;
    private VoyageBeacon BearingTarget => _tunedBeacon ?? _chart.BeaconFrom(_chart.HomeBerth.Id);
    internal bool AllowsInteractionInput => HasPatrolInput &&
        (_pending == null ? _approachBlock.IsBlocked || _player.HasControlInput : _loadingSeconds >= RestoreWarningSeconds);
    internal bool CanRetryGeometry => _approachBlock.State == ApproachState.Retryable;
    internal bool AllowsHandInput => HasPatrolInput && _pending == null && !_approachBlock.IsBlocked && _player.HasControlInput;

    internal void ClearPendingInteraction()
    {
        _player.CancelInteractions();
        if (IsInstanceValid(_hint)) _hint.Text = _noticeTime > 0f ? _notice : "";
    }

    internal (PatrolInteractionChoice Use, PatrolInteractionChoice Bearing) InteractionChoices()
    {
        if (!HasPatrolInput) return default;
        if (_pending != null || _approachBlock.IsBlocked) return (PlacementChoice(), default);
        if (!_player.HasControlInput || !IsInstanceValid(_boat) || !_boat.IsInsideTree() || _boat.IsQueuedForDeletion()) return default;
        if (_player.IsClimbing || _player.PresentingBoatTransfer) return default;
        bool aboard = IsAboard();
        var choice = BoatUseChoice(aboard);
        if (!aboard && _player.CurrentMedium == SurveyWalker.Medium.Land)
            choice = ShoreUseChoice(choice);
        return (choice, BearingChoice());
    }

    private PatrolInteractionChoice ShoreUseChoice(PatrolInteractionChoice choice)
    {
        var clock = PunchClockChoice();
        if (clock.Outranks(choice)) choice = clock;
        var rest = KeeperRestChoice();
        if (rest.Outranks(choice)) choice = rest;
        var drop = SupplyDropChoice();
        return drop.Outranks(choice) ? drop : choice;
    }

    private PatrolInteractionChoice PlacementChoice()
    {
        if (_pending != null)
            return _loadingSeconds >= RestoreWarningSeconds ? new(Kind.RetryPlacement, this) : default;
        return CanRetryGeometry ? new(Kind.RetryGeometry, this) : default;
    }

    private PatrolInteractionChoice BoatUseChoice(bool aboard)
    {
        if (_player.Piloting) return new(Kind.LeaveHelm, _boat.Seat);
        return aboard ? DeckUseChoice() : default;
    }

    private PatrolInteractionChoice DeckUseChoice()
    {
        var choice = Near(_boat.Seat.GlobalPosition, HelmReach)
            ? AimAt(Kind.TakeHelm, _boat.Seat, _boat.Seat.GlobalPosition, "helm") : default;
        var rack = BoatHookChoice();
        if (rack.Outranks(choice)) choice = rack;
        var anchor = AnchorChoice();
        if (anchor.Outranks(choice)) choice = anchor;
        var offshore = OffshoreDeckChoice();
        return offshore.Outranks(choice) ? offshore : choice;
    }

    private PatrolInteractionChoice AimAt(Kind kind, Node3D target, Vector3 point, string id) =>
        PatrolInteractionChoice.Aim(kind, target, point, _player.Lens, id);

    private PatrolInteractionChoice BearingChoice() => _player.Piloting && _chart.Berths.Count > 2
        ? new(Kind.TuneBearing, _boat.BearingReceiver) : default;

    private bool IsAboard()
    {
        if (_player.Piloting) return true;
        // Boarding places the feet just above the sole before the next floor contact is recorded.
        return _player.CurrentMedium == SurveyWalker.Medium.Land
            && (Near(_boat.DeckExit.GlobalPosition, DeckArrivalTolerance)
                || FootContacts.TryFloor(_player, out var contact) && contact.Collider == _boat);
    }

    private bool Near(Vector3 interaction, float reach) =>
        interaction.DistanceSquaredTo(_player.GlobalPosition) <= reach * reach;

    internal void ExecuteInteraction(Kind kind, Node3D target = null)
    {
        switch (kind)
        {
            case Kind.TakeHelm: TakeHelm(); break;
            case Kind.LeaveHelm: LeaveHelm(); break;
            case Kind.TakeBoatHook: _boatHook.Take(_player.Lens.GlobalTransform); break;
            case Kind.ReturnBoatHook: ReturnBoatHook(); break;
            case Kind.OpenOffshoreCanister: OpenOffshoreCanister(); break;
            case Kind.RepairOffshoreHull: RepairOffshoreHull(); break;
            case Kind.PunchSaveClock: PunchSaveClock(target); break;
            case Kind.RestAtCot: RestAtCot(target); break;
            case Kind.TakeSupplyDrop: TakeSupplyDrop(target); break;
            case Kind.TuneBearing: TuneBeacon(); break;
            case Kind.RetryPlacement:
                _loadingSeconds = 0f;
                RetryVoyageGeometry();
                break;
            case Kind.RetryGeometry: RetryVoyageGeometry(); break;
            default: throw new ArgumentOutOfRangeException(nameof(kind));
        }
    }

    private void TakeHelm()
    {
        ReturnBoatHook();
        _player.AnimateHelmEntry(_boat, HelmBoardingPitch);
    }

    private void LeaveHelm()
    {
        Vector3 feet = _boat.DeckExit.GlobalPosition;
        if (!_player.HasStandingRoom(feet))
        {
            NotifyPlayer(UiText.Label("UI_VOYAGE_DECK_BLOCKED"));
            return;
        }
        var start = _player.CaptureBoatTransfer(_boat);
        _player.PlaceVoyager(feet, _boat.Seat.GlobalRotation.Y, 0f, Vector3.Zero);
        _player.StartBoatTransfer(_boat, KeeperBoatAction.LeaveHelm, start);
    }

    private void TuneBeacon()
    {
        var next = _chart.NextBeacon(BearingTarget, null);
        _tunedBeacon = next;
        NotifyPlayer(UiText.Format("UI_VOYAGE_DESTINATION", next.Callsign));
    }

    private void OperatePanel(HelmButton key)
    {
        switch (key)
        {
            case HelmButton.Sounding:
                float depth = SoundBoatDepth(Xz(_boat.GlobalPosition));
                NotifyPlayer(UiText.Format("UI_VOYAGE_SOUNDING", Mathf.Max(0, depth)));
                break;
            case HelmButton.Bearing: TuneBeacon(); break;
            case HelmButton.Hydrophone: ToggleOffshoreHydrophone(); break;
            default: OperateBoatSystem(key); break;
        }
    }

}
