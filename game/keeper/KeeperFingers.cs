using Godot;
using System;

internal sealed class KeeperFingers
{
    private const float RadioRadius = .032f, BailRadius = .0046f;
    private readonly Digit[] _digits = new Digit[5];
    private readonly KeeperHand _hand;
    private KeeperGrip _grip;
    private float _radius = -1, _press;

    internal KeeperFingers(Skeleton3D rig, KeeperHand hand, string suffix)
    {
        _hand = hand;
        int wrist = KeeperBody.RequireBone(rig, "Hand" + suffix);
        var toHand = rig.GetBoneGlobalRest(wrist).AffineInverse();
        for (int i = 0; i < _digits.Length; i++)
            _digits[i] = new Digit(rig, hand, suffix, i, toHand);
    }

    internal void Pose(KeeperGrip grip, float radius, float press, float blend)
    {
        if (!float.IsFinite(radius) || radius < 0) throw new ArgumentOutOfRangeException(nameof(radius));
        if (_grip != grip || _radius != radius || _press != press)
        {
            _grip = grip;
            _radius = radius;
            _press = press;
            float restRadius = _hand == KeeperHand.Left ? RadioRadius : BailRadius;
            // Relative change of circumference makes opening for a fat grip progressively less sensitive.
            float wrap = Mathf.Clamp(.40f * Mathf.Log((radius + .014f) / (restRadius + .014f)), -.29f, .65f);
            foreach (var digit in _digits) digit.Target(grip, radius, wrap, Mathf.Clamp(press, 0, 1));
        }
        foreach (var digit in _digits) digit.Blend(blend);
    }

    private sealed class Digit
    {
        private readonly Skeleton3D _rig;
        private readonly int _index, _base, _middle, _tip;
        private readonly Vector3 _basePosition, _proximal, _intermediate, _distal, _axis, _fanAxis, _socket, _opposition;
        private readonly Vector3 _openAngles;
        private Quaternion _rootTarget, _middleTarget, _tipTarget;
        private Quaternion _rootPose = Quaternion.Identity, _middlePose = Quaternion.Identity, _tipPose = Quaternion.Identity;

        internal Digit(Skeleton3D rig, KeeperHand hand, string suffix, int index, Transform3D toHand)
        {
            _rig = rig;
            _index = index;
            int Joint(string prefix) => KeeperBody.RequireBone(rig, $"{prefix}{index}{suffix}");
            (_base, _middle, _tip) = (Joint("Digit"), Joint("Middle"), Joint("Tip"));
            _basePosition = toHand * rig.GetBoneGlobalRest(_base).Origin;
            _proximal = rig.GetBoneRest(_middle).Origin;
            _intermediate = rig.GetBoneRest(_tip).Origin;
            _distal = rig.GetBoneRest(Joint("Pad")).Origin;
            _socket = KeeperArmSolver.SocketOffset(hand);
            bool left = hand == KeeperHand.Left;
            _opposition = (left ? new Vector3(.16f,.26f,-.95f) : new Vector3(.1f,.91f,-.34f)).Normalized();
            _axis = index == 4 ? (left ? Vector3.Back : Vector3.Up) : (left ? Vector3.Up : Vector3.Right);
            Vector3 straight = index == 4 ? (left ? new(-.40f,.80f,-.32f) : new(-.75f,-.31f,-.55f)) : Vector3.Forward;
            _fanAxis = _axis.Cross(straight).Normalized();
            _openAngles = OpeningAngles(straight);
        }

        private Vector3 OpeningAngles(Vector3 straight)
        {
            Vector3 direction = straight.Slide(_axis).Normalized();
            float Open(Vector3 bone) => bone.Slide(_axis).Normalized().SignedAngleTo(direction, _axis);
            float proximal = Open(_proximal);
            float middle = Open(_intermediate);
            float distal = Open(_distal);
            return new(proximal, Mathf.AngleDifference(proximal, middle), Mathf.AngleDifference(middle, distal));
        }

        internal void Target(KeeperGrip grip, float radius, float wrap, float press)
        {
            bool thumb = _index == 4;
            if (grip == KeeperGrip.Pinch && (thumb || _index == 0))
            {
                Pinch(_opposition * (thumb ? -1 : 1), radius);
                return;
            }
            float extension = grip switch
            {
                KeeperGrip.Relaxed => thumb ? .48f : .74f - .065f * _index,
                KeeperGrip.Palm => 1,
                KeeperGrip.Pinch => .67f - .11f * _index,
                KeeperGrip.Cylinder => wrap + .06f - .022f * _index,
                KeeperGrip.SideGrip or KeeperGrip.Handle => wrap,
                _ => throw new ArgumentOutOfRangeException(nameof(grip))
            };
            float fan = thumb ? .12f : (_index - 1.5f) * .045f;
            _rootTarget = new Quaternion(_fanAxis, fan * extension) * new Quaternion(_axis, _openAngles.X * extension);
            _middleTarget = new Quaternion(_axis, _openAngles.Y * extension);
            _tipTarget = new Quaternion(_axis, _openAngles.Z * extension);
            if (!thumb || press <= 0) return;
            _rootTarget = new Quaternion(Vector3.Right, -.31f * press) * _rootTarget;
            _middleTarget *= new Quaternion(_axis, -.16f * press);
        }

        private void Pinch(Vector3 outward, float radius)
        {
            // The two pad bones press opposite faces of the dial. The distal phalanx follows the contact normal.
            Vector3 pad = _socket + outward * (radius + .004f);
            Vector3 distal = -outward * _distal.Length();
            Vector3 delta = pad - distal - _basePosition;
            float first = _proximal.Length(), second = _intermediate.Length();
            float span = Mathf.Clamp(delta.Length(), Mathf.Abs(first - second) + .0005f, first + second - .0005f);
            var axis = delta.Normalized();
            var bend = _proximal.Slide(axis);
            if (bend.LengthSquared() < .000001f) bend = _fanAxis.Slide(axis);
            float along = (first*first - second*second + span*span) / (2 * span);
            var proximal = along * axis + bend.Normalized() * Mathf.Sqrt(Mathf.Max(0, first*first - along*along));
            var middle = new Quaternion(_intermediate.Normalized(), (axis * span - proximal).Normalized());
            _rootTarget = new Quaternion(_proximal.Normalized(), proximal.Normalized());
            _middleTarget = _rootTarget.Inverse() * middle;
            _tipTarget = middle.Inverse() * new Quaternion(_distal.Normalized(), -outward);
        }

        internal void Blend(float weight)
        {
            // SkeletonModifier3D restores the base pose after skinning. Keep the interpolation history here.
            _rig.SetBonePoseRotation(_base, _rootPose = Approach(_rootPose, _rootTarget, weight));
            _rig.SetBonePoseRotation(_middle, _middlePose = Approach(_middlePose, _middleTarget, weight));
            _rig.SetBonePoseRotation(_tip, _tipPose = Approach(_tipPose, _tipTarget, weight));
        }

        private static Quaternion Approach(Quaternion current, Quaternion target, float weight) =>
            weight >= 1 || Mathf.Abs(current.Dot(target)) > .9999995f ? target : current.Slerp(target, weight);
    }
}
