using Godot;
using System.Linq;

internal readonly record struct KeeperFootPose(Transform3D Sole, float Pitch, float ContactRoll = 1)
{
    internal KeeperFootPose Blend(KeeperFootPose to, float weight) =>
        new(Sole.InterpolateWith(to.Sole, weight), Mathf.LerpAngle(Pitch, to.Pitch, weight),
            Mathf.Lerp(ContactRoll, to.ContactRoll, weight));

    internal KeeperFootPose RelativeTo(Transform3D space) => this with { Sole = space * Sole };
}

internal struct KeeperBoneRotation
{
    private readonly int _bone;
    private readonly Quaternion _basePose;
    private Quaternion _previous;

    internal KeeperBoneRotation(Skeleton3D rig, int bone)
    {
        _bone = bone;
        _previous = _basePose = rig.GetBonePoseRotation(bone);
    }

    internal void Set(Skeleton3D rig, Quaternion pose)
    {
        if (pose == _previous && pose == rig.GetBonePoseRotation(_bone)) return;
        Write(rig, pose);
    }

    internal void Modify(Skeleton3D rig, Quaternion pose)
    {
        // Godot restores the base pose after skinning. A transition back to it must still publish.
        if (pose == _basePose && pose == _previous && pose == rig.GetBonePoseRotation(_bone)) return;
        Write(rig, pose);
    }

    private void Write(Skeleton3D rig, Quaternion pose)
    {
        rig.SetBonePoseRotation(_bone, pose);
        _previous = pose;
    }
}

internal sealed class KeeperMotionRig
{
    private static readonly float HeadPitchDown = Mathf.DegToRad(50f), HeadPitchUp = Mathf.DegToRad(36f);
    private static readonly float HeadYaw = Mathf.DegToRad(55f), HeadRoll = Mathf.DegToRad(16f);
    private readonly Skeleton3D _rig;
    private readonly int _pelvis, _chest;
    private KeeperBoneRotation _hipsRotation, _chestRotation, _headRotation;
    private Vector3 _hipsPosition;
    private readonly Leg _left, _right;
    private readonly Aabb _collarBounds;

