using Godot;

internal sealed partial class VoyageRuntime
{
    private const string UseAction = "patrol_interact";
    private const string AnchorAction = "voyage_anchor";
    private const string TieAction = "voyage_tie";
    private const string BeaconAction = "voyage_beacon";
    private const float LadderReach = 2.1f;
    private const float QuayReach = 1.8f;
    private const float HelmReach = 2.3f;
    private static readonly float HelmBoardingPitch = Mathf.DegToRad(-13f);
    private const float DeckArrivalTolerance = 0.24f;
    private const float TieReach = 3.5f;
    private const float TieSpeed = 0.80f;
    private const float InstrumentRange = 5f;
    private const float QuayTransferReach = 6.5f;
    private const float FacingQuayCosine = 0.75f;

    private enum Interaction { None, Helm, ClimbAboard, StepAshore, Anchor, Tie, TuneBeacon, RetryShore }
    private Interaction _requested;
    private VoyageBeacon? _tunedBeacon;
    private VoyageBeacon BearingTarget => _tunedBeacon ?? _chart.BeaconFrom(_lastBerth.Id);
    private bool CanTuneBeacon => _player.Piloting && _chart.Berths.Count > 2;

    internal void ClearPendingInteraction() => _requested = Interaction.None;

    internal bool ReceiveInput(InputEvent input)
    {
        if (!HasPatrolInput) return false;
        if (_pending != null) return RetryPlacement(input);
        Interaction requested = Interaction.None;
        if (input.IsActionPressed(UseAction)) requested = ShoreInteraction();
        else if (input.IsActionPressed(AnchorAction) && IsAboard()) requested = Interaction.Anchor;
        else if (input.IsActionPressed(TieAction) && IsAboard()) requested = Interaction.Tie;
        else if (input.IsActionPressed(BeaconAction) && CanTuneBeacon) requested = Interaction.TuneBeacon;
        if (requested == Interaction.None) return false;
        _requested = requested;
        return true;
    }

    private bool RetryPlacement(InputEvent input)
    {
        if (_loadingSeconds < RestoreWarningSeconds || !input.IsActionPressed(UseAction)) return false;
        _stream.Retry();
        _loadingSeconds = 0f;
        return true;
    }

    private Interaction ShoreInteraction()
    {
        // Physics may finish registering shore collision between the previous prompt and this input.
        if (_waitingForShore && !_stream.RequiredReady(_frame.ChartPoint(Xz(_player.GlobalPosition))))
            return Interaction.RetryShore;
        return PlayerTarget();
    }

    private Interaction PlayerTarget()
    {
        if (_player.Piloting) return Interaction.Helm;
        if (CanStepAshore()) return Interaction.StepAshore;
        if (Near(_boat.Seat.GlobalPosition, HelmReach) && IsAboard()) return Interaction.Helm;
        if (Near(_boat.Ladder.GlobalPosition, LadderReach)) return Interaction.ClimbAboard;
        if (IsTiedAtPlayerQuay()) return Interaction.ClimbAboard;
        return Interaction.None;
    }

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

    private bool IsTiedAtPlayerQuay() => _boat.Mooring == BoatMooring.Tied &&
        TryBerth(_tiedBerth, out var berth) && Near(_frame.LocalPosition(berth.Land), QuayReach);

    private bool CanStepAshore()
    {
        var home = _chart.HomeBerth;
        if (_boat.Mooring != BoatMooring.Tied || _tiedBerth != home.Id || !IsAboard()) return false;
        var toQuay = Xz(_frame.LocalPosition(home.Land) - _player.GlobalPosition);
        if (toQuay.LengthSquared() > QuayTransferReach * QuayTransferReach) return false;
        var looking = Xz(-_player.Lens.GlobalBasis.Z).Normalized();
        return looking.Dot(toQuay.Normalized()) >= FacingQuayCosine;
    }

