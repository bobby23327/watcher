using Godot;
using System;

public partial class Buoy : Node3D, IEnvironmentPlayback
{
    internal static readonly StringName OceanReceiverGroup = "harbour_buoy";
    private const float LensHalfHeight = 0.165f;
    private const float LensRings = 6.0f;
    private const float OpticRadiusMeters = 0.24f;
    private const float CandelaScale = 0.72f;
    private const float IntensityEpsilon = 0.004f;
    private static readonly Color WarningSignalSrgb = new("#d63a26");
    private static readonly StringName OpticSignal = "optic_signal";
    private static readonly StringName OpticGeometry = "optic_geometry";
    private static readonly StringName OpticEnvironment = "optic_environment";
    private static readonly StringName SingleSignalColor = "single_signal_color";
    private static readonly StringName SingleOpticParams = "single_optic_params";
    private static readonly StringName AtmosphereSignal = "atmosphere_signal";

    public float EnvironmentRate { private get; set; } = 1;
    [Export(PropertyHint.Range, "0.1,12.0,0.1")]
    public float FlashPeriodSeconds { get; set; } = 2.6f;

    [Export(PropertyHint.Range, "0.02,1.0,0.01")]
    public float FlashDuty { get; set; } = 0.2f;

    [Export(PropertyHint.Range, "0.1,2.0,0.05")]
    public float HullSampleRadius { get; set; } = 0.9f;

    private AnimatableBody3D _hull;
    private MeshInstance3D _halo;
    private MeshInstance3D _lens;
    private ShaderMaterial _haloMaterial;
    private ShaderMaterial _opticMaterial;
    private Func<Vector2, float> _sampleHeight;
    private Weather _weather;
    private Color _linearSignal;
    private Vector4 _publishedAtmosphere = new(-1f, -1f, -1f, -1f);
    private Vector4 _publishedOpticEnv = new(-1f, -1f, -1f, -1f);
    private float _publishedIntensity = -1f;
    private double _elapsed;
    private double _clockSeconds;

    public override void _EnterTree() => AddToGroup(OceanReceiverGroup);

    public override void _Ready()
    {
        if (!float.IsFinite(HullSampleRadius) || HullSampleRadius <= 0.0f)
            throw new ArgumentOutOfRangeException(nameof(HullSampleRadius));
        if (!float.IsFinite(FlashPeriodSeconds) || FlashPeriodSeconds <= 0.0f)
            throw new ArgumentOutOfRangeException(nameof(FlashPeriodSeconds));
        if (!float.IsFinite(FlashDuty) || FlashDuty <= 0.0f || FlashDuty > 1.0f)
            throw new ArgumentOutOfRangeException(nameof(FlashDuty));
        _hull = GetNode<AnimatableBody3D>("FloatingHull");
        var beacon = _hull.GetNode<Node3D>("FlashingBeacon");
        _halo = beacon.GetNode<MeshInstance3D>("SeaMistHalo");
        _lens = beacon.GetNode<MeshInstance3D>("FresnelLens");
        _haloMaterial = (ShaderMaterial)_halo.MaterialOverride;
        _opticMaterial = (ShaderMaterial)_lens.MaterialOverride;
        _linearSignal = BuoyPulse.NormalizeSignalLinear(WarningSignalSrgb);
        _lens.SetInstanceShaderParameter(OpticGeometry, new Vector4(LensHalfHeight, LensRings, 0.37f, 0f));
        _halo.SetInstanceShaderParameter(SingleOpticParams, new Vector4(OpticRadiusMeters, CandelaScale, 0.37f, 0f));
        ApplyIntensity(0f);
        if (_sampleHeight != null)
            FollowWave();
    }

    public void BindHeightSampler(Func<Vector2, float> sampler)
    {
        ArgumentNullException.ThrowIfNull(sampler);
        _sampleHeight = sampler;
        if (IsNodeReady())
            FollowWave();
    }

