using Godot;

internal sealed class KeeperLimb
{
    private readonly Skeleton3D _rig;
    private readonly int _thigh, _shin, _boot;
    private readonly float _upperLength, _lowerLength, _hipRest, _kneeRest;

    internal KeeperLimb(Skeleton3D rig, KeeperHand side)
    {
        _rig = rig;
        string suffix = side == KeeperHand.Left ? "L" : "R";
        int Joint(string name) => KeeperBody.RequireBone(rig, name + suffix);
        (_thigh, _shin, _boot) = (Joint("Thigh"), Joint("Shin"), Joint("Boot"));
        var upper = rig.GetBoneRest(_shin).Origin;
        var lower = rig.GetBoneRest(_boot).Origin;
        _upperLength = new Vector2(upper.Y, upper.Z).Length();
        _lowerLength = new Vector2(lower.Y, lower.Z).Length();
        _hipRest = Mathf.Atan2(-upper.Z, -upper.Y);
        _kneeRest = Mathf.Atan2(-lower.Z, -lower.Y) - _hipRest;
    }

    // Solve in the sagittal plane so lowering the pelvis flexes both joints with soles on the deck.
    internal void Step(float drop, Vector3 ankle, float toe, float blend)
    {
        float down = _upperLength * Mathf.Cos(_hipRest) + _lowerLength * Mathf.Cos(_hipRest + _kneeRest) - drop - ankle.Y;
        float forward = _upperLength * Mathf.Sin(_hipRest) + _lowerLength * Mathf.Sin(_hipRest + _kneeRest) - ankle.Z;
        float span = Mathf.Clamp(new Vector2(forward, down).Length(), .09f, _upperLength + _lowerLength);
        float hip = Mathf.Atan2(forward, down) + TriangleAngle(span, _upperLength, _lowerLength);
        float knee = TriangleAngle(_upperLength, _lowerLength, span) - Mathf.Pi;
        float sideAngle = Mathf.Atan2(ankle.X, Mathf.Max(down, .12f));
        Rotate(_thigh, new(hip - _hipRest, 0, sideAngle), blend);
        Rotate(_shin, new(knee - _kneeRest, 0, 0), blend);
        Rotate(_boot, new(toe - hip - knee + _hipRest + _kneeRest, 0, -sideAngle), blend);
    }

    private static float TriangleAngle(float a, float b, float opposite) =>
        Mathf.Acos(Mathf.Clamp((a*a + b*b - opposite*opposite)/(2*a*b), -1, 1));

    private void Rotate(int bone, Vector3 angles, float blend)
    {
        var target = Quaternion.FromEuler(angles);
        // Slerp uses linear interpolation for small angles. Renormalize before
        // storing the pose so repeated sub-physics-frame blends stay on the unit sphere.
        var rotation = _rig.GetBonePoseRotation(bone).Slerp(target, blend);
        _rig.SetBonePoseRotation(bone, rotation.Normalized());
    }
}
