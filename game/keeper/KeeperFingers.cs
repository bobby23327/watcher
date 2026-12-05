using Godot;
using System;

internal sealed class KeeperFingers
{
    private readonly Digit[] _digits = new Digit[5];
    private KeeperGrip _grip;
    private float _radius = -1, _press, _swimCup;
    private Vector3? _usePad;

    internal KeeperFingers(Skeleton3D rig, KeeperHand hand, string suffix)
    {
        int wrist = KeeperBody.RequireBone(rig, "Hand" + suffix);
        var toHand = rig.GetBoneGlobalRest(wrist).AffineInverse();
        for (int i = 0; i < _digits.Length; i++)
            _digits[i] = new Digit(rig, hand, suffix, i, toHand);
    }

    internal void Pose(KeeperGrip grip, float radius, float press, float blend, Vector3? usePad, float swimCup, float shapeWeight)
    {
        if (!float.IsFinite(radius) || radius < 0) throw new ArgumentOutOfRangeException(nameof(radius));
        if (_grip != grip || _radius != radius || _press != press || _usePad != usePad || _swimCup != swimCup)
        {
            _grip = grip;
            _radius = radius;
            _press = press;
            _usePad = usePad;
            _swimCup = swimCup;
            foreach (var digit in _digits)
                if (grip == KeeperGrip.Swim) digit.Swim(swimCup);
                else digit.Target(grip, radius, Mathf.Clamp(press, 0, 1), usePad);
        }
        // Distal joints follow the knuckles as the glove opens or wraps around a grip.
        var response = new Vector3(blend, 1 - Mathf.Pow(1 - blend, .80f), 1 - Mathf.Pow(1 - blend, .66f));
        // The panel motion already animates the index from its rest shape to the moving cap.
        for (int i = 0; i < _digits.Length; i++)
            _digits[i].Blend(grip == KeeperGrip.Point && i == 0 ? Vector3.One : response, shapeWeight);
    }

    private sealed class Digit
    {
        private const float PadThickness = .004f, KnuckleThickness = .009f;
        private static readonly float HandlePadAngle = Mathf.DegToRad(66), SidePadAngle = Mathf.DegToRad(96);
        private static readonly float ThinHandleClearance = Mathf.DegToRad(23);
        private static readonly float MinJointDot = Mathf.Cos(Mathf.DegToRad(142));
        private readonly Skeleton3D _rig;
        private readonly int _index;
        private KeeperBoneRotation _base, _middle, _tip;
        private readonly Vector3 _basePosition, _proximal, _intermediate, _distal, _palm, _thumbSide, _socket, _pinch;
        private readonly float _thumbToIndex;
        private readonly record struct Joints(Quaternion Base, Quaternion Middle, Quaternion Tip);
        private readonly Joints _glide, _catch;
        private Quaternion _rootTarget, _middleTarget, _tipTarget;
        private Quaternion _rootPose = Quaternion.Identity, _middlePose = Quaternion.Identity, _tipPose = Quaternion.Identity;
        private bool Thumb => _index == 4;

        internal Digit(Skeleton3D rig, KeeperHand hand, string suffix, int index, Transform3D toHand)
        {
            _rig = rig;
            _index = index;
            int Joint(string prefix) => KeeperBody.RequireBone(rig, $"{prefix}{index}{suffix}");
            int root = Joint("Digit"), middle = Joint("Middle"), tip = Joint("Tip");
            _base = new(rig, root);
            _middle = new(rig, middle);
            _tip = new(rig, tip);
            _basePosition = toHand * rig.GetBoneGlobalRest(root).Origin;
            _proximal = rig.GetBoneRest(middle).Origin;
            _intermediate = rig.GetBoneRest(tip).Origin;
            _distal = rig.GetBoneRest(Joint("Pad")).Origin;
            _socket = KeeperArmSolver.SocketOffset(hand);
            _pinch = KeeperArmSolver.SocketOffset(hand, KeeperGrip.Pinch);
            _palm = KeeperArmSolver.PalmFacing(hand);
            _thumbSide = KeeperArmSolver.ThumbSide(hand);
            if (Thumb)
            {
                var indexBase = toHand * rig.GetBoneGlobalRest(KeeperBody.RequireBone(rig, "Digit0" + suffix)).Origin;
                _thumbToIndex = (indexBase - _basePosition).Dot(_thumbSide);
            }
            _glide = SwimShape(false);
            _catch = SwimShape(true);
        }

