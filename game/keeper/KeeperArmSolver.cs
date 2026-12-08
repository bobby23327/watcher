using Godot;
using System;

public enum KeeperGrip { Relaxed, SideGrip, Handle, Pinch, Palm, Cylinder, Swim, Point }

internal sealed partial class KeeperArmSolver
{
    private const float SoftReachStart = .92f, SoftReachLimit = .98f;
    private const float ElbowClearance = .01f, PoleDeadZone = .12f;
    private readonly Skeleton3D _rig;
    private readonly int _chest;
    private KeeperBoneRotation _arm, _forearm, _twist, _hand;
    private readonly KeeperHand _side;
    private readonly Vector3 _shoulder, _restWrist, _restPole, _forearmAxis;
    private readonly Basis _upperRestFrameInverse, _forearmRestFrameInverse;
    private readonly float _upperLength, _lowerLength;
    private readonly KeeperFingers _fingers;
    private Vector3 _lastAxis, _lastPole;
    private float _forearmFollow;

    internal Transform3D RestPalm { get; }
    internal Vector3 GripOffset { get; private set; }

    internal KeeperArmSolver(Skeleton3D rig, KeeperHand side)
    {
        _rig = rig ?? throw new ArgumentNullException(nameof(rig));
        _side = side;
        GripOffset = SocketOffset(side);
        string suffix = side == KeeperHand.Left ? "L" : "R";
        int Joint(string name) => KeeperBody.RequireBone(rig, name + suffix);
        _chest = KeeperBody.RequireBone(rig, "Chest");
        int arm = Joint("Arm"), forearm = Joint("Forearm"), hand = Joint("Hand");
        _arm = new(rig, arm);
        _forearm = new(rig, forearm);
        _twist = new(rig, Joint("ForearmTwist"));
        _hand = new(rig, hand);
        _fingers = new KeeperFingers(rig, side, suffix);
        var toChest = rig.GetBoneGlobalRest(_chest).AffineInverse();
        _shoulder = toChest * rig.GetBoneGlobalRest(arm).Origin;
        var elbow = toChest * rig.GetBoneGlobalRest(forearm).Origin;
        _restWrist = toChest * rig.GetBoneGlobalRest(hand).Origin;
        var upper = elbow - _shoulder;
        var lower = _restWrist - elbow;
        (_upperLength, _lowerLength) = (upper.Length(), lower.Length());
        var plane = upper.Cross(lower).Normalized();
        _forearmAxis = lower.Normalized();
        _benchNeutral = new Quaternion(Vector3.Forward, _forearmAxis);
        _upperRestFrameInverse = SegmentFrame(upper.Normalized(), plane).Transposed();
        _forearmRestFrameInverse = SegmentFrame(_forearmAxis, plane).Transposed();
        _lastAxis = (_restWrist - _shoulder).Normalized();
        _lastPole = _restPole = upper.Slide(_lastAxis).Normalized();
        RestPalm = rig.GetBoneGlobalRest(hand).TranslatedLocal(GripOffset);
    }

    internal static Vector3 PalmFacing(KeeperHand side) => side switch
    {
        KeeperHand.Left => Vector3.Right,
        KeeperHand.Right => Vector3.Down,
        _ => throw new ArgumentOutOfRangeException(nameof(side))
    };

    internal static Vector3 ThumbSide(KeeperHand side) => side switch
    {
        KeeperHand.Left => Vector3.Up,
        KeeperHand.Right => Vector3.Left,
        _ => throw new ArgumentOutOfRangeException(nameof(side))
    };

    internal static Vector3 SocketOffset(KeeperHand side, KeeperGrip grip = KeeperGrip.Relaxed) =>
        grip == KeeperGrip.Pinch
            ? Vector3.Forward * .098f + PalmFacing(side) * .035f + ThumbSide(side) * .032f
            : Vector3.Forward * .087f + PalmFacing(side) * .021f + ThumbSide(side) * .013f;

    internal bool CanReachPalm(Transform3D palm, KeeperGrip grip, float tolerance)
    {
        var target = _rig.GetBoneGlobalPose(_chest).AffineInverse() * palm;
        var wrist = target.Origin - target.Basis.Orthonormalized() * SocketOffset(_side, grip);
        return wrist.DistanceSquaredTo(ConstrainReach(wrist, out _, out _)) <= tolerance * tolerance;
    }

    internal static Basis SurfaceBasis(KeeperHand side, Vector3 normal, Vector3 fingers)
    {
        if (!normal.IsFinite() || normal.LengthSquared() < .000001f || !fingers.IsFinite())
            throw new ArgumentException("A contact must have a surface normal.", nameof(normal));
        var palm = -normal.Normalized();
        var tangent = fingers.Slide(palm);
        if (tangent.LengthSquared() < .000001f)
            tangent = (Mathf.Abs(palm.Y) < .9f ? Vector3.Up : Vector3.Forward).Slide(palm);
        return SegmentFrame(tangent.Normalized(), palm) * SegmentFrame(Vector3.Forward, PalmFacing(side)).Transposed();
    }

    // The target is the socket on the palm. Everything up to the final bone writes is in chest space.
    internal void Solve(Transform3D palm, KeeperGrip grip, float radius, float thumbPress, float blend,
        Vector3? usePad = null, float swimCup = 0, float shapeWeight = 1, bool followForearm = false,
        float wristLimit = Mathf.Pi) =>
        SolveInChest(_rig.GetBoneGlobalPose(_chest).AffineInverse() * palm, grip, radius, thumbPress, blend,
            usePad, swimCup, shapeWeight, followForearm, wristLimit);

