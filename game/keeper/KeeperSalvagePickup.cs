using Godot;

internal sealed class KeeperSalvagePickup
{
    private const float Duration = .20f, LandLift = .055f, LandWristPitch = .12f, SwimWristPitch = .22f;
    private const float SwimCupOnGrab = .9f;
    private static readonly Vector3 SwimScoop = new(.105f, .11f, .075f);
    private KeeperHand _hand;
    private bool _afloat;
    private float _remaining;

    internal void Begin(KeeperHand hand, bool afloat)
    {
        KeeperHands.Slot(hand);
        (_hand, _afloat, _remaining) = (hand, afloat, Duration);
    }

    internal void Cancel() => _remaining = 0;

    internal (KeeperPalmPose Left, KeeperPalmPose Right) Advance(
        (KeeperPalmPose Left, KeeperPalmPose Right) pair, float dt)
    {
        if (_remaining <= 0) return pair;
        _remaining = Mathf.Max(0, _remaining - dt);
        float rise = Mathf.Sin(Mathf.Pi * _remaining / Duration);
        float weight = rise * rise;
        return _hand == KeeperHand.Left
            ? (Pose(pair.Left, weight), pair.Right) : (pair.Left, Pose(pair.Right, weight));
    }

    private KeeperPalmPose Pose(KeeperPalmPose pose, float weight)
    {
        bool stroke = _afloat && pose.Source == KeeperHandPoseSource.Swim;
        if (!stroke && pose.Source is not (KeeperHandPoseSource.Carry or KeeperHandPoseSource.Relaxed)) return pose;
        float towardChest = _hand == KeeperHand.Left ? 1 : -1;
        var lift = _afloat ? new Vector3(towardChest * SwimScoop.X, SwimScoop.Y, SwimScoop.Z) : Vector3.Up * LandLift;
        float pitch = _afloat ? SwimWristPitch : LandWristPitch;
        var palm = new Transform3D(new Basis(Vector3.Right, weight * pitch) * pose.Palm.Basis, pose.Palm.Origin + weight * lift);
        return pose with { Palm = palm, SwimCup = stroke ? Mathf.Lerp(pose.SwimCup, SwimCupOnGrab, weight) : pose.SwimCup };
    }
}
