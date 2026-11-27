using Godot;
using System;

internal sealed class KeeperFingers
{
    private const float RadioRadius = .032f, BailRadius = .0046f;
    private readonly Digit[] _digits = new Digit[5];
    private readonly KeeperHand _hand;
    private KeeperGrip _grip;
    private float _radius = -1, _press, _swimCup;
    private Vector3? _usePad;

    internal KeeperFingers(Skeleton3D rig, KeeperHand hand, string suffix)
    {
        _hand = hand;
        int wrist = KeeperBody.RequireBone(rig, "Hand" + suffix);
        var toHand = rig.GetBoneGlobalRest(wrist).AffineInverse();
        for (int i = 0; i < _digits.Length; i++)
            _digits[i] = new Digit(rig, hand, suffix, i, toHand);
    }

    internal void Pose(KeeperGrip grip, float radius, float press, float blend, Vector3? usePad, float swimCup)
    {
        if (!float.IsFinite(radius) || radius < 0) throw new ArgumentOutOfRangeException(nameof(radius));
        if (_grip != grip || _radius != radius || _press != press || _usePad != usePad || _swimCup != swimCup)
        {
            _grip = grip;
            _radius = radius;
            _press = press;
            _usePad = usePad;
            _swimCup = swimCup;
            if (grip == KeeperGrip.Swim)
                foreach (var digit in _digits) digit.Swim(swimCup);
            else
            {
                float restRadius = _hand == KeeperHand.Left ? RadioRadius : BailRadius;
                // Relative change of circumference makes opening for a fat grip progressively less sensitive.
                float wrap = Mathf.Clamp(.40f * Mathf.Log((radius + .014f) / (restRadius + .014f)), -.29f, .65f);
                foreach (var digit in _digits) digit.Target(grip, radius, wrap, Mathf.Clamp(press, 0, 1), usePad);
            }
        }
        foreach (var digit in _digits) digit.Blend(blend);
    }

    private sealed class Digit
    {
        private const float PadThickness = .004f, KnuckleThickness = .009f;
        private static readonly float DistalBearing = Mathf.DegToRad(52);
        private static readonly float MinJointDot = Mathf.Cos(Mathf.DegToRad(142));
        private readonly Skeleton3D _rig;
        private readonly bool _left;
        private readonly int _index, _base, _middle, _tip;
        private readonly Vector3 _basePosition, _proximal, _intermediate, _distal, _axis, _fanAxis, _socket, _opposition;
        private readonly Vector3 _openAngles;
        private readonly float _thumbToIndex;
        private readonly record struct Joints(Quaternion Base, Quaternion Middle, Quaternion Tip);
        private readonly Joints _glide, _catch;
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
            _left = hand == KeeperHand.Left;
            _opposition = (_left ? new Vector3(.16f,.26f,-.95f) : new Vector3(.1f,.91f,-.34f)).Normalized();
            _axis = index == 4 ? (_left ? Vector3.Back : Vector3.Up) : (_left ? Vector3.Up : Vector3.Right);
            Vector3 straight = index == 4 ? (_left ? new(-.40f,.80f,-.32f) : new(-.75f,-.31f,-.55f)) : Vector3.Forward;
            _fanAxis = _axis.Cross(straight).Normalized();
            _openAngles = OpeningAngles(straight);
            if (index == 4)
            {
                var indexBase = toHand * rig.GetBoneGlobalRest(KeeperBody.RequireBone(rig, "Digit0" + suffix)).Origin;
                _thumbToIndex = (indexBase - _basePosition).Dot(_left ? Vector3.Up : Vector3.Left);
            }
            _glide = SwimShape(false);
            _catch = SwimShape(true);
        }

