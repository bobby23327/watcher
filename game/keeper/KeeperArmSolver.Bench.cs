using Godot;
using System;

internal sealed partial class KeeperArmSolver
{
    internal const float BenchFlexion = 52f * Mathf.Pi / 180f;
    internal const float BenchDeviation = 29f * Mathf.Pi / 180f;
    internal const float BenchForearmAndWristTwist = 76f * Mathf.Pi / 180f;
    private const float CylinderShaftTilt = 52f * Mathf.Pi / 180f;
    private const float DialPinchTilt = 76f * Mathf.Pi / 180f;
    private const float BenchPalmTolerance = .022f;
    private const int BenchFitPasses = 4;
    private readonly Quaternion _benchNeutral;
    private (KeeperContactPose Approach, float Twist)? _benchRoll;

    private readonly record struct BenchFit(Transform3D Palm, float Cost, bool Reachable, float RequestedTwist);

    internal Transform3D PresentBenchGrip(Transform3D palm, KeeperGrip grip, KeeperContactPose pose)
    {
        var fit = FitBenchGrip(palm, GripOffset, grip, pose);
        _benchRoll = (pose, fit.RequestedTwist);
        return fit.Palm;
    }

    internal void EndBenchGrip() => _benchRoll = null;

    internal bool TryFitBenchGrip(Transform3D palm, KeeperGrip grip, KeeperContactPose pose, out float cost)
    {
        var fit = FitBenchGrip(palm, SocketOffset(_side, grip), grip, pose);
        cost = fit.Cost;
        return fit.Reachable;
    }

    private BenchFit FitBenchGrip(Transform3D palm, Vector3 offset, KeeperGrip grip, KeeperContactPose pose)
    {
        float tiltLimit = BenchTiltLimit(grip);
        var chest = _rig.GetBoneGlobalPose(_chest);
        var target = chest.AffineInverse() * palm;
        var authored = BenchApproach(target.Basis.Orthonormalized().GetRotationQuaternion(), pose);
        var (elbow, wrist, _, _) = PlaceWrist(target.Origin, authored, offset);
        var gripAxis = Vector3.Forward.Cross(PalmFacing(_side));
        var shaft = authored * gripAxis;
        var requested = TurnAroundShaft(authored, shaft, elbow.DirectionTo(target.Origin));
        float? previousTwist = _benchRoll is { } roll && roll.Approach == pose ? roll.Twist : null;
        var hand = requested;
        Quaternion neutral = _benchNeutral;
        float twist = 0f;
        for (int pass = 0; pass < BenchFitPasses; pass++)
        {
            (elbow, wrist, _, _) = PlaceWrist(target.Origin, hand, offset);
            var lower = elbow.DirectionTo(wrist);
            neutral = ForearmRotation(lower, _shoulder.DirectionTo(elbow).Cross(lower).Normalized()) * _benchNeutral;
            hand = LimitBenchWrist(neutral, requested, previousTwist, out twist);
        }
        float tilt = shaft.AngleTo(hand * gripAxis);
        float error = (wrist + hand * offset).DistanceTo(target.Origin);
        var adjusted = chest * new Transform3D(new Basis(hand), target.Origin);
        return new(adjusted, neutral.AngleTo(hand) + tilt, error <= BenchPalmTolerance && tilt <= tiltLimit, twist);
    }

    // A dial is pinched at its rim, so it tolerates more obliquity than a wrapped shaft.
    private static float BenchTiltLimit(KeeperGrip grip) => grip switch
    {
        KeeperGrip.Cylinder => CylinderShaftTilt,
        KeeperGrip.Pinch => DialPinchTilt,
        _ => throw new ArgumentOutOfRangeException(nameof(grip))
    };

    private static Quaternion BenchApproach(Quaternion authored, KeeperContactPose pose) => pose switch
    {
        KeeperContactPose.BenchGrip => authored,
        KeeperContactPose.OppositeBenchGrip => authored * new Quaternion(Vector3.Forward, Mathf.Pi),
        _ => throw new ArgumentOutOfRangeException(nameof(pose))
    };

    private static Quaternion TurnAroundShaft(Quaternion authored, Vector3 shaft, Vector3 reach)
    {
        const float AxialApproach = .025f, ClearApproach = .18f;
        var around = reach.Slide(shaft);
        float weight = Mathf.SmoothStep(AxialApproach, ClearApproach, around.Length());
        if (weight <= 0f) return authored;
        float turn = (authored * Vector3.Forward).SignedAngleTo(around.Normalized(), shaft);
        return (new Quaternion(shaft, turn * weight) * authored).Normalized();
    }

    private Quaternion LimitBenchWrist(Quaternion neutral, Quaternion requested, float? previousTwist, out float twist)
    {
        var relative = neutral.Inverse() * requested;
        var forward = relative * Vector3.Forward;
        var tangent = forward.Slide(Vector3.Forward);
        var across = tangent.LengthSquared() > .000001f ? tangent.Normalized() : PalmFacing(_side);
        var axis = Vector3.Forward.Cross(across).Normalized();
        float bend = Vector3.Forward.AngleTo(forward);
        var roll = new Quaternion(axis, -bend) * relative;
        float wrapped = Mathf.Wrap(-2f * Mathf.Atan2(roll.Z, roll.W), -Mathf.Pi, Mathf.Pi);
        // Retain the same pronation branch when the requested roll crosses half a turn.
        twist = previousTwist is { } previous ? previous + Mathf.AngleDifference(previous, wrapped) : wrapped;
        float flexion = across.Dot(PalmFacing(_side)) / BenchFlexion;
        float deviation = across.Dot(ThumbSide(_side)) / BenchDeviation;
        float limit = 1f / Mathf.Sqrt(flexion * flexion + deviation * deviation);
        var swing = new Quaternion(axis, Mathf.Min(bend, limit));
        var axial = new Quaternion(Vector3.Forward, Mathf.Clamp(twist, -BenchForearmAndWristTwist, BenchForearmAndWristTwist));
        return (neutral * swing * axial).Normalized();
    }
}
