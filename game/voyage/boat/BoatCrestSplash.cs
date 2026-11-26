using System;
using Godot;

public partial class BoatCrestSplash : CanvasLayer
{
    private const string ShaderPath = "res://game/voyage/boat/BoatCrestSplash.gdshader";
    private const string AtlasPath = "res://game/voyage/boat/spray/boat_crest.png";
    private const string VolumeAtlasPath = "res://game/voyage/boat/spray/boat_crest_volume.png";
    private const int HelmSplashLayer = 2;
    private const float SampleInterval = 1f / 30f;
    private const float DryClearance = 0.16f;
    private const float ApproachBand = 0.26f;
    private const float ProbeDepthMargin = 0.08f;
    private const float MinimumApproachRise = 0.55f;
    private const float LeadSeconds = 0.13f;
    private const float ForeProbeReach = 0.9f;
    private const float SideProbeReach = 0.65f;
    private const float FullImpactRise = 2.8f;
    private const float PulseSeconds = 1.12f;
    private const float InitialPulseAge = 0.026f;
    private const float AttackSeconds = 0.085f;
    private const float RunoffStart = 0.24f;
    private const float WaterlineSeconds = 0.52f;
    private static readonly StringName Impact = "impact";
    private static readonly StringName Direction = "sweep_direction";
    private static readonly StringName Variation = "variation";
    private static readonly StringName PulseAge = "pulse_age";
    private static readonly StringName Aspect = "viewport_aspect";
    private static readonly StringName Illumination = "illumination";
    private static readonly StringName NearPlaneDepths = "near_plane_depths";
    private Func<Vector2, float> _sampleHeight;
    private Func<float> _sampleIllumination;
    private Camera3D _observer;
    private ShaderMaterial _material;
    private float _lastDepth;
    private float _sampleElapsed;
    private float _pulseAge = PulseSeconds;
    private float _impact;
    private int _pulseIndex;
    private bool _armed;
    private bool _worldCurtain;

    internal float Opacity { get; private set; }
    internal uint PulseSerial { get; private set; }
    internal uint ConfirmedPulseSerial { get; private set; }
    internal float ImpactStrength => _impact;
    internal float EyeDepth => _lastDepth;

    internal void SetWorldCurtain(bool visible)
    {
        if (_worldCurtain == visible) return;
        _worldCurtain = visible;
        _material.SetShaderParameter("world_curtain", visible);
    }

    internal void Configure(Func<Vector2, float> sampleRenderedHeight, Func<float> illumination = null)
    {
        ArgumentNullException.ThrowIfNull(sampleRenderedHeight);
        _sampleHeight = sampleRenderedHeight;
        _sampleIllumination = illumination;
    }

    public override void _Ready()
    {
        if (_sampleHeight is null)
            throw new InvalidOperationException("The helm splash requires a rendered water height sampler.");
        var shader = GD.Load<Shader>(ShaderPath) ?? throw new InvalidOperationException($"Cannot load {ShaderPath}.");
        _material = new ShaderMaterial { Shader = shader };
        _material.SetShaderParameter("splash_atlas", LoadAtlas(AtlasPath));
        _material.SetShaderParameter("volume_atlas", LoadAtlas(VolumeAtlasPath));
        Layer = HelmSplashLayer;
        var sheet = new ColorRect { Material = _material, MouseFilter = Control.MouseFilterEnum.Ignore };
        AddChild(sheet);
        sheet.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        Clear();
    }

    private static Texture2D LoadAtlas(string path)
    {
        var atlas = GD.Load<Texture2D>(path) ?? throw new InvalidOperationException($"Cannot load {path}.");
        if (atlas.GetWidth() % 2 != 0 || atlas.GetHeight() % 2 != 0)
            throw new InvalidOperationException($"The helm splash atlas at {path} requires four evenly sized tiles.");
        return atlas;
    }

    internal void Observe(Camera3D camera, float seconds)
    {
        ArgumentNullException.ThrowIfNull(camera);
        if (!float.IsFinite(seconds) || seconds < 0f)
            throw new ArgumentOutOfRangeException(nameof(seconds));
        bool continuous = camera == _observer;
        if (!continuous)
        {
            Clear();
            _observer = camera;
        }
        _pulseAge = Mathf.Min(_pulseAge + seconds, PulseSeconds);
        _sampleElapsed += seconds;
        if (!continuous || _sampleElapsed >= SampleInterval)
        {
            SampleCrest(camera.GetCameraTransform(), continuous ? _sampleElapsed : 0f);
            if (_pulseAge < WaterlineSeconds)
            {
                if (_lastDepth >= 0f) ConfirmedPulseSerial = PulseSerial;
                SampleNearPlane(camera);
            }
            _sampleElapsed = 0f;
        }
        Present(camera.GetViewport());
    }

    internal void Clear()
    {
        _observer = null;
        _armed = false;
        _sampleElapsed = 0f;
        _pulseAge = PulseSeconds;
        Opacity = 0f;
        if (Visible) Hide();
    }