        private Joints SwimShape(bool catching)
        {
            float baseFlex = (catching ? 13 : 3) + (Thumb ? 2 : _index * 1.5f);
            float middleFlex = baseFlex + (catching ? 14 : 5) + (Thumb ? 0 : _index);
            float tipFlex = middleFlex + (catching ? 9 : 4);
            float spread = Thumb ? ThumbSpread(catching, baseFlex, middleFlex, tipFlex)
                : (1.5f - _index) * (catching ? 2.3f : 1.4f);
            return Flex(spread, baseFlex, middleFlex, tipFlex);
        }

        private float ThumbSpread(bool catching, float baseFlex, float middleFlex, float tipFlex)
        {
            float span = _proximal.Length() * Mathf.Cos(Mathf.DegToRad(baseFlex))
                + _intermediate.Length() * Mathf.Cos(Mathf.DegToRad(middleFlex))
                + _distal.Length() * Mathf.Cos(Mathf.DegToRad(tipFlex));
            return Mathf.RadToDeg(Mathf.Asin(Mathf.Clamp((_thumbToIndex + (catching ? .011f : .026f)) / span, -1, 1)));
        }

        internal void Swim(float cup)
        {
            _rootTarget = _glide.Base.Slerp(_catch.Base, cup);
            _middleTarget = _glide.Middle.Slerp(_catch.Middle, cup);
            _tipTarget = _glide.Tip.Slerp(_catch.Tip, cup);
        }

        private Joints Flex(float spread, float first, float second, float last)
        {
            float fan = Mathf.DegToRad(spread);
            var straight = Vector3.Forward * Mathf.Cos(fan) + _thumbSide * Mathf.Sin(fan);
            var hinge = straight.Cross(_palm);
            Vector3 Direction(float angle) => straight.Rotated(hinge, Mathf.DegToRad(angle));
            return AimLinks(Direction(first), Direction(second), Direction(last));
        }

        internal void Target(KeeperGrip grip, float radius, float press, Vector3? usePad)
        {
            if (grip is KeeperGrip.Handle or KeeperGrip.Cylinder or KeeperGrip.SideGrip)
            {
                Grasp(radius, grip == KeeperGrip.SideGrip ? radius : 0, press, usePad);
                return;
            }
            if (grip == KeeperGrip.Pinch && (Thumb || _index == 0))
            {
                Pinch(radius);
                return;
            }
            if (grip == KeeperGrip.Point)
            {
                Point(press);
                return;
            }
            (_rootTarget, _middleTarget, _tipTarget) = grip switch
            {
                KeeperGrip.Relaxed => new Joints(Quaternion.Identity, Quaternion.Identity, Quaternion.Identity),
                KeeperGrip.Palm => Flex(Thumb ? 41 : (1.5f - _index) * 3.5f, 3, 6, 10),
                KeeperGrip.Pinch => Thumb ? Flex(30, 16, 29, 44)
                    : Flex(1.5f - _index, 52 + 4 * _index, 106 + 5 * _index, 140 + 5 * _index),
                _ => throw new ArgumentOutOfRangeException(nameof(grip))
            };
        }

        private void Point(float shape)
        {
            if (Thumb)
            {
                var tuck = Flex(23, 10, 27, 46);
                float weight = Mathf.SmoothStep(0, .66f, shape);
                (_rootTarget, _middleTarget, _tipTarget) = (Quaternion.Identity.Slerp(tuck.Base, weight),
                    Quaternion.Identity.Slerp(tuck.Middle, weight), Quaternion.Identity.Slerp(tuck.Tip, weight));
                return;
            }
            var (first, second, last) = KeeperPanelMotion.PointingLinks(_index, _palm, _thumbSide,
                shape, (_proximal, _intermediate, _distal));
            (_rootTarget, _middleTarget, _tipTarget) = AimLinks(first, second, last);
        }

        private void Pinch(float radius)
        {
            // The pads face each other across the contact. Their distal bones approach it tangentially.
            var axis = (Vector3.Forward + .28f * _thumbSide - .45f * _palm).Normalized();
            var outward = Thumb ? -axis : axis;
            var tangent = Thumb ? .68f * Vector3.Forward - .7f * _thumbSide - .22f * _palm
                : .64f * Vector3.Back + .48f * _palm - _thumbSide;
            var pole = Thumb ? _thumbSide + 1.05f * _palm : Vector3.Forward + _thumbSide - .2f * _palm;
            Touch(_pinch + outward * (radius + PadThickness), tangent.Normalized(), pole);
        }