    internal void SolveInChest(Transform3D target, KeeperGrip grip, float radius, float thumbPress, float blend,
        Vector3? usePad, float swimCup, float shapeWeight, bool followForearm, float wristLimit)
    {
        var rotation = target.Basis.Orthonormalized();
        var offset = SocketOffset(_side, grip);
        GripOffset = GripOffset.IsEqualApprox(offset) ? offset : GripOffset.Lerp(offset, blend);
        var hand = rotation.GetRotationQuaternion();
        var (elbow, wrist, pole, axis) = PlaceWrist(target.Origin, hand, GripOffset);
        (_lastAxis, _lastPole) = (axis, pole);
        var limited = LimitBend(hand, elbow.DirectionTo(wrist), wristLimit);
        if (limited != hand)
        {
            // Keep the same elbow plane while moving the wrist around the grip.
            (elbow, wrist, _, _) = PlaceWrist(target.Origin, limited, GripOffset, pole);
            hand = LimitBend(limited, elbow.DirectionTo(wrist), wristLimit);
        }
        _forearmFollow = Mathf.Lerp(_forearmFollow, followForearm ? 1 : 0, blend);
        if (_forearmFollow > .0001f)
        {
            var align = new Quaternion(hand * Vector3.Forward, elbow.DirectionTo(wrist));
            hand = Quaternion.Identity.Slerp(align, _forearmFollow) * hand;
        }
        SetArmPose(elbow, wrist, hand);
        _fingers.Pose(grip, radius, thumbPress, blend, usePad, swimCup, shapeWeight);
    }

    private (Vector3 Elbow, Vector3 Wrist, Vector3 Pole, Vector3 Axis) PlaceWrist(
        Vector3 palm, Quaternion hand, Vector3 offset, Vector3? pinnedPole = null)
    {
        var requested = palm - hand * offset;
        var wrist = ConstrainReach(requested, out var axis, out float span);
        float along = (_upperLength * _upperLength - _lowerLength * _lowerLength + span * span) / (2 * span);
        float bend = Mathf.Sqrt(Mathf.Max(0, _upperLength * _upperLength - along * along));
        var pole = pinnedPole?.Slide(axis).Normalized() ?? BendDirection(axis, requested);
        return (_shoulder + axis * along + pole * bend, wrist, pole, axis);
    }

    private static Quaternion LimitBend(Quaternion hand, Vector3 along, float limit)
    {
        if (limit >= Mathf.Pi) return hand;
        var forward = hand * Vector3.Forward;
        float bend = forward.AngleTo(along);
        return bend <= limit ? hand :
            (Quaternion.Identity.Slerp(new Quaternion(forward, along), 1 - limit / bend) * hand).Normalized();
    }

    private Vector3 ConstrainReach(Vector3 wrist, out Vector3 axis, out float span)
    {
        Vector3 delta = wrist - _shoulder;
        float distance = delta.Length();
        axis = distance < .00001f ? _lastAxis : delta / distance;
        float length = _upperLength + _lowerLength;
        float start = length * SoftReachStart;
        span = Mathf.Max(distance, Mathf.Abs(_upperLength - _lowerLength) + ElbowClearance);
        if (distance > start)
        {
            float band = length * (SoftReachLimit - SoftReachStart);
            span = start + band * (1 - Mathf.Exp(-(distance - start) / band));
        }
        return _shoulder + axis * span;
    }

    private Vector3 BendDirection(Vector3 axis, Vector3 wrist)
    {
        float side = _side == KeeperHand.Left ? -1 : 1;
        float crossBody = Mathf.Clamp(side * (_restWrist.X - wrist.X), -.16f, .40f);
        float raised = Mathf.Clamp(wrist.Y - _restWrist.Y, -.30f, .46f);
        var preferred = _restPole + new Vector3(side * (crossBody + raised * .4f), -.40f * crossBody, .22f * raised);
        var projected = preferred.Slide(axis);
        // Near the pole singularity, transport the previous elbow plane with the shoulder-to-wrist ray.
        var previous = (new Quaternion(_lastAxis, axis) * _lastPole).Slide(axis).Normalized();
        float weight = Mathf.SmoothStep(.003f, PoleDeadZone, projected.Length());
        float angle = weight > 0 ? previous.SignedAngleTo(projected.Normalized(), axis) : 0;
        return previous.Rotated(axis, weight * angle);
    }

    private void SetArmPose(Vector3 elbow, Vector3 wrist, Quaternion handRotation)
    {
        var upper = (elbow - _shoulder).Normalized();
        var lower = (wrist - elbow).Normalized();
        var plane = upper.Cross(lower).Normalized();
        var arm = (SegmentFrame(upper, plane) * _upperRestFrameInverse).GetRotationQuaternion();
        var forearm = ForearmRotation(lower, plane);
        var hand = forearm.Inverse() * handRotation;
        var twist = HalfRoll(hand, _forearmAxis);
        _arm.Modify(_rig, arm);
        _forearm.Modify(_rig, arm.Inverse() * forearm);
        _twist.Modify(_rig, twist);
        _hand.Modify(_rig, twist.Inverse() * hand);
    }

    private Quaternion ForearmRotation(Vector3 lower, Vector3 plane) =>
        (SegmentFrame(lower, plane) * _forearmRestFrameInverse).GetRotationQuaternion();

    private static Quaternion HalfRoll(Quaternion rotation, Vector3 axis)
    {
        float roll = new Vector3(rotation.X, rotation.Y, rotation.Z).Dot(axis);
        float angle = Mathf.Wrap(2 * Mathf.Atan2(roll, rotation.W), -Mathf.Pi, Mathf.Pi);
        return new Quaternion(axis, angle * .5f);
    }

    private static Basis SegmentFrame(Vector3 axis, Vector3 normal) => new(axis, normal, axis.Cross(normal));
}
