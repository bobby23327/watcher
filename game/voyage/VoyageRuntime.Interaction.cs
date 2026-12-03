using Godot;
using System;
using Kind = PatrolInteractionKind;

internal sealed partial class VoyageRuntime
{
    private const float LadderReach = 2.1f;
    private const float QuayReach = 1.8f;
    private const float HelmReach = 2.3f;
    private static readonly float HelmBoardingPitch = Mathf.DegToRad(-17f);
    private const float DeckArrivalTolerance = 0.24f;
    private const float TieReach = 3.5f;
    private const float TieSpeed = 0.80f;
    private const float InstrumentRange = 5f;
    private const float QuayTransferReach = 6.5f;
    private const float FacingQuayCosine = 0.75f;

    private VoyageBeacon? _tunedBeacon;
    private VoyageBeacon BearingTarget => _tunedBeacon ?? _chart.BeaconFrom(_lastBerth.Id);
    internal bool AllowsInteractionInput => HasPatrolInput &&
        (_pending == null ? _approachBlock.IsBlocked || _player.HasControlInput : _loadingSeconds >= RestoreWarningSeconds);
    internal bool CanRetryGeometry => _approachBlock.State == ApproachState.Retryable;
    internal bool AllowsHandInput => HasPatrolInput && _pending == null && !_approachBlock.IsBlocked && _player.HasControlInput;

    internal void ClearPendingInteraction()
    {
        _player.CancelInteractions();
        if (IsInstanceValid(_hint)) _hint.Text = _noticeTime > 0f ? _notice : "";
    }

    internal (PatrolInteractionChoice Use, PatrolInteractionChoice Bearing,
        PatrolInteractionChoice Anchor, PatrolInteractionChoice Tie) InteractionChoices()
    {
        if (!HasPatrolInput) return default;
        if (_pending != null || _approachBlock.IsBlocked) return (PlacementChoice(), default, default, default);
        if (!_player.HasControlInput || !IsInstanceValid(_boat) || !_boat.IsInsideTree() || _boat.IsQueuedForDeletion()) return default;
        if (_player.BoardingBoat) return (new(Kind.TakeHelm, _boat.Seat), default, default, default);
        bool aboard = IsAboard();
        var choice = BoatUseChoice(aboard);
        if (!aboard && _player.CurrentMedium == SurveyWalker.Medium.Land && !_player.PresentingBoatTransfer)
            choice = ShoreUseChoice(choice);
        return (choice, BearingChoice(), aboard ? new(Kind.Anchor, _boat) : default,
            aboard ? new(Kind.Tie, _boat) : default);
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
        if (aboard) return DeckUseChoice();
        var ladder = _boat.NearestLadder(_player.GlobalPosition);
        if (Near(ladder.GlobalPosition, LadderReach))
            return AimAt(Kind.Board, ladder, ladder.GlobalPosition, "ladder");
        if (AtTiedQuay()) return AimAt(Kind.Board, _boat.DeckExit, _boat.DeckExit.GlobalPosition, "quay");
        return default;
    }