        private void Grasp(float radius, float centerDepth, float press, Vector3? usePad)
        {
            if (Thumb)
            {
                var outward = (_palm - .42f * Vector3.Forward).Normalized();
                var contact = usePad is { } pad ? pad - _palm * (.005f * (1 - press))
                    : _thumbSide * .031f + _palm * centerDepth + outward * (radius + PadThickness - .003f * press);
                Touch(_socket + contact, (Vector3.Forward - .45f * _thumbSide + .4f * _palm).Normalized(),
                    _thumbSide + .65f * _palm);
                return;
            }
            if (WrapCylinder(radius, centerDepth)) return;
            // A handle beyond the pad's reach still opens the fingers toward its surface.
            float opening = Mathf.SmoothStep(.004f, .050f, radius);
            (_rootTarget, _middleTarget, _tipTarget) = Flex(0, Mathf.Lerp(45, 12, opening),
                Mathf.Lerp(105, 42, opening), Mathf.Lerp(150, 75, opening));
        }

        private bool WrapCylinder(float radius, float centerDepth)
        {
            // View the handle end-on. Each finger wraps in its own plane along the handle axis.
            Vector3 offset = _basePosition - _socket;
            var root = new Vector2(offset.Dot(_palm) - centerDepth, offset.Dot(Vector3.Forward));
            float heading = root.Angle() + Mathf.Pi + Mathf.Asin(Mathf.Min(1, (radius + KnuckleThickness) / root.Length()));
            // A narrow bail rests on the pads while the proximal knuckles clear the wire.
            heading += ThinHandleClearance * (1 - Mathf.SmoothStep(.004f, .018f, radius));
            var proximal = Vector2.FromAngle(heading) * _proximal.Length();
            var knuckle = root + proximal;
            var pad = new Vector2(radius + PadThickness, 0);
            var endJoint = pad + Vector2.FromAngle(centerDepth > 0 ? SidePadAngle : HandlePadAngle) * _distal.Length();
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
            Vector3 InPalm(Vector2 v) => _palm * v.X + Vector3.Forward * v.Y;
            (_rootTarget, _middleTarget, _tipTarget) = AimLinks(InPalm(proximal), InPalm(middle), InPalm(distal));
            return true;
        }

        private void Touch(Vector3 pad, Vector3 direction, Vector3 pole)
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
            if (normal.LengthSquared() < .000001f) normal = _palm.Slide(ray);
            var distal = last * (ray * cosine + normal.Normalized() * Mathf.Sqrt(1 - cosine*cosine));
            Vector3 delta = ray * distance - distal;
            span = delta.Length();
            var axis = delta.Normalized();
            var bend = pole.Slide(axis);
            if (bend.LengthSquared() < .000001f) bend = _thumbSide.Slide(axis);
            float along = (first*first - second*second + span*span) / (2 * span);
            var proximal = along * axis + bend.Normalized() * Mathf.Sqrt(Mathf.Max(0, first*first - along*along));
            (_rootTarget, _middleTarget, _tipTarget) = AimLinks(proximal, delta - proximal, distal);
        }

        private Joints AimLinks(Vector3 proximal, Vector3 intermediate, Vector3 distal)
        {
            // Transport the parent's roll before aiming the next hinge, including when a fingertip curls past 180°.
            var root = new Quaternion(_proximal.Normalized(), proximal.Normalized());
            var middle = new Quaternion(_intermediate.Normalized(), root.Inverse() * intermediate.Normalized());
            var tip = new Quaternion(_distal.Normalized(), (root * middle).Inverse() * distal.Normalized());
            return new(root, middle, tip);
        }

        internal void Blend(Vector3 response, float shapeWeight)
        {
            // SkeletonModifier3D restores the base pose after skinning. Keep the interpolation history here.
            Quaternion FromRest(Quaternion target) => shapeWeight == 1 ? target : Quaternion.Identity.Slerp(target, shapeWeight);
            _base.Modify(_rig, _rootPose = Approach(_rootPose, FromRest(_rootTarget), response.X));
            _middle.Modify(_rig, _middlePose = Approach(_middlePose, FromRest(_middleTarget), response.Y));
            _tip.Modify(_rig, _tipPose = Approach(_tipPose, FromRest(_tipTarget), response.Z));
        }

        private static Quaternion Approach(Quaternion current, Quaternion target, float weight) =>
            (weight >= 1 || Mathf.Abs(current.Dot(target)) > .9999995f ? target : current.Slerp(target, weight)).Normalized();
    }
}