    internal KeeperMotionRig(Skeleton3D rig)
    {
        _rig = rig;
        _pelvis = KeeperBody.RequireBone(rig, "Pelvis");
        _chest = KeeperBody.RequireBone(rig, "Chest");
        _hipsRotation = new(rig, _pelvis);
        _chestRotation = new(rig, _chest);
        _headRotation = new(rig, KeeperBody.RequireBone(rig, "Head"));
        _hipsPosition = rig.GetBonePosePosition(_pelvis);
        PelvisRest = rig.GetBoneRest(_pelvis).Origin;
        var uniform = rig.GetNode<MeshInstance3D>("Uniform").Mesh.SurfaceGetArrays(0);
        var vertices = uniform[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        _collarBounds = KeeperCollarBounds.Measure(vertices, rig.GetBoneGlobalRest(_chest).AffineInverse());
        _left = new(rig, KeeperHand.Left, vertices);
        _right = new(rig, KeeperHand.Right, vertices);
    }

    internal Vector3 StandPoint(KeeperHand hand) => (hand == KeeperHand.Left ? _left : _right).StandPoint;
    internal Vector3 PelvisRest { get; }

    internal KeeperFootPose PlaceFoot(KeeperHand hand, KeeperMotionFoot foot) =>
        (hand == KeeperHand.Left ? _left : _right).Authored(foot);

    internal void Apply(KeeperMotionFrame pose) =>
        Apply(pose, _left.Authored(pose.LeftFoot), _right.Authored(pose.RightFoot));

    internal void Apply(KeeperMotionFrame pose, KeeperFootPose plantedLeft, KeeperFootPose plantedRight)
    {
        var hips = new Transform3D(Basis.FromEuler(pose.PelvisAngles),
            PelvisRest + pose.PelvisOffset);
        var left = _left.Target(plantedLeft);
        var right = _right.Target(plantedRight);
        const float MaximumCompensatingDrop = .13f;
        float ceiling = Mathf.Min(_left.HipCeiling(hips, left), _right.HipCeiling(hips, right));
        hips.Origin.Y = Mathf.Clamp(ceiling, hips.Origin.Y - MaximumCompensatingDrop, hips.Origin.Y);
        SetHipsPosition(hips.Origin);
        _hipsRotation.Set(_rig, hips.Basis.GetRotationQuaternion());
        _chestRotation.Set(_rig, Quaternion.FromEuler(pose.ChestAngles).Normalized());
        _headRotation.Set(_rig, HeadRotation(pose.HeadAngles));
        _left.Apply(hips, left);
        _right.Apply(hips, right);
    }

    private void SetHipsPosition(Vector3 position)
    {
        if (position == _hipsPosition && position == _rig.GetBonePosePosition(_pelvis)) return;
        _rig.SetBonePosePosition(_pelvis, position);
        _hipsPosition = position;
    }

    internal void KeepCollarBehindLens(Camera3D lens, Vector3 aim, Transform3D rigToWorld)
    {
        var chest = rigToWorld * _rig.GetBoneGlobalPose(_chest);
        float pitch = KeeperCollarBounds.FitPitch(_collarBounds, chest, lens, aim);
        if (pitch > aim.X) lens.Rotation = new(pitch, aim.Y, aim.Z);
    }

    private static Quaternion HeadRotation(Vector3 angles)
    {
        float pitchLimit = angles.X < 0 ? HeadPitchDown : HeadPitchUp;
        // Turning and nodding share the same neck range after all pose layers have been added.
        var extent = new Vector3(angles.X / pitchLimit, angles.Y / HeadYaw, angles.Z / HeadRoll);
        return Quaternion.FromEuler(angles / Mathf.Max(1, extent.Length())).Normalized();
    }

    private readonly record struct FootTarget(Vector3 Ankle, Basis BootBasis);

    private sealed class Leg
    {
        private const float SoleBand = .060f, ContactBand = .005f, KneeSlack = .0005f;
        private readonly Skeleton3D _rig;
        private KeeperBoneRotation _thigh, _shin, _boot;
        private readonly Vector3 _hip, _ankle, _pole, _heel, _toe;
        private readonly Vector2[] _soleOutline;
        private readonly Vector3 _freeAnkle;
        private readonly float _upperLength, _lowerLength;
        private readonly Basis _upperFrameInverse, _lowerFrameInverse;
        internal Vector3 StandPoint => new(_ankle.X, 0, _ankle.Z);

        internal Leg(Skeleton3D rig, KeeperHand hand, Vector3[] vertices)
        {
            _rig = rig;
            string suffix = hand == KeeperHand.Left ? "L" : "R";
            int thigh = KeeperBody.RequireBone(rig, "Thigh" + suffix);
            int shin = KeeperBody.RequireBone(rig, "Shin" + suffix);
            int boot = KeeperBody.RequireBone(rig, "Boot" + suffix);
            _thigh = new(rig, thigh);
            _shin = new(rig, shin);
            _boot = new(rig, boot);
            _hip = rig.GetBoneRest(thigh).Origin;
            _ankle = rig.GetBoneGlobalRest(boot).Origin;
            var upper = rig.GetBoneRest(shin).Origin;
            var lower = rig.GetBoneRest(boot).Origin;
            (_upperLength, _lowerLength) = (upper.Length(), lower.Length());
            _pole = upper.Slide((upper + lower).Normalized()).Normalized();
            var normal = upper.Cross(lower).Normalized();
            _upperFrameInverse = SegmentBasis(upper, normal).Transposed();
            _lowerFrameInverse = SegmentBasis(lower, normal).Transposed();
            int side = hand == KeeperHand.Left ? -1 : 1;
            var sole = vertices.Where(p => side * p.X > 0 && p.Y < SoleBand).Select(p => p - _ankle).ToArray();
            float bottom = sole.Min(p => p.Y);
            _freeAnkle = Vector3.Down * bottom;
            var contact = sole.Where(p => p.Y <= bottom + ContactBand).ToArray();
            _heel = contact.MaxBy(p => p.Z);
            _toe = contact.MinBy(p => p.Z);
            // Roll about X only needs the extreme points projected into the plane normal to that axis.
            _soleOutline = KeeperSoleOutline.Create(sole);
        }

        internal KeeperFootPose Authored(KeeperMotionFoot foot) =>
            new(new(Basis.Identity, StandPoint + foot.Offset), foot.Pitch);

        internal FootTarget Target(KeeperFootPose foot)
        {
            if (foot.Pitch == 0f) return new(foot.Sole * _freeAnkle, foot.Sole.Basis);
            var basis = new Basis(Vector3.Right, foot.Pitch);
            var rotation = foot.Sole.Basis * basis;
            if (foot.ContactRoll <= 0) return new(foot.Sole * _freeAnkle, rotation);
            var pivot = foot.Pitch >= 0 ? _heel : _toe;
            var offset = pivot - basis * pivot;
            offset.Y = -KeeperSoleOutline.MinimumY(_soleOutline, basis);
            return new(foot.Sole * _freeAnkle.Lerp(offset, foot.ContactRoll), rotation);
        }

        internal float HipCeiling(Transform3D hips, FootTarget foot)
        {
            float reach = _upperLength + _lowerLength - KneeSlack;
            var hipOffset = hips.Basis * _hip;
            var separation = hips.Origin + hipOffset - foot.Ankle;
            float heightSquared = reach * reach - separation.X * separation.X - separation.Z * separation.Z;
            return foot.Ankle.Y + Mathf.Sqrt(Mathf.Max(0, heightSquared)) - hipOffset.Y;
        }

        internal void Apply(Transform3D hips, FootTarget foot)
        {
            var span = foot.Ankle - hips * _hip;
            var axis = span.IsZeroApprox() ? Vector3.Down : span.Normalized();
            float distance = Mathf.Clamp(span.Length(), Mathf.Abs(_upperLength - _lowerLength) + KneeSlack,
                _upperLength + _lowerLength - KneeSlack);
            span = axis * distance;
            float projection = (_upperLength * _upperLength - _lowerLength * _lowerLength + distance * distance) / (2 * distance);
            float flex = Mathf.Sqrt(Mathf.Max(0, _upperLength * _upperLength - projection * projection));
            var bend = (hips.Basis * _pole).Slide(axis);
            if (bend.LengthSquared() < .000001f)
                bend = (hips.Basis * Vector3.Right).Slide(axis);
            var upper = axis * projection + bend.Normalized() * flex;
            var lower = span - upper;
            var normal = upper.Cross(lower).Normalized();
            var thigh = SegmentBasis(upper, normal) * _upperFrameInverse;
            var shin = SegmentBasis(lower, normal) * _lowerFrameInverse;
            _thigh.Set(_rig, LocalRotation(hips.Basis, thigh));
            _shin.Set(_rig, LocalRotation(thigh, shin));
            _boot.Set(_rig, LocalRotation(shin, foot.BootBasis));
        }

        private static Quaternion LocalRotation(Basis parent, Basis basis) =>
            (parent.Transposed() * basis).GetRotationQuaternion();

        private static Basis SegmentBasis(Vector3 segment, Vector3 normal)
        {
            var axis = segment.Normalized();
            return new(axis, normal, axis.Cross(normal));
        }
    }
}

internal static class KeeperSoleOutline
{
    internal static Vector2[] Create(Vector3[] sole)
    {
        var sorted = sole.Select(p => new Vector2(p.Y, p.Z)).Distinct()
            .OrderBy(p => p.X).ThenBy(p => p.Y).ToArray();
        if (sorted.Length <= 2) return sorted;
        var hull = new Vector2[sorted.Length * 2];
        int count = 0;
        foreach (var point in sorted) Append(hull, ref count, 0, point);
        int lowerEnd = count - 1;
        for (int i = sorted.Length - 2; i >= 0; i--) Append(hull, ref count, lowerEnd, sorted[i]);
        return hull[..(count - 1)];
    }

    internal static float MinimumY(Vector2[] outline, Basis pitch)
    {
        float bottom = float.PositiveInfinity;
        var vertical = new Vector2(pitch.Y.Y, pitch.Z.Y);
        foreach (var point in outline) bottom = Mathf.Min(bottom, vertical.Dot(point));
        return bottom;
    }

    private static void Append(Vector2[] hull, ref int count, int start, Vector2 point)
    {
        while (count >= start + 2 && (hull[count - 1] - hull[count - 2]).Cross(point - hull[count - 1]) <= 0f)
            count--;
        hull[count++] = point;
    }
}
