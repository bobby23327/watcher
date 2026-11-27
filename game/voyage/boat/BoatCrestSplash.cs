using System;
using Godot;

public partial class BoatCrestSplash : CanvasLayer
{
    private const string ShaderPath = "res://game/voyage/boat/BoatCrestSplash.gdshader";
    private const string MeniscusShaderPath = "res://game/voyage/boat/helm_meniscus.gdshader";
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
    private const float LensSplashCoverage = 0.12f;
    private const float FilmCentreInset = 0.08f;
    private static readonly StringName Impact = "impact";
    private static readonly StringName Direction = "sweep_direction";
    private static readonly StringName Variation = "variation";
    private static readonly StringName PulseAge = "pulse_age";
    private static readonly StringName Aspect = "viewport_aspect";
    private static readonly StringName Illumination = "illumination";
    private static readonly StringName NearPlaneMap = "near_plane_map";
    private static readonly StringName NearPlaneActive = "near_plane_active";
    private static readonly StringName ExitDepth = "near_plane_shallows";
    private static readonly StringName SharedFilm = "shared_film";
    private readonly HelmWavePlane _plane = new();
    private Func<Vector2, float> _sampleHeight;
    private Func<float> _sampleIllumination;
    private HelmPlaneDepthSampler _samplePlane;
    private Action<Vector2, float> _injectFilm;
    private Action<float> _updateAudio;
    private Camera3D _observer;
    private ShaderMaterial _material;
    private ShaderMaterial _meniscusMaterial;
    private BackBufferCopy _sceneCopy;
    private ColorRect _meniscus;
    private float _lastDepth;
    private float _sampleElapsed;
    private float _pulseAge = PulseSeconds;
    private float _impact;
    private int _pulseIndex;
    private bool _armed;
    private bool _worldCurtain;
    private bool _planeActive, _filmInjected;
    private float _audioCoverage;

    internal float Opacity { get; private set; }
    internal uint PulseSerial { get; private set; }
    internal uint ConfirmedPulseSerial { get; private set; }

    internal void SetWorldCurtain(bool visible)
    {
        if (_worldCurtain == visible) return;
        _worldCurtain = visible;
        _material.SetShaderParameter("world_curtain", visible);
    }

    internal void Configure(Func<Vector2, float> sampleRenderedHeight, Func<float> illumination = null,
        HelmPlaneDepthSampler samplePlane = null, Action<Vector2, float> injectFilm = null, Action<float> updateAudio = null)
    {
        ArgumentNullException.ThrowIfNull(sampleRenderedHeight);
        _sampleHeight = sampleRenderedHeight;
        _sampleIllumination = illumination;
        _samplePlane = samplePlane ?? SampleIndividualDepths;
        _injectFilm = injectFilm;
        _updateAudio = updateAudio;
    }

    public override void _Ready()
    {
        if (_sampleHeight is null)
            throw new InvalidOperationException("The helm splash requires a rendered water height sampler.");
        var shader = GD.Load<Shader>(ShaderPath) ?? throw new InvalidOperationException($"Cannot load {ShaderPath}.");
        _material = new ShaderMaterial { Shader = shader };
        _material.SetShaderParameter("splash_atlas", LoadAtlas(AtlasPath));
        _material.SetShaderParameter("volume_atlas", LoadAtlas(VolumeAtlasPath));
        _material.SetShaderParameter(NearPlaneMap, _plane.Texture);
        Layer = HelmSplashLayer;
        PrepareMeniscus();
        AddSheet("Sheet", _material);
        Clear();
    }

    private void PrepareMeniscus()
    {
        var shader = GD.Load<Shader>(MeniscusShaderPath) ?? throw new InvalidOperationException($"Cannot load {MeniscusShaderPath}.");
        _meniscusMaterial = new ShaderMaterial { Shader = shader };
        _meniscusMaterial.SetShaderParameter(NearPlaneMap, _plane.Texture);
        _sceneCopy = new BackBufferCopy { CopyMode = BackBufferCopy.CopyModeEnum.Disabled };
        AddChild(_sceneCopy);
        _meniscus = AddSheet("Meniscus", _meniscusMaterial);
        _meniscus.Hide();
    }

