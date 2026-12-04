using Godot;

internal enum KeeperHandPoseSource { Carry, Relaxed, Swim, Shield, Brace, Support, Device, Transfer }

internal readonly record struct KeeperPalmPose(Transform3D Palm, KeeperGrip Grip, float Radius = .023f,
    float Press = 0, KeeperHandPoseSource Source = KeeperHandPoseSource.Relaxed, Vector3? UsePad = null,
    float SwimCup = 0, float ShapeWeight = 1, bool FollowHeldSwing = false);

internal partial class KeeperArmModifier : SkeletonModifier3D
{
    internal const float LanternWristLimit = .90f;
    internal KeeperHands Hands { private get; init; }
    private KeeperArmSolver _left, _right;
    private KeeperPalmPose _leftTarget, _rightTarget;
    private float _fingerBlend;
    private bool _sampled;

    public override void _Ready()
    {
        var rig = GetSkeleton();
        _left = new(rig, KeeperHand.Left);
        _right = new(rig, KeeperHand.Right);
    }

    internal Transform3D RestPalm(KeeperHand hand) => (hand == KeeperHand.Left ? _left : _right).RestPalm;

    internal bool CanReachPalm(KeeperHand hand, Transform3D palm, KeeperGrip grip, float tolerance) =>
        (hand == KeeperHand.Left ? _left : _right).CanReachPalm(palm, grip, tolerance);

    internal bool TryFitBenchGrip(KeeperHand hand, Transform3D palm, KeeperGrip grip, KeeperContactPose pose, out float cost) =>
        (hand == KeeperHand.Left ? _left : _right).TryFitBenchGrip(palm, grip, pose, out cost);

    internal Transform3D PresentContact(KeeperHand hand, Transform3D palm, KeeperGrip grip, KeeperContactPose pose)
    {
        var arm = hand == KeeperHand.Left ? _left : _right;
        if (pose is KeeperContactPose.BenchGrip or KeeperContactPose.OppositeBenchGrip)
            return arm.PresentBenchGrip(palm, grip, pose);
        arm.EndBenchGrip();
        return palm;
    }

    internal void EndBenchGrip(KeeperHand hand) => (hand == KeeperHand.Left ? _left : _right).EndBenchGrip();

    internal (KeeperPalmPose Left, KeeperPalmPose Right) Palms => (_leftTarget, _rightTarget);

    internal void Present(KeeperPalmPose left, KeeperPalmPose right, float dt)
    {
        (_leftTarget, _rightTarget) = (left, right);
        _fingerBlend = 1 - Mathf.Exp(-19 * dt);
        _sampled = true;
    }

    public override void _ProcessModificationWithDelta(double delta)
    {
        if (!_sampled) return;
        Solve(_left, KeeperHand.Left, _leftTarget);
        Solve(_right, KeeperHand.Right, _rightTarget);
    }

    private void Solve(KeeperArmSolver arm, KeeperHand hand, KeeperPalmPose pose)
    {
        arm.Solve(pose.Palm, pose.Grip, pose.Radius, pose.Press, _fingerBlend, pose.UsePad, pose.SwimCup,
            pose.ShapeWeight, followForearm: pose.Source == KeeperHandPoseSource.Relaxed,
            wristLimit: pose.FollowHeldSwing ? LanternWristLimit : Mathf.Pi);
        Hands.SetGripOffset(hand, arm.GripOffset);
    }
}
