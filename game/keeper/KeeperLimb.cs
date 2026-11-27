using Godot;
using System;

internal sealed class KeeperLimb
{
    private readonly Skeleton3D _rig;
    private readonly int _arm, _forearm, _hand, _thigh, _shin, _boot;
    private readonly int[] _digit = new int[5], _tip = new int[5];
    private readonly float _side, _upperLength, _lowerLength, _hipRest, _kneeRest;
    private float _extension;

    internal KeeperLimb(Skeleton3D rig, KeeperHand side)
    {
        _rig = rig;
        _side = side == KeeperHand.Left ? -1 : 1;
        string suffix = side == KeeperHand.Left ? "L" : "R";
        int Joint(string name) => KeeperBody.RequireBone(rig, name + suffix);
        (_arm, _forearm, _hand) = (Joint("Arm"), Joint("Forearm"), Joint("Hand"));
        (_thigh, _shin, _boot) = (Joint("Thigh"), Joint("Shin"), Joint("Boot"));
        for (int i = 0; i < _digit.Length; i++) (_digit[i], _tip[i]) = (Joint($"Digit{i}"), Joint($"Tip{i}"));
        var upper = rig.GetBoneRest(_shin).Origin;
        var lower = rig.GetBoneRest(_boot).Origin;
        _upperLength = new Vector2(upper.Y, upper.Z).Length();
        _lowerLength = new Vector2(lower.Y, lower.Z).Length();
        _hipRest = Mathf.Atan2(-upper.Z, -upper.Y);
        _kneeRest = Mathf.Atan2(-lower.Z, -lower.Y) - _hipRest;
    }

    internal void Reach(Vector3 arm, Vector3 forearm, Vector3 wrist, float blend)
    {
        Rotate(_arm, arm, blend);
        Rotate(_forearm, forearm, blend);
        Rotate(_hand, wrist, blend);
    }

    internal void Fingers(float open, float blend)
    {
        if (Mathf.IsEqualApprox(_extension, open)) return;
        _extension = Mathf.Lerp(_extension, open, blend);
        for (int i = 0; i < _digit.Length; i++)
        {
            bool thumb = i == 4;
            var axis = _side > 0 ? Vector3.Right : Vector3.Up;
            float fan = thumb ? -.25f : .055f * (i - 1.5f);
            float uncurl = _side > 0 ? .73f : .68f;
            var curl = new Quaternion(axis, _extension * (thumb ? -.32f : uncurl));
            _rig.SetBonePoseRotation(_digit[i], new Quaternion(Vector3.Back, _extension * fan) * curl);
            _rig.SetBonePoseRotation(_tip[i], new Quaternion(axis, _extension * (thumb ? .25f : 1.05f)));
        }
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
        _rig.SetBonePoseRotation(bone, _rig.GetBonePoseRotation(bone).Slerp(target, blend));
    }
}