        private Joints SwimShape(bool catching)
        {
            var palm = _left ? Vector3.Right : Vector3.Down;
            var thumbSide = _left ? Vector3.Up : Vector3.Left;
            bool thumb = _index == 4;
            float baseFlex = (catching ? 13 : 3) + (thumb ? 2 : _index * 1.5f);
            float middleFlex = baseFlex + (catching ? 14 : 5) + (thumb ? 0 : _index);
            float tipFlex = middleFlex + (catching ? 9 : 4);
            float spread = thumb ? ThumbSpread(catching, baseFlex, middleFlex, tipFlex)
                : Mathf.DegToRad((1.5f - _index) * (catching ? 2.3f : 1.4f));
            var straight = Vector3.Forward * Mathf.Cos(spread) + thumbSide * Mathf.Sin(spread);
            var hinge = straight.Cross(palm).Normalized();
            Quaternion Align(Vector3 link, float degrees)
            {
                var direction = straight.Rotated(hinge, Mathf.DegToRad(degrees));
                // Keep the stitched sides facing across the digit even when the curled bind tip points backward.
                var basis = Basis.LookingAt(direction, hinge) * Basis.LookingAt(link.Normalized(), -_axis).Transposed();
                return basis.GetRotationQuaternion();
            }
            var root = Align(_proximal, baseFlex);
            var middle = Align(_intermediate, middleFlex);
            var tip = Align(_distal, tipFlex);
            return new(root, root.Inverse() * middle, middle.Inverse() * tip);
        }

        private float ThumbSpread(bool catching, float baseFlex, float middleFlex, float tipFlex)
        {
            // The two tool grips place the thumb roots at different distances from the index knuckle.
            float span = _proximal.Length() * Mathf.Cos(Mathf.DegToRad(baseFlex))
                + _intermediate.Length() * Mathf.Cos(Mathf.DegToRad(middleFlex))
                + _distal.Length() * Mathf.Cos(Mathf.DegToRad(tipFlex));
            return Mathf.Asin(Mathf.Clamp((_thumbToIndex + (catching ? .011f : .020f)) / span, -1, 1));
        }

