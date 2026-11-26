using Godot;
using System;

internal readonly record struct OffshoreBeam(Vector4 Lens, Vector4 Axis, Vector4 Radiance, float SeaLevel,
    Vector3 LanternCenter, float LanternRadius)
{
    // Match the circumscribed caps in offshore_profile and offshore_trace.
    internal const float StartMeters = 100f, ReachMeters = 6500f, PupilRadiusMeters = 0.49f, HaloSlope = 0.145f;
    internal bool Active => Lens.W > 0f;
    internal int ResolutionDivisor => (int)Radiance.W;
    internal Vector3 Position => new(Lens.X, Lens.Y, Lens.Z);
    internal Vector3 FaceDirection(int face) =>
        new Vector3(Axis.X, Axis.Y, Axis.Z).Rotated(Vector3.Up, face * Mathf.Tau / Lens.W);
    internal static readonly StringName LensKey = "beacon_lens";
    internal static readonly StringName AxisKey = "beacon_axis";
    internal static readonly StringName RadianceKey = "beacon_radiance";

    internal void Apply(ShaderMaterial material)
    {
        material.SetShaderParameter(LensKey, Lens);
        material.SetShaderParameter(AxisKey, Axis);
        material.SetShaderParameter(RadianceKey, Radiance);
    }
}

public partial class LighthouseBeacon
{
    public enum BeamQuality { Off = 0, High = 2, Economy = 4 }
    public enum LensFaces { Single = 1, Double = 2, Four = 4 }
    [Export] public BeamQuality OffshoreQuality { get; set; } = BeamQuality.High;
    [Export] public LensFaces OffshoreFaces { get; set; } = LensFaces.Single;
    private float _daylight;

    internal OffshoreBeam CaptureOffshore(float seaLevel)
    {
        if (!Enum.IsDefined(OffshoreQuality) || !Enum.IsDefined(OffshoreFaces))
            throw new InvalidOperationException("Unsupported offshore lighthouse optics.");
        if (!Powered || OffshoreQuality == BeamQuality.Off || !IsVisibleInTree()) return default;
        var origin = _projector.GlobalPosition;
        var axis = -_projector.GlobalBasis.Z.Normalized();
        var tint = FilterColors[(int)CurrentOpticalFilter].SrgbToLinear();
        float gain = Mathf.Lerp(1f, 0.12f, _daylight) * _window.Transmission;
        return new(new(origin.X, origin.Y, origin.Z, (int)OffshoreFaces),
            new(axis.X, axis.Y, axis.Z, _atmosphere.X),
            new(tint.R * gain, tint.G * gain, tint.B * gain, (int)OffshoreQuality), seaLevel,
            GlobalPosition, _window.LanternRadius);
    }
}
