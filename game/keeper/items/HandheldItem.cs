using Godot;
using System;

public enum KeeperHand { Left, Right }

[GlobalClass]
public partial class HandheldItem : Node3D
{
    [Export(PropertyHint.Range, "0,1,0.01")] public float FingerExtension { get; set; }
    [Export(PropertyHint.Range, "0,50,1,degrees")] public float SwingLimitDegrees { get; set; }

    private float _angle, _speed;
    private Transform3D _fromGrip;
    private const float SuspensionFrequency = 7.5f;

    internal Transform3D Fit(KeeperHand hand)
    {
        var marker = GetNodeOrNull<Marker3D>(hand == KeeperHand.Left ? "LeftGrip" : "RightGrip");
        if (marker == null)
            throw new ArgumentException($"{Name} has no authored {hand} hand grip.", nameof(hand));
        return marker.Transform.AffineInverse();
    }

    internal void Mount(Transform3D fromGrip)
    {
        _fromGrip = fromGrip;
        _angle = _speed = 0;
        Transform = fromGrip;
    }

    internal void Swing(Basis socket, float impulse, float delta)
    {
        if (SwingLimitDegrees == 0) return;
        var down = socket.Orthonormalized().Transposed() * Vector3.Down;
        float limit = Mathf.DegToRad(SwingLimitDegrees);
        float target = Mathf.Clamp(Mathf.Atan2(-down.Z, -down.Y) + impulse, -limit, limit);
        float offset = _angle - target;
        float response = _speed + SuspensionFrequency * offset;
        float decay = Mathf.Exp(-SuspensionFrequency * delta);
        _angle = target + (offset + response * delta) * decay;
        _speed = (_speed - SuspensionFrequency * response * delta) * decay;
        Transform = new Transform3D(new Basis(Vector3.Right, _angle), Vector3.Zero) * _fromGrip;
    }
}