    private void StepAshore()
    {
        if (!CanStepAshore()) return;
        var home = _chart.HomeBerth;
        var feet = _frame.LocalPosition(home.LandingFeet);
        if (!_stream.RequiredReady(Xz(home.Land)) || !_player.HasStandingRoom(feet))
        {
            NotifyPlayer("码头落脚处受阻");
            return;
        }
        _player.PlaceVoyager(feet, _player.VoyageYaw, _player.VoyagePitch, Vector3.Zero);
        _submersion.CameraRelocated(_player.Lens);
    }

    private void ResolveInteraction()
    {
        var requested = _requested;
        _requested = Interaction.None;
        if (requested == Interaction.RetryShore) { _stream.Retry(); return; }
        if (!HasPatrolInput || _waitingForShore) return;
        switch (requested)
        {
            case Interaction.Helm: ToggleHelm(); break;
            case Interaction.ClimbAboard: GoToDeck(); break;
            case Interaction.StepAshore: StepAshore(); break;
            case Interaction.Anchor: ToggleAnchor(); break;
            case Interaction.Tie: ToggleTie(); break;
            case Interaction.TuneBeacon: TuneBeacon(); break;
        }
    }

    private void ToggleHelm()
    {
        if (_player.Piloting) { GoToDeck(); return; }
        if (PlayerTarget() != Interaction.Helm) return;
        _player.TakeHelm(_boat.Seat, _boat.Seat.GlobalRotation.Y, HelmBoardingPitch);
        _submersion.CameraRelocated(_player.Lens);
    }

    private void GoToDeck()
    {
        if (!_player.Piloting && PlayerTarget() != Interaction.ClimbAboard) return;
        Vector3 feet = _boat.DeckExit.GlobalPosition;
        if (!_player.HasStandingRoom(feet))
        {
            NotifyPlayer("甲板落脚处受阻");
            return;
        }
        _player.PlaceVoyager(feet, _boat.Seat.GlobalRotation.Y, 0f, Vector3.Zero);
        _submersion.CameraRelocated(_player.Lens);
    }

    private void ToggleAnchor()
    {
        if (!IsAboard()) return;
        if (_boat.TryAnchor())
            NotifyPlayer(_boat.Mooring == BoatMooring.Anchored ? "已下锚" : "已起锚");
        else
            NotifyPlayer("无法下锚。请解缆、降速并选择合适水深及回转空间。");
    }

    private void ToggleTie()
    {
        if (!IsAboard()) return;
        if (_boat.Mooring == BoatMooring.Tied)
        {
            _boat.Release();
            _tiedBerth = null;
            NotifyPlayer("已解缆");
        }
        else if (TryNearestBerth(out var berth) && _boat.Mooring == BoatMooring.Free
            && _boat.VelocityXZ.LengthSquared() <= TieSpeed * TieSpeed)
            TieAt(berth);
        else
            NotifyPlayer("系缆前请起锚并低速驶近泊位");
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
        NotifyPlayer("已系缆  ·  更新安全泊位");
    }

    private void TuneBeacon()
    {
        var next = _chart.NextBeacon(BearingTarget, _lastBerth.Id);
        _tunedBeacon = next;
        NotifyPlayer($"目标岛 {next.Callsign}");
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

    private string InteractionHint() => PlayerTarget() switch
    {
        Interaction.Helm when CanTuneBeacon => "E 离开驾驶位  ·  R 锚  ·  T 缆绳  ·  B 换目标岛",
        Interaction.Helm when _player.Piloting => "E 离开驾驶位  ·  R 锚  ·  T 缆绳",
        Interaction.Helm when _tiedBerth == _chart.HomeBerth.Id => "E 驾驶小艇  ·  面向码头按 E 上岸  ·  T 缆绳",
        Interaction.Helm => "E 驾驶小艇  ·  R 锚  ·  T 缆绳",
        Interaction.ClimbAboard => "E 登上甲板",
        Interaction.StepAshore => "E 跨回码头",
        _ => "",
    };
}