    private void SampleCrest(Transform3D view, float sampleSeconds)
    {
        var eye = new Vector2(view.Origin.X, view.Origin.Z);
        float depth = SampleHeight(eye) - view.Origin.Y;
        if (sampleSeconds <= 0f)
        {
            _lastDepth = depth;
            _armed = depth < -ProbeDepthMargin;
            return;
        }
        bool crossed = depth >= 0f && _lastDepth < 0f;
        float rise = (depth - _lastDepth) / sampleSeconds;
        _lastDepth = depth;
        if (depth <= -DryClearance && rise <= 0f) _armed = true;
        if (!_armed || _pulseAge < WaterlineSeconds) return;
        bool approaching = depth >= -ApproachBand && rise >= MinimumApproachRise
            && depth + rise * LeadSeconds >= -ProbeDepthMargin;
        if (!crossed && !approaching) return;
        var face = ProbeWaveFace(view.Basis, eye, view.Origin.Y);
        if (crossed || face.Depth >= -ProbeDepthMargin)
            StartSplash(rise, face.Across, face.Ahead);
    }

    private (float Depth, float Across, float Ahead) ProbeWaveFace(Basis basis, Vector2 eye, float eyeHeight)
    {
        var right = new Vector2(basis.X.X, basis.X.Z).Normalized();
        var forward = new Vector2(right.Y, -right.X);
        float leftWater = SampleHeight(eye - right * SideProbeReach);
        float rightWater = SampleHeight(eye + right * SideProbeReach);
        float frontWater = SampleHeight(eye + forward * ForeProbeReach);
        float rearWater = SampleHeight(eye - forward * ForeProbeReach);
        float highest = Mathf.Max(Mathf.Max(leftWater, rightWater), Mathf.Max(frontWater, rearWater));
        return (highest - eyeHeight, (rightWater - leftWater) / (2f * SideProbeReach),
            (frontWater - rearWater) / (2f * ForeProbeReach));
    }

    private float SampleHeight(Vector2 point)
    {
        float water = _sampleHeight(point);
        if (!float.IsFinite(water))
            throw new InvalidOperationException($"Expected finite rendered water height at {point}.");
        return water;
    }

    private void SampleNearPlane(Camera3D camera)
    {
        // Match the near-plane geometry used by the waterline compositor, including camera roll.
        Vector2 size = camera.GetViewport().GetVisibleRect().Size;
        if (size.X <= 0f || size.Y <= 0f) return;
        float plane = camera.Near;
        var depths = new Vector4(DepthAt(camera.ProjectPosition(Vector2.Zero, plane)),
            DepthAt(camera.ProjectPosition(new(size.X, 0f), plane)),
            DepthAt(camera.ProjectPosition(new(0f, size.Y), plane)),
            DepthAt(camera.ProjectPosition(size, plane)));
        _material.SetShaderParameter(NearPlaneDepths, depths);
    }

    private float DepthAt(Vector3 point) => SampleHeight(new(point.X, point.Z)) - point.Y;

    private void StartSplash(float rise, float across, float ahead)
    {
        _armed = false;
        _pulseAge = InitialPulseAge;
        PulseSerial++;
        _impact = Mathf.Lerp(0.64f, 1f, Mathf.SmoothStep(0f, FullImpactRise, rise));
        _pulseIndex = (_pulseIndex + 1) % 11;
        float variation = _pulseIndex / 11f;
        float upward = Mathf.Lerp(-0.38f, -1f, Mathf.Clamp(Mathf.Abs(ahead) + 0.32f, 0f, 1f));
        var sweep = new Vector2(Mathf.Clamp(-2.4f * across, -1.3f, 1.3f) + 0.14f * (variation - 0.5f), upward);
        _material.SetShaderParameter(Direction, sweep.Normalized());
        _material.SetShaderParameter(Impact, _impact);
        _material.SetShaderParameter(Variation, variation);
    }

    private void Present(Viewport viewport)
    {
        Opacity = _impact * Mathf.SmoothStep(0f, AttackSeconds, _pulseAge)
            * (1f - Mathf.SmoothStep(RunoffStart, PulseSeconds, _pulseAge));
        if (Opacity <= 0f)
        {
            if (Visible) Hide();
            return;
        }
        var size = viewport.GetVisibleRect().Size;
        if (size.X <= 0f || size.Y <= 0f) return;
        float illumination = _sampleIllumination?.Invoke() ?? 1f;
        if (!float.IsFinite(illumination) || illumination < 0f || illumination > 1f)
            throw new InvalidOperationException("Helm splash illumination must be between zero and one.");
        _material.SetShaderParameter(PulseAge, _pulseAge);
        _material.SetShaderParameter(Aspect, size.X / size.Y);
        _material.SetShaderParameter(Illumination, illumination);
        if (!Visible) Show();
    }
}
