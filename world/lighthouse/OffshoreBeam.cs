using Godot;

internal readonly record struct OffshoreBeam(Vector4 Lens, Vector4 Axis, Vector4 Radiance, float SeaLevel,
    Vector3 LanternCenter, float LanternRadius, bool HasLanternGeometry = true)
{
    // Match the offshore trace's transition in beam_path.gdshaderinc.
    private const float HandoffStartMeters = 100f;
    internal const float HandoffEndMeters = 240f;
    internal const float ReachMeters = 6500f, PupilRadiusMeters = 0.49f, HaloSlope = 0.145f;
    internal bool Active => Lens.W > 0f;
    internal float TraceStartMeters => HasLanternGeometry ? HandoffStartMeters : 0f;
    internal int ResolutionDivisor => (int)Radiance.W;
    internal Vector2 RainDrift { get; init; }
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
    [Export] public BeamQuality OffshoreQuality { get => Signal.Quality; set => Signal.Quality = value; }
    [Export] public LensFaces OffshoreFaces { get => Signal.Faces; set => Signal.Faces = value; }
    private float _daylight;

    internal OffshoreBeam CaptureOffshore(float seaLevel) => IsVisibleInTree()
        ? CaptureOffshore(seaLevel, hasLanternGeometry: true)
        : default;

    internal OffshoreBeam CaptureResidentOffshore(float seaLevel) => CaptureOffshore(seaLevel, hasLanternGeometry: false);

    internal void RefreshOffshoreOptics() => UpdateWindowTransmission();

    private OffshoreBeam CaptureOffshore(float seaLevel, bool hasLanternGeometry)
    {
        float transmission = hasLanternGeometry ? _window.Transmission : 1f;
        var beam = Signal.Capture(_projector.GlobalTransform, GlobalPosition, _window.LanternRadius,
            seaLevel, _daylight, _atmosphere.X, transmission);
        return hasLanternGeometry ? beam : beam with { HasLanternGeometry = false };
    }
}