    private ColorRect AddSheet(string name, ShaderMaterial material)
    {
        var sheet = new ColorRect { Name = name, Material = material, MouseFilter = Control.MouseFilterEnum.Ignore };
        AddChild(sheet);
        sheet.SetAnchorsAndOffsetsPreset(Control.LayoutPreset.FullRect);
        return sheet;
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
                UpdateContact(camera);
            }
            _sampleElapsed = 0f;
        }
        if (_pulseAge >= WaterlineSeconds) ClearContact();
        Present(camera.GetViewport());
    }

    internal void Clear()
    {
        _observer = null;
        _armed = false;
        _sampleElapsed = 0f;
        _pulseAge = PulseSeconds;
        Opacity = 0f;
        ClearContact();
        if (Visible) Hide();
    }

    public override void _ExitTree() => SetAudio(0f);

    public override void _Notification(int what)
    {
        if (what == NotificationPredelete) _plane.Dispose();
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

    private void UpdateContact(Camera3D camera)
    {
        Vector2 size = camera.GetViewport().GetVisibleRect().Size;
        if (size.X <= 0f || size.Y <= 0f)
        {
            ClearContact();
            return;
        }
        var contact = _plane.Sample(camera, size, _samplePlane);
        if (!_planeActive) _material.SetShaderParameter(NearPlaneActive, true);
        _planeActive = true;
        _material.SetShaderParameter(ExitDepth, Mathf.Max(0, contact.Shallowest));
        ShowMeniscus(contact.Shallowest <= 0f && contact.Deepest >= 0f);
        SetAudio(contact.Coverage * _impact);
        InjectFilm(contact);
    }

    private void InjectFilm(HelmWavePlane.Contact contact)
    {
        if (_injectFilm == null || _filmInjected || contact.Coverage < LensSplashCoverage) return;
        var centre = contact.Centre.Clamp(Vector2.One * FilmCentreInset, Vector2.One * (1f - FilmCentreInset));
        _injectFilm(centre, _impact * Mathf.Lerp(0.40f, 1f, contact.Coverage));
        _filmInjected = true;
        _material.SetShaderParameter(SharedFilm, true);
    }

    private void ClearContact()
    {
        if (_planeActive) _material.SetShaderParameter(NearPlaneActive, false);
        _planeActive = false;
        ShowMeniscus(false);
        SetAudio(0f);
    }

    private void ShowMeniscus(bool visible)
    {
        if (_meniscus.Visible == visible) return;
        _meniscus.Visible = visible;
        _sceneCopy.CopyMode = visible ? BackBufferCopy.CopyModeEnum.Viewport : BackBufferCopy.CopyModeEnum.Disabled;
    }

    private void SetAudio(float coverage)
    {
        if (_audioCoverage == coverage) return;
        _audioCoverage = coverage;
        _updateAudio?.Invoke(coverage);
    }

    private void SampleIndividualDepths(ReadOnlySpan<Vector3> points, Span<float> depths)
    {
        for (int index = 0; index < points.Length; index++)
        {
            Vector3 point = points[index];
            depths[index] = SampleHeight(new(point.X, point.Z)) - point.Y;
        }
    }

    private void StartSplash(float rise, float across, float ahead)
    {
        _armed = false;
        _pulseAge = InitialPulseAge;
        _filmInjected = false;
        _material.SetShaderParameter(SharedFilm, false);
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
        if (_meniscus.Visible) PresentMeniscus(size.X / size.Y, illumination);
        if (!Visible) Show();
    }

    private void PresentMeniscus(float aspect, float illumination)
    {
        _meniscusMaterial.SetShaderParameter(Aspect, aspect);
        _meniscusMaterial.SetShaderParameter(Illumination, illumination);
        _meniscusMaterial.SetShaderParameter(Impact, Opacity);
    }
}
