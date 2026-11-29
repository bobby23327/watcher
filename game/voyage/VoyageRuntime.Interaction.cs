using Godot;
using System;
using Kind = PatrolInteractionKind;

internal sealed partial class VoyageRuntime
{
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

    private VoyageBeacon? _tunedBeacon;
    private VoyageBeacon BearingTarget => _tunedBeacon ?? _chart.BeaconFrom(_lastBerth.Id);
    internal bool AllowsInteractionInput => HasPatrolInput &&
        (_pending == null ? _waitingForShore || _player.HasControlInput : _loadingSeconds >= RestoreWarningSeconds);
    internal bool CanRetryShore => _waitingForShore && !_stream.RequiredReady(_frame.ChartPoint(Xz(_player.GlobalPosition)));
    internal bool AllowsHandInput => HasPatrolInput && _pending == null && !_waitingForShore && _player.HasControlInput;

    internal void ClearPendingInteraction()
    {
        _player.CancelInteractions();
        if (IsInstanceValid(_hint)) _hint.Text = _noticeTime > 0f ? _notice : "";
    }

    internal (PatrolInteractionChoice Use, PatrolInteractionChoice Bearing,
        PatrolInteractionChoice Anchor, PatrolInteractionChoice Tie) InteractionChoices()
    {
        if (!HasPatrolInput) return default;
        if (_pending != null || _waitingForShore) return (PlacementChoice(), default, default, default);
        if (!_player.HasControlInput || !IsInstanceValid(_boat) || !_boat.IsInsideTree() || _boat.IsQueuedForDeletion()) return default;
        bool aboard = IsAboard();
        return (BoatUseChoice(aboard), BearingChoice(), aboard ? new(Kind.Anchor, _boat, "R 锚") : default,
            aboard ? new(Kind.Tie, _boat, TiePrompt()) : default);
    }

    private PatrolInteractionChoice PlacementChoice()
    {
        if (_pending != null)
            return _loadingSeconds >= RestoreWarningSeconds ? new(Kind.RetryPlacement, _stream, "E 重试") : default;
        return CanRetryShore ? new(Kind.RetryShore, _stream, "E 重试") : default;
    }

    private PatrolInteractionChoice BoatUseChoice(bool aboard)
    {
        if (_player.Piloting) return new(Kind.LeaveHelm, _boat.Seat, "E 离开驾驶位  ·  按住空格 操作仪表");
        if (aboard) return DeckUseChoice();
        var ladder = _boat.NearestLadder(_player.GlobalPosition);
        if (Near(ladder.GlobalPosition, LadderReach))
            return AimAt(Kind.Board, ladder, ladder.GlobalPosition, "ladder", "E 登上甲板");
        if (TryPlayerQuay(out var quay)) return AimAt(Kind.Board, _boat.DeckExit, quay, "quay", "E 登上甲板");
        return default;
    }

    private PatrolInteractionChoice DeckUseChoice()
    {
        if (CanStepAshore())
            return AimAt(Kind.StepAshore, _boat, _frame.LocalPosition(_chart.HomeBerth.Land), "quay", "E 跨回码头");
        var choice = Near(_boat.Seat.GlobalPosition, HelmReach)
            ? AimAt(Kind.TakeHelm, _boat.Seat, _boat.Seat.GlobalPosition, "helm", "E 驾驶小艇") : default;
        var rack = BoatHookChoice();
        if (rack.Outranks(choice)) choice = rack;
        var locker = LockerChoice();
        if (locker.Outranks(choice)) choice = locker;
        var offshore = OffshoreDeckChoice();
        return offshore.Outranks(choice) ? offshore : choice;
    }

    private string TiePrompt() => _boat.Mooring switch
    {
        BoatMooring.TiedToBuoy => "T 解开浮标缆绳",
        BoatMooring.Free when CarryingBoatHook && _flotsam != null => "T 缆绳  ·  瞄准系泊环或回收点，按住左键 / LT 伸钩",
        BoatMooring.Free when CarryingBoatHook => "T 缆绳  ·  瞄准系泊环，按住左键 / LT 伸出船钩",
        _ => "T 缆绳",
    };

    private PatrolInteractionChoice AimAt(Kind kind, Node3D target, Vector3 point, string id, string prompt) =>
        PatrolInteractionChoice.Aim(kind, target, point, _player.Lens, id, prompt);

    private PatrolInteractionChoice BearingChoice() => _player.Piloting && _chart.Berths.Count > 2
        ? new(Kind.TuneBearing, _boat.BearingReceiver, "B 换目标岛") : default;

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

    private bool TryPlayerQuay(out Vector3 quay)
    {
        quay = default;
        if (_boat.Mooring != BoatMooring.Tied || !TryBerth(_tiedBerth, out var berth)) return false;
        quay = _frame.LocalPosition(berth.Land);
        return Near(quay, QuayReach);
    }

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
            NotifyPlayer("码头落脚处受阻");
            return;
        }
        ReturnBoatHook();
        _player.PlaceVoyager(feet, _player.VoyageYaw, _player.VoyagePitch, Vector3.Zero);
        _submersion.CameraRelocated(_player.Lens);
    }

    internal void ExecuteInteraction(Kind kind)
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
            case Kind.TuneBearing: TuneBeacon(); break;
            case Kind.RetryPlacement:
                _loadingSeconds = 0f;
                _stream.Retry();
                break;
            case Kind.RetryShore: _stream.Retry(); break;
            default: throw new ArgumentOutOfRangeException(nameof(kind));
        }
    }

    private void TakeHelm()
    {
        ReturnBoatHook();
        _player.TakeHelm(_boat.Seat, _boat.Seat.GlobalRotation.Y, HelmBoardingPitch);
        _submersion.CameraRelocated(_player.Lens);
    }

    private void GoToDeck()
    {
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
        if (_boat.TryAnchor())
            NotifyPlayer(_boat.Mooring == BoatMooring.Anchored ? "已下锚" : "已起锚");
        else
            NotifyPlayer("无法下锚。请解缆、降速并选择合适水深及回转空间。");
    }

    private void ToggleTie()
    {
        if (_boat.Mooring is BoatMooring.Tied or BoatMooring.TiedToBuoy)
        {
            CancelBoatHookAttempt();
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

    private void OperatePanel(HelmButton key)
    {
        switch (key)
        {
            case HelmButton.Sounding:
                float depth = SoundBoatDepth(Xz(_boat.GlobalPosition));
                NotifyPlayer($"回声测深  ·  水深 {Mathf.Max(0,depth):F1} 米");
                break;
            case HelmButton.Bearing: TuneBeacon(); break;
            case HelmButton.Hydrophone: ToggleOffshoreHydrophone(); break;
            default: throw new ArgumentOutOfRangeException(nameof(key));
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
