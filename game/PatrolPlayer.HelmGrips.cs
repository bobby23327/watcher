using Godot;

public partial class PatrolPlayer
{
    private const float GripPickRadius = .030f;
    private const float DeckReachSeconds = .46f;
    private const float LeaveHelmGripAt = .19f, ArriveAtDeckGripAt = .77f, CloseDeckGripAt = .80f;
    private static readonly Vector3 HornGripClearance = new(-.050f, .040f, .090f);
    private bool _hornHover;
    private bool _hornActive;
    private bool _hornHeld;
    private float _hornReach;

    private bool CursorHitsHornGrip(Vector2 cursor)
    {
        var point = _helmBoat.DeckDevices.HornGrip.GetGlobalTransformInterpolated().Origin;
        if (!Lens.IsPositionInFrustum(point)) return false;
        var center = Lens.UnprojectPosition(point);
        float radius = center.DistanceTo(Lens.UnprojectPosition(point + Lens.GlobalBasis.X * GripPickRadius));
        return center.DistanceSquaredTo(cursor) <= radius * radius;
    }

    private void BeginHornGrip()
    {
        _hornActive = true;
        _hornHeld = true;
    }

    private void ReleaseHornGrip()
    {
        if (!_hornHeld) return;
        _hornHeld = false;
        _helmBoat.DeckDevices.SetHornHeld(false);
    }

    private void ResetDeckGrips()
    {
        ReleaseHornGrip();
        _hornHover = _hornActive = false;
        _hornReach = 0f;
    }

    private void AdvanceDeckGrip(float delta)
    {
        if (!_hornActive) return;
        float step = delta / DeckReachSeconds;
        _hornReach = Mathf.MoveToward(_hornReach, _hornHeld ? 1f : 0f, step);
        if (_hornHeld && _hornReach == 1f) _helmBoat.DeckDevices.SetHornHeld(true);
        if (!_hornHeld && _hornReach == 0f) _hornActive = false;
    }

    private bool DeckGripContact(KeeperHand hand, out KeeperHandContact contact)
    {
        contact = default;
        if (!_hornActive || hand != KeeperHand.Left || _hornReach == 0f) return false;
        contact = HornGripPose(hand, _hornReach);
        return CanTouch(hand, contact);
    }

    private KeeperHandContact HornGripPose(KeeperHand hand, float phase)
    {
        var helm = _helmBoat.HelmContact(hand);
        if (phase <= LeaveHelmGripAt)
            return _hornHeld ? OpenDeckHand(helm.WorldPalm) : helm;
        var target = _helmBoat.DeckDevices.HornContact(hand);
        if (phase >= ArriveAtDeckGripAt)
            return _hornHeld && phase >= CloseDeckGripAt ? target : OpenDeckHand(target.WorldPalm);
        return OpenDeckHand(HornGripTravel(helm.WorldPalm, target.WorldPalm, phase));
    }

    private Transform3D HornGripTravel(Transform3D from, Transform3D to, float phase)
    {
        float travel = Mathf.SmoothStep(LeaveHelmGripAt, ArriveAtDeckGripAt, phase);
        // Clear the wheel and instrument bank toward the pilot even as the hull rolls.
        var raised = _helm.GetGlobalTransformInterpolated().Basis * HornGripClearance;
        var position = from.Origin.Lerp(to.Origin, travel) + raised * (4f * travel * (1f - travel));
        return new(from.Basis.Slerp(to.Basis, travel), position);
    }

    private static KeeperHandContact OpenDeckHand(Transform3D palm) => new(palm, KeeperGrip.Relaxed, 0f, 0f);
}
