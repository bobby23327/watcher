using Godot;

public partial class PatrolPlayer
{
    private enum DeckGrip { Lamp, Horn }
    private const float GripPickRadius = .030f;
    private const float DeckReachSeconds = .46f;
    private const float LeaveHelmGripAt = .19f, ArriveAtDeckGripAt = .77f, CloseDeckGripAt = .80f;
    private static readonly Vector3 AimGripClearance = new(.040f, .065f, .100f);
    private static readonly Vector3 HornGripClearance = new(-.050f, .040f, .090f);
    private DeckGrip? _deckHover;
    private DeckGrip? _deckGrip;
    private bool _deckHeld;
    private float _lampReach, _hornReach;

    private DeckGrip? FindDeckGrip(Vector2 cursor)
    {
        var devices = _helmBoat.DeckDevices;
        if (CursorHitsGrip(cursor, devices.AimGrip)) return DeckGrip.Lamp;
        if (CursorHitsGrip(cursor, devices.HornGrip)) return DeckGrip.Horn;
        return null;
    }

    private bool CursorHitsGrip(Vector2 cursor, Marker3D marker)
    {
        var point = marker.GetGlobalTransformInterpolated().Origin;
        if (!Lens.IsPositionInFrustum(point)) return false;
        var center = Lens.UnprojectPosition(point);
        float radius = center.DistanceTo(Lens.UnprojectPosition(point + Lens.GlobalBasis.X * GripPickRadius));
        return center.DistanceSquaredTo(cursor) <= radius * radius;
    }

    private void BeginDeckGrip(DeckGrip grip)
    {
        _deckGrip = grip;
        _deckHeld = true;
    }

    private void ReleaseDeckGrip()
    {
        if (!_deckHeld) return;
        _deckHeld = false;
        if (_deckGrip == DeckGrip.Horn) _helmBoat.DeckDevices.SetHornHeld(false);
    }

    private void ResetDeckGrips()
    {
        ReleaseDeckGrip();
        _deckHover = _deckGrip = null;
        _lampReach = _hornReach = 0f;
    }

    private void AdvanceDeckGrip(float delta)
    {
        if (!_deckGrip.HasValue) return;
        float step = delta / DeckReachSeconds;
        bool pullingHorn = HoldsDeckGrip(DeckGrip.Horn);
        _lampReach = Mathf.MoveToward(_lampReach, HoldsDeckGrip(DeckGrip.Lamp) ? 1f : 0f, step);
        _hornReach = Mathf.MoveToward(_hornReach, pullingHorn ? 1f : 0f, step);
        if (pullingHorn && _hornReach == 1f) _helmBoat.DeckDevices.SetHornHeld(true);
        if (!_deckHeld && DeckReach(_deckGrip.Value) == 0f)
            _deckGrip = _lampReach > 0f ? DeckGrip.Lamp : _hornReach > 0f ? DeckGrip.Horn : null;
    }

    private bool HoldsDeckGrip(DeckGrip grip) => _deckHeld && _deckGrip == grip;
    private float DeckReach(DeckGrip grip) => grip == DeckGrip.Lamp ? _lampReach : _hornReach;

    private void PanHeldLamp(Vector2 radians)
    {
        if (HoldsDeckGrip(DeckGrip.Lamp) && _lampReach > CloseDeckGripAt)
            _helmBoat.DeckDevices.AimBy(-radians);
    }

    private bool DeckGripContact(KeeperHand hand, out KeeperHandContact contact)
    {
        contact = default;
        if (!_deckGrip.HasValue) return false;
        var grip = hand == KeeperHand.Right ? DeckGrip.Lamp : DeckGrip.Horn;
        float phase = DeckReach(grip);
        if (phase == 0f) return false;
        contact = DeckGripPose(hand, grip, phase);
        return CanTouch(hand, contact);
    }

    private KeeperHandContact DeckGripPose(KeeperHand hand, DeckGrip grip, float phase)
    {
        bool holding = HoldsDeckGrip(grip);
        if (phase <= LeaveHelmGripAt)
        {
            var helm = DeckGripOrigin(hand);
            return holding ? OpenDeckHand(helm.WorldPalm) : helm;
        }
        var devices = _helmBoat.DeckDevices;
        var target = grip == DeckGrip.Lamp ? devices.AimContact(hand) : devices.HornContact(hand);
        if (phase >= ArriveAtDeckGripAt)
            return holding && phase >= CloseDeckGripAt ? target : OpenDeckHand(target.WorldPalm);
        return OpenDeckHand(DeckGripTravel(grip, DeckGripOrigin(hand).WorldPalm, target.WorldPalm, phase));
    }

    private KeeperHandContact DeckGripOrigin(KeeperHand hand) =>
        hand == KeeperHand.Right && _panelReach > 0f ? PanelHandContact() : _helmBoat.HelmContact(hand);

    private Transform3D DeckGripTravel(DeckGrip grip, Transform3D from, Transform3D to, float phase)
    {
        float travel = Mathf.SmoothStep(LeaveHelmGripAt, ArriveAtDeckGripAt, phase);
        // Clear the wheel and instrument bank toward the pilot even as the hull rolls.
        var clearance = grip == DeckGrip.Lamp ? AimGripClearance : HornGripClearance;
        var raised = _helm.GetGlobalTransformInterpolated().Basis * clearance;
        var position = from.Origin.Lerp(to.Origin, travel) + raised * (4f * travel * (1f - travel));
        return new(from.Basis.Slerp(to.Basis, travel), position);
    }

    private static KeeperHandContact OpenDeckHand(Transform3D palm) => new(palm, KeeperGrip.Relaxed, 0f, 0f);
}
