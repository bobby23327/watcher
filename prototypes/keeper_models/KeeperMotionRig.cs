using Godot;
using System;
using System.Linq;

internal sealed class KeeperMotionRig
{
    private readonly Skeleton3D _rig;
    private readonly int _pelvis, _chest, _head;
    private readonly Leg _left, _right;

    internal KeeperMotionRig(Skeleton3D rig)
    {
        _rig = rig;
        _pelvis = KeeperBody.RequireBone(rig, "Pelvis");
        _chest = KeeperBody.RequireBone(rig, "Chest");
        _head = KeeperBody.RequireBone(rig, "Head");
        var uniform = rig.GetNode<MeshInstance3D>("Uniform").Mesh.SurfaceGetArrays(0);
        var vertices = uniform[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        _left = new(rig, KeeperHand.Left, vertices);
        _right = new(rig, KeeperHand.Right, vertices);
    }

    internal void Apply(KeeperMotionFrame pose)
    {
        var hips = new Transform3D(Basis.FromEuler(pose.PelvisAngles),
            _rig.GetBoneRest(_pelvis).Origin + pose.PelvisOffset);
        var left = _left.Target(pose.LeftFoot);
        var right = _right.Target(pose.RightFoot);
        hips.Origin.Y = Mathf.Min(hips.Origin.Y, Mathf.Min(_left.HipCeiling(hips, left), _right.HipCeiling(hips, right)));
        _rig.SetBonePosePosition(_pelvis, hips.Origin);
        _rig.SetBonePoseRotation(_pelvis, hips.Basis.GetRotationQuaternion());
        _rig.SetBonePoseRotation(_chest, Quaternion.FromEuler(pose.ChestAngles));
        _rig.SetBonePoseRotation(_head, Quaternion.FromEuler(pose.HeadAngles));
        _left.Apply(hips, left);
        _right.Apply(hips, right);
    }

    private readonly record struct FootTarget(Vector3 Ankle, Basis BootBasis);

    private sealed class Leg
    {
        private const float SoleBand = .060f, ContactBand = .005f, KneeSlack = .0005f;
        private readonly Skeleton3D _rig;
        private readonly int _thigh, _shin, _boot;
        private readonly Vector3 _hip, _ankle, _pole, _heel, _toe;
        private readonly Vector3[] _sole;
        private readonly float _upperLength, _lowerLength;
        private readonly Basis _upperFrameInverse, _lowerFrameInverse;

        internal Leg(Skeleton3D rig, KeeperHand hand, Vector3[] vertices)
        {
            _rig = rig;
            string suffix = hand == KeeperHand.Left ? "L" : "R";
            _thigh = KeeperBody.RequireBone(rig, "Thigh" + suffix);
            _shin = KeeperBody.RequireBone(rig, "Shin" + suffix);
            _boot = KeeperBody.RequireBone(rig, "Boot" + suffix);
            _hip = rig.GetBoneRest(_thigh).Origin;
            _ankle = rig.GetBoneGlobalRest(_boot).Origin;
            var upper = rig.GetBoneRest(_shin).Origin;
            var lower = rig.GetBoneRest(_boot).Origin;
            (_upperLength, _lowerLength) = (upper.Length(), lower.Length());
            _pole = upper.Slide((upper + lower).Normalized()).Normalized();
            var normal = upper.Cross(lower).Normalized();
            _upperFrameInverse = SegmentBasis(upper, normal).Transposed();
            _lowerFrameInverse = SegmentBasis(lower, normal).Transposed();
            int side = hand == KeeperHand.Left ? -1 : 1;
            _sole = vertices.Where(p => side * p.X > 0 && p.Y < SoleBand).Select(p => p - _ankle).ToArray();
            float bottom = _sole.Min(p => p.Y);
            var contact = _sole.Where(p => p.Y <= bottom + ContactBand).ToArray();
            _heel = contact.MaxBy(p => p.Z);
            _toe = contact.MinBy(p => p.Z);
        }

        internal FootTarget Target(KeeperMotionFoot foot)
        {
            var basis = new Basis(Vector3.Right, foot.Pitch);
            var pivot = foot.Pitch >= 0 ? _heel : _toe;
            var position = _ankle + foot.Offset + pivot - basis * pivot;
            float bottom = float.PositiveInfinity;
            foreach (var vertex in _sole)
                bottom = Mathf.Min(bottom, (basis * vertex).Y);
            position.Y = foot.Offset.Y - bottom;
            return new(position, basis);
        }

        internal float HipCeiling(Transform3D hips, FootTarget foot)
        {
            float reach = _upperLength + _lowerLength - KneeSlack;
            var hipOffset = hips.Basis * _hip;
            var separation = hips.Origin + hipOffset - foot.Ankle;
            float heightSquared = reach * reach - separation.X * separation.X - separation.Z * separation.Z;
            if (heightSquared <= 0)
                throw new ArgumentOutOfRangeException(nameof(foot), "Keeper foot target exceeds the leg span.");
            return foot.Ankle.Y + Mathf.Sqrt(heightSquared) - hipOffset.Y;
        }

        internal void Apply(Transform3D hips, FootTarget foot)
        {
            var span = foot.Ankle - hips * _hip;
            float distance = span.Length();
            if (distance <= Mathf.Abs(_upperLength - _lowerLength) || !float.IsFinite(distance))
                throw new ArgumentOutOfRangeException(nameof(foot), "Keeper foot target is too close to the hip.");
            var axis = span / distance;
            float projection = (_upperLength * _upperLength - _lowerLength * _lowerLength + distance * distance) / (2 * distance);
            float flex = Mathf.Sqrt(_upperLength * _upperLength - projection * projection);
            var upper = axis * projection + (hips.Basis * _pole).Slide(axis).Normalized() * flex;
            var lower = span - upper;
            var normal = upper.Cross(lower).Normalized();
            var thigh = SegmentBasis(upper, normal) * _upperFrameInverse;
            var shin = SegmentBasis(lower, normal) * _lowerFrameInverse;
            SetRotation(_thigh, hips.Basis, thigh);
            SetRotation(_shin, thigh, shin);
            SetRotation(_boot, shin, foot.BootBasis);
        }

        private void SetRotation(int bone, Basis parent, Basis basis) =>
            _rig.SetBonePoseRotation(bone, (parent.Transposed() * basis).GetRotationQuaternion());

        private static Basis SegmentBasis(Vector3 segment, Vector3 normal)
        {
            var axis = segment.Normalized();
            return new(axis, normal, axis.Cross(normal));
        }
    }
}