    private PatrolInteractionChoice DeckUseChoice()
    {
        if (CanStepAshore())
            return AimAt(Kind.StepAshore, _boat, _frame.LocalPosition(_chart.HomeBerth.Land), "quay");
        var choice = Near(_boat.Seat.GlobalPosition, HelmReach)
            ? AimAt(Kind.TakeHelm, _boat.Seat, _boat.Seat.GlobalPosition, "helm") : default;
        var rack = BoatHookChoice();
        if (rack.Outranks(choice)) choice = rack;
        var locker = LockerChoice();
        if (locker.Outranks(choice)) choice = locker;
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

    private bool AtTiedQuay() => _boat.Mooring == BoatMooring.Tied && TryBerth(_tiedBerth, out var berth)
        && Near(_frame.LocalPosition(berth.Land), QuayReach);

    private bool CanStepAshore()
    {
        var home = _chart.HomeBerth;
        if (_boat.Mooring != BoatMooring.Tied || _tiedBerth != home.Id) return false;
        var toQuay = Xz(_frame.LocalPosition(home.Land) - _player.GlobalPosition);
        if (toQuay.LengthSquared() > QuayTransferReach * QuayTransferReach) return false;
        var looking = Xz(-_player.Lens.GlobalBasis.Z).Normalized();
        return looking.Dot(toQuay.Normalized()) >= FacingQuayCosine;
    }

    private void StepAshore()
    {
        var home = _chart.HomeBerth;
        var feet = _frame.LocalPosition(home.LandingFeet);
        if (!_stream.RequiredReady(Xz(home.Land)) || !_player.HasStandingRoom(feet))
        {
            NotifyPlayer(UiText.Label("UI_VOYAGE_QUAY_BLOCKED"));
            return;
        }
        ReturnBoatHook();
        _player.PlaceVoyager(feet, _player.VoyageYaw, _player.VoyagePitch, Vector3.Zero);
        _submersion.CameraRelocated(_player.Lens);
    }

    internal void ExecuteInteraction(Kind kind, Node3D target = null)
    {
        switch (kind)
        {
            case Kind.TakeHelm: TakeHelm(); break;
            case Kind.LeaveHelm:
            case Kind.Board: GoToDeck(); break;
            case Kind.StepAshore: StepAshore(); break;
            case Kind.Anchor: ToggleAnchor(); break;
            case Kind.Tie: ToggleTie(); break;
            case Kind.TakeBoatHook: _boatHook.Take(_player.Lens.GlobalTransform); break;
            case Kind.ReturnBoatHook: ReturnBoatHook(); break;
            case Kind.ReadBuoyLocker: InspectOffshoreBuoyLocker(); break;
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

    private void GoToDeck()
    {
        Vector3 feet = _boat.DeckExit.GlobalPosition;
        if (!_player.HasStandingRoom(feet))
        {
            NotifyPlayer(UiText.Label("UI_VOYAGE_DECK_BLOCKED"));
            return;
        }
        var start = _player.CaptureBoatTransfer(_boat);
        var action = DeckTransferAction();
        var ladder = action is KeeperBoatAction.BoardQuay or KeeperBoatAction.BoardLadder
            ? _boat.NearestLadder(_player.GlobalPosition) : null;
        _player.PlaceVoyager(feet, _boat.Seat.GlobalRotation.Y, 0f, Vector3.Zero);
        _player.StartBoatTransfer(_boat, action, start, ladder);
    }

    private KeeperBoatAction DeckTransferAction() => _player.Piloting ? KeeperBoatAction.LeaveHelm
        : _player.CurrentMedium == SurveyWalker.Medium.Land ? KeeperBoatAction.BoardQuay : KeeperBoatAction.BoardLadder;

    private void ToggleAnchor()
    {
        if (_boat.TryAnchor())
            NotifyPlayer(UiText.Label(_boat.Mooring == BoatMooring.Anchored ? "UI_VOYAGE_ANCHOR_LOWERED" : "UI_VOYAGE_ANCHOR_RAISED"));
        else
            NotifyPlayer(UiText.Label("UI_VOYAGE_ANCHOR_UNAVAILABLE"));
    }

    private void ToggleTie()
    {
        if (_boat.Mooring is BoatMooring.Tied or BoatMooring.TiedToBuoy)
        {
            CancelBoatHookAttempt();
            _boat.Release();
            _tiedBerth = null;
            NotifyPlayer(UiText.Label("UI_VOYAGE_UNTIED"));
        }
        else if (TryNearestBerth(out var berth) && _boat.Mooring == BoatMooring.Free
            && _boat.VelocityXZ.LengthSquared() <= TieSpeed * TieSpeed)
            TieAt(berth);
        else
            NotifyPlayer(UiText.Label("UI_VOYAGE_TIE_UNAVAILABLE"));
    }

    private void TieAt(VoyageBerth berth)
    {
        var relativeFeet = _boat.DeckExit.ToLocal(_player.GlobalPosition);
        bool ridingDeck = !_player.Piloting && IsAboard();
        _boat.Tie(_frame.LocalPosition(berth.Boat), berth.Yaw);
        if (ridingDeck) _player.PlaceVoyager(_boat.DeckExit.ToGlobal(relativeFeet), _player.VoyageYaw, _player.VoyagePitch, Vector3.Zero);
        _tiedBerth = berth.Id;
        _lastBerth = berth;
        _tunedBeacon = null;
        NotifyPlayer(UiText.Label("UI_VOYAGE_TIED"));
    }

    private void TuneBeacon()
    {
        var next = _chart.NextBeacon(BearingTarget, _lastBerth.Id);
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

    private bool TryNearestBerth(out VoyageBerth nearest)
    {
        float best = TieReach * TieReach;
        var position = _frame.ChartPoint(Xz(_boat.GlobalPosition));
        nearest = default;
        foreach (var berth in _chart.Berths)
        {
            float distance = position.DistanceSquaredTo(Xz(berth.Boat));
            if (distance > best || !_stream.RequiredReady(Xz(berth.Land))) continue;
            if (distance == best && nearest.Id != null && string.CompareOrdinal(berth.Id, nearest.Id) >= 0) continue;
            best = distance;
            nearest = berth;
        }
        return nearest.Id != null;
    }

    private bool TryBerth(string id, out VoyageBerth match)
    {
        foreach (var berth in _chart.Berths)
        {
            if (berth.Id != id) continue;
            match = berth;
            return true;
        }
        match = default;
        return false;
    }
}