    internal void BindOcean(Weather weather)
    {
        ArgumentNullException.ThrowIfNull(weather);
        _weather = weather;
        BindHeightSampler(weather.SampleHeight);
    }

    internal void UnbindOcean(Weather weather)
    {
        if (_weather != weather) return;
        _weather = null;
        _sampleHeight = null;
    }

    public override void _Process(double deltaSeconds)
    {
        double step = deltaSeconds * EnvironmentRate;
        _clockSeconds += step;
        _elapsed = (_elapsed + step) % FlashPeriodSeconds;
        float intensity = BuoyPulse.EvaluateSingle(_elapsed, FlashPeriodSeconds * FlashDuty, _clockSeconds);
        ApplyIntensity(intensity);
        if (intensity > 0f) PublishAtmosphere();
        // The FFT advances on render frames. The plating and its physics body share that sample.
        if (_sampleHeight != null)
            FollowWave();
    }

    private void ApplyIntensity(float intensity)
    {
        bool visible = intensity > 0f;
        if (_halo.Visible != visible) _halo.Visible = visible;
        if (Mathf.Abs(intensity - _publishedIntensity) < IntensityEpsilon && (visible || _publishedIntensity == 0f))
            return;
        _publishedIntensity = intensity;
        var packed = new Vector4(_linearSignal.R, _linearSignal.G, _linearSignal.B, intensity);
        _lens.SetInstanceShaderParameter(OpticSignal, packed);
        if (visible) _halo.SetInstanceShaderParameter(SingleSignalColor, packed);
    }

    private void PublishAtmosphere()
    {
        Vector3 cameraPos = GetViewport()?.GetCamera3D()?.GlobalPosition ?? GlobalPosition;
        var atmosphere = _weather != null
            ? _weather.SampleNavigationLightAtmosphere(cameraPos)
            : new NavigationLightAtmosphere(0.00032f, 0f, 0.25f);
        var packed = new Vector4(atmosphere.ExtinctionPerMetre, atmosphere.Daylight, atmosphere.HazeScatter, 0f);
        if (packed.DistanceSquaredTo(_publishedAtmosphere) >= 1e-10f)
        {
            _publishedAtmosphere = packed;
            _haloMaterial.SetShaderParameter(AtmosphereSignal, packed);
        }
        var opticEnv = new Vector4(atmosphere.Daylight, atmosphere.HazeScatter, 0f, 0f);
        if (opticEnv.DistanceSquaredTo(_publishedOpticEnv) >= 1e-8f)
        {
            _publishedOpticEnv = opticEnv;
            _opticMaterial.SetShaderParameter(OpticEnvironment, opticEnv);
        }
    }

    private void FollowWave()
    {
        var point = new Vector2(GlobalPosition.X, GlobalPosition.Z);
        _hull.GlobalTransform = WaterplanePose(point, HullSampleRadius, GlobalBasis.Z, _sampleHeight);
    }

    internal static Transform3D WaterplanePose(Vector2 point, float radius, Vector3 reverseHeading,
        Func<Vector2, float> sampleHeight)
    {
        // Four equal columns at R / sqrt(2) integrate the circular waterplane's area and second moments.
        float arm = radius * Mathf.Sqrt(0.5f);
        float east = sampleHeight(point + Vector2.Right * arm);
        float west = sampleHeight(point - Vector2.Right * arm);
        float south = sampleHeight(point + Vector2.Down * arm);
        float north = sampleHeight(point - Vector2.Down * arm);
        float height = (east + west + south + north) * 0.25f;
        if (!float.IsFinite(height)) throw new InvalidOperationException("Buoy flotation needs finite water-column heights.");
        float dx = (east - west) / (2f * arm);
        float dz = (south - north) / (2f * arm);
        var up = new Vector3(-dx, 1.0f, -dz).Normalized();
        var right = up.Cross(reverseHeading).Normalized();
        var attitude = new Basis(right, up, right.Cross(up).Normalized());
        return new Transform3D(attitude, new Vector3(point.X, height, point.Y));
    }
}