        internal void Swim(float cup)
        {
            _rootTarget = _glide.Base.Slerp(_catch.Base, cup);
            _middleTarget = _glide.Middle.Slerp(_catch.Middle, cup);
            _tipTarget = _glide.Tip.Slerp(_catch.Tip, cup);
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

        internal void Target(KeeperGrip grip, float radius, float wrap, float press, Vector3? usePad)
        {
            bool thumb = _index == 4;
            bool leftBail = grip == KeeperGrip.Handle && _left;
            if (!thumb && (grip == KeeperGrip.Cylinder || leftBail) && WrapCylinder(radius)) return;
            if (grip == KeeperGrip.Pinch && (thumb || _index == 0))
            {
                Pinch(_opposition * (thumb ? -1 : 1), radius);
                return;
            }
            if (grip == KeeperGrip.Point && _index == 0)
            {
                Touch(_socket + KeeperArmSolver.ButtonPadOffset, Vector3.Forward, 1);
                return;
            }
            SetExtension(grip, wrap);
            if (!thumb || press <= 0) return;
            if (usePad is { } contact)
            {
                Touch(_socket + contact, _distal.Normalized(), press);
                return;
            }
            _rootTarget = new Quaternion(Vector3.Right, -.31f * press) * _rootTarget;
            _middleTarget *= new Quaternion(_axis, -.16f * press);
        }

        private void SetExtension(KeeperGrip grip, float wrap)
        {
            bool thumb = _index == 4;
            float extension = grip switch
            {
                KeeperGrip.Relaxed => thumb ? .48f : .74f - .065f * _index,
                KeeperGrip.Palm => 1,
                KeeperGrip.Point => thumb ? .54f : .27f,
                KeeperGrip.Pinch => .67f - .11f * _index,
                KeeperGrip.Cylinder => wrap + .06f - .022f * _index,
                KeeperGrip.SideGrip or KeeperGrip.Handle => wrap,
                _ => throw new ArgumentOutOfRangeException(nameof(grip))
            };
            float fan = thumb ? .12f : (_index - 1.5f) * .045f;
            _rootTarget = new Quaternion(_fanAxis, fan * extension) * new Quaternion(_axis, _openAngles.X * extension);
            _middleTarget = new Quaternion(_axis, _openAngles.Y * extension);
            _tipTarget = new Quaternion(_axis, _openAngles.Z * extension);
        }

        private bool WrapCylinder(float radius)
        {
            // View the handle end-on. Each finger wraps in its own plane along the handle axis.
            Vector3 inward = _left ? Vector3.Right : Vector3.Down;
            Vector3 offset = _basePosition - _socket;
            var root = new Vector2(offset.Dot(inward), offset.Dot(Vector3.Forward));
            float heading = root.Angle() + Mathf.Pi + Mathf.Asin(Mathf.Min(1, (radius + KnuckleThickness) / root.Length()));
            var proximal = Vector2.FromAngle(heading) * _proximal.Length();
            var knuckle = root + proximal;
            var pad = new Vector2(radius + PadThickness, 0);
            var endJoint = pad + Vector2.FromAngle(DistalBearing) * _distal.Length();
            float a = knuckle.Length(), b = endJoint.Length(), c = _intermediate.Length();
            float cosine = (a*a + b*b - c*c) / (2 * a * b);
            if (Mathf.Abs(cosine) > 1) return false;
            // Intersect the middle phalanx's reach circle with the concentric distal-joint circle.
            float angle = knuckle.Angle() - Mathf.Acos(cosine) - endJoint.Angle();
            var middle = endJoint.Rotated(angle) - knuckle;
            var distal = (pad - endJoint).Rotated(angle);
            var middleDir = middle.Normalized();
            if (proximal.Normalized().Dot(middleDir) < MinJointDot || distal.Normalized().Dot(middleDir) < MinJointDot)
                return false;
            Vector3 InPalm(Vector2 v) => inward * v.X + Vector3.Forward * v.Y;
            SetLinks(InPalm(proximal), InPalm(middle), InPalm(distal), 1);
            return true;
        }

        private void Pinch(Vector3 outward, float radius) =>
            Touch(_socket + outward * (radius + PadThickness), -outward, 1);

        private void Touch(Vector3 pad, Vector3 direction, float pressure)
        {
            float first = _proximal.Length(), second = _intermediate.Length();
            float last = _distal.Length();
            Vector3 reach = pad - _basePosition;
            float distance = Mathf.Clamp(reach.Length(), .001f, first + second + last - .001f);
            Vector3 ray = reach.LengthSquared() > .000001f ? reach.Normalized() : _proximal.Normalized();
            float span = Mathf.Clamp((ray * distance - direction * last).Length(),
                Mathf.Abs(first - second) + .0005f, first + second - .0005f);
            float cosine = Mathf.Clamp((distance*distance + last*last - span*span) / (2*distance*last), -1, 1);
            var normal = direction.Slide(ray);
            if (normal.LengthSquared() < .000001f) normal = _fanAxis.Slide(ray);
            var distal = last * (ray * cosine + normal.Normalized() * Mathf.Sqrt(1 - cosine*cosine));
            Vector3 delta = ray * distance - distal;
            span = delta.Length();
            var axis = delta.Normalized();
            var bend = _proximal.Slide(axis);
            if (bend.LengthSquared() < .000001f) bend = _fanAxis.Slide(axis);
            float along = (first*first - second*second + span*span) / (2 * span);
            var proximal = along * axis + bend.Normalized() * Mathf.Sqrt(Mathf.Max(0, first*first - along*along));
            SetLinks(proximal, delta - proximal, distal, pressure);
        }

        private void SetLinks(Vector3 proximal, Vector3 intermediate, Vector3 distal, float weight)
        {
            var root = new Quaternion(_proximal.Normalized(), proximal.Normalized());
            var middle = new Quaternion(_intermediate.Normalized(), intermediate.Normalized());
            var end = new Quaternion(_distal.Normalized(), distal.Normalized());
            _rootTarget = weight == 1 ? root : _rootTarget.Slerp(root, weight);
            _middleTarget = weight == 1 ? root.Inverse() * middle : _middleTarget.Slerp(root.Inverse() * middle, weight);
            _tipTarget = weight == 1 ? middle.Inverse() * end : _tipTarget.Slerp(middle.Inverse() * end, weight);
        }

        internal void Blend(float weight)
        {
            // SkeletonModifier3D restores the base pose after skinning. Keep the interpolation history here.
            _rig.SetBonePoseRotation(_base, _rootPose = Approach(_rootPose, _rootTarget, weight));
            _rig.SetBonePoseRotation(_middle, _middlePose = Approach(_middlePose, _middleTarget, weight));
            _rig.SetBonePoseRotation(_tip, _tipPose = Approach(_tipPose, _tipTarget, weight));
        }

        private static Quaternion Approach(Quaternion current, Quaternion target, float weight) =>
            (weight >= 1 || Mathf.Abs(current.Dot(target)) > .9999995f ? target : current.Slerp(target, weight)).Normalized();
    }
}
