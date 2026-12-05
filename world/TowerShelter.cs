using Godot;
using System;

[GlobalClass]
public partial class TowerShelter : Marker3D
{
    [Export(PropertyHint.Range, "0.1,25.0,0.05,suffix:m")] public float InnerRadius { get; set; } = 3.38f;
    [Export(PropertyHint.Range, "0.1,30.0,0.05,suffix:m")] public float RoofHeight { get; set; } = 15.6f;
    [Export(PropertyHint.Range, "0,1,0.01")] public float ColdBreathFactor { get; set; }
    [Export] public int ThermalPriority { get; set; }

    private readonly record struct EnvelopeInputs(Transform3D Pose, float Radius, float Height, float ColdBreath);
    private EnvelopeInputs? _envelopeInputs;
    private (Vector4 Cylinder, float Height) _envelope;

    internal (Vector4 Cylinder, float Height) Envelope()
    {
        var input = new EnvelopeInputs(GlobalTransform, InnerRadius, RoofHeight, ColdBreathFactor);
        if (_envelopeInputs == input) return _envelope;
        var basis = input.Pose.Basis;
        float radiusScale = basis.X.Length();
        if (!basis.Y.Normalized().IsEqualApprox(Vector3.Up) || !Mathf.IsEqualApprox(radiusScale, basis.Z.Length())
            || !input.Pose.IsFinite() || !float.IsFinite(input.Radius) || input.Radius <= 0 ||
            !float.IsFinite(input.Height) || input.Height <= 0 || !float.IsFinite(input.ColdBreath) ||
            input.ColdBreath is < 0 or > 1 || radiusScale <= 0)
            throw new InvalidOperationException($"Invalid upright circular shelter at {GetPath()}.");
        var origin = input.Pose.Origin;
        _envelope = (new(origin.X, origin.Y, origin.Z, radiusScale * input.Radius), input.Height * basis.Y.Length());
        _envelopeInputs = input;
        return _envelope;
    }

    public bool Encloses(Vector3 eye)
    {
        var local = ToLocal(eye);
        return local.Y >= 0 && local.Y < RoofHeight && new Vector2(local.X, local.Z).LengthSquared() < InnerRadius * InnerRadius;
    }

    internal bool Overlaps(TowerShelter other)
    {
        var (a, heightA) = Envelope();
        var (b, heightB) = other.Envelope();
        var separation = new Vector2(a.X - b.X, a.Z - b.Z);
        return a.Y < b.Y + heightB && b.Y < a.Y + heightA && separation.LengthSquared() < Mathf.Pow(a.W + b.W, 2);
    }
}
