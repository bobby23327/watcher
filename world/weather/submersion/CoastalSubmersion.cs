using Godot;
using System;
using System.Collections.Generic;

[GlobalClass]
public partial class CoastalSubmersion : Node3D
{
    [Signal]
    public delegate void ImmersionChangedEventHandler(bool submerged);
    [Signal]
    public delegate void SurfaceCrossedEventHandler(bool submerged, float strength);

    public const int AirborneLayer = 19;
    public const int AirborneMask = 1 << AirborneLayer - 1;
    public const float WeatherResponseSeconds = 1.6f;
    private const float LensSamplingBandMeters = 0.6f;
    [Export]
    public CoastalWaterOptics Optics { get; set; }
    [Export]
    public Weather Surface { get; set; }
    [Export(PropertyHint.Range, "0.01,0.3,0.01,suffix:m")]
    public float WaterlineHysteresis { get; set; } = 0.06f;
    [Export]
    public GeometryInstance3D[] AtmosphericGeometry { get; set; } = [];
    public bool IsSubmerged { get; private set; }
    public float DepthBelowSurface => _depth;
    internal bool DeferDryStartupCapture { get; set; }

    private float _depth = 0.0f;
    private Godot.Environment _airSource;
    private Godot.Environment _waterEnvironment;
    private readonly Dictionary<GeometryInstance3D, uint> _originalLayers = new();
    private Vector2 _weatherMix = Vector2.Zero;
    private Camera3D _observer;
    private Viewport _listenerViewport;
    private static readonly StringName ListenerOwner = "_watcher_submersion_listener";
    internal static bool CoversAirView(Viewport viewport) =>
        viewport.HasMeta(ListenerOwner) && viewport.GetMeta(ListenerOwner).AsGodotObject() is CoastalSubmersion listener
        && listener._split.AirViewCovered;

    private float _underwaterSeconds;
    private float _maximumDepth;
    private float _previousImmersion;
    private WetLens _lens;
    private WaterlineView _split;
    internal void SetFrozenBackdrop(bool frozen) => _split.SetFrozenBackdrop(frozen);
    internal void SplashLens(Vector2 uv, float strength) => _lens?.Splash(uv.Clamp(Vector2.One * 0.08f, Vector2.One * 0.92f), strength);
    private Ocean _sea;

    public override void _Ready()
    {
        _lens = GetNode<WetLens>("WetLens");
        if (Surface == null)
            throw new InvalidOperationException("Submersion requires the weather surface it samples.");
        if (Optics == null)
            throw new InvalidOperationException("Submersion requires a CoastalWaterOptics resource.");
        _split = GetNode<WaterlineView>("WaterlineView");
        _sea = Surface.GetNode<Ocean>("Sea");
        _split.Bind(_sea, Surface.Atmosphere, GetParent());
        ArgumentNullException.ThrowIfNull(AtmosphericGeometry);
        foreach (var geometry in AtmosphericGeometry)
            if (!GodotObject.IsInstanceValid(geometry))
                throw new InvalidOperationException("AtmosphericGeometry must reference live geometry.");
    }

    public override void _Process(double deltaSeconds)
    {
        float delta = (float)deltaSeconds;
        if (!OwnsListener()) return;
        var observer = _listenerViewport.GetCamera3D();
        bool continuous = GodotObject.IsInstanceValid(observer) && observer == _observer;
        if (!continuous)
            ResetObservation(observer);
        if (!GodotObject.IsInstanceValid(observer))
            return;
        var eye = observer.GetCameraTransform().Origin;
        float immersion = _sea.SampleObserverDepth(eye);
        _depth = Mathf.Max(0.0f, immersion);
        UpdateWaterline(immersion, delta, continuous);
        _previousImmersion = immersion;
        if (IsSubmerged)
        {
            _underwaterSeconds += delta;
            _maximumDepth = Mathf.Max(_maximumDepth, _depth);
            float elapsed = delta * (float)Surface.Clock.RateMultiplier;
            _weatherMix = _weatherMix.Lerp(Surface.CurrentWeather.AtmosphereBlend(), 1.0f - Mathf.Exp(-elapsed / WeatherResponseSeconds));
        }
        UpdateLensContact(observer, immersion, delta);
    }

    private bool OwnsListener()
    {
        if (_listenerViewport != null) return true;
        var viewport = GetViewport();
        if (viewport.HasMeta(ListenerOwner)) return false;
        viewport.SetMeta(ListenerOwner, this);
        _listenerViewport = viewport;
        return true;
    }

    private void UpdateLensContact(Camera3D camera, float immersion, float seconds)
    {
        if (Mathf.Abs(immersion) > LensSamplingBandMeters)
        {
            _lens.ObserveCamera(camera, Surface, Vector4.One * immersion, seconds);
            if (immersion > 0) DrawWaterView(camera, new(Vector4.One, immersion, true), seconds);
            else DrawAirView(camera, immersion, seconds);
            return;
        }
        var depths = NearPlaneDepths(camera);
        _lens.ObserveCamera(camera, Surface, depths, seconds);
        if (depths[(int)depths.MaxAxisIndex()] < -WetLens.MeniscusMarginMeters)
        {
            DrawAirView(camera, immersion, seconds);
            return;
        }
        bool covered = depths[(int)depths.MinAxisIndex()] > WetLens.MeniscusMarginMeters;
        DrawWaterView(camera, new(depths, immersion, covered), seconds);
    }

    private Vector4 NearPlaneDepths(Camera3D camera)
    {
        var size = camera.GetViewport().GetVisibleRect().Size;
        float near = camera.Near;
        Span<Vector3> corners = stackalloc Vector3[]
        {
            camera.ProjectPosition(Vector2.Zero, near),
            camera.ProjectPosition(new(size.X, 0), near),
            camera.ProjectPosition(new(0, size.Y), near),
            camera.ProjectPosition(size, near)
        };
        Span<float> depths = stackalloc float[corners.Length];
        _sea.SampleObserverDepths(corners, depths);
        return new(depths[0], depths[1], depths[2], depths[3]);
    }

    private void DrawWaterView(Camera3D camera, WaterlineView.Contact contact, float seconds)
    {
        SeparateAirborneGeometry();
        var lighting = WaterLighting(camera);
        _split.Draw(camera, contact, seconds, lighting.Environment, lighting.Medium);
    }

    private void DrawAirView(Camera3D camera, float immersion, float seconds)
    {
        bool prepare = _split.DrawAir(camera, immersion, seconds);
        RestoreAirborneGeometry();
        if (!prepare || DeferDryStartupCapture) return;
        var lighting = WaterLighting(camera);
        _split.Prepare(camera, lighting.Environment, lighting.Medium, immersion);
    }

    private (Godot.Environment Environment, CoastalWaterOptics.Medium Medium) WaterLighting(Camera3D camera)
    {
        var air = ResolveAtmosphere(camera);
        if (air != _airSource)
        {
            _airSource = air;
            _waterEnvironment = Optics.MakeCameraEnvironment(air, _split.UsesSpectralFog);
        }
        var medium = Optics.Apply(_waterEnvironment, air, _depth, IsSubmerged ? _weatherMix : Surface.CurrentWeather.AtmosphereBlend());
        return (_waterEnvironment, medium);
    }

    private void UpdateWaterline(float immersion, float delta, bool continuous)
    {
        if (!IsSubmerged && immersion >= WaterlineHysteresis)
        {
            EnterWater();
            if (continuous)
            {
                const float FullPlungeMps = 2.4f;
                float rise = (immersion - _previousImmersion) / Mathf.Max(delta, 0.0001f);
                float strength = Mathf.Lerp(0.32f, 1.0f, Mathf.SmoothStep(0, FullPlungeMps, rise));
                EmitSignal(SignalName.SurfaceCrossed, true, strength);
            }
        }
        else if (IsSubmerged && immersion <= -WaterlineHysteresis)
        {
            LeaveWater();
            if (continuous)
                EmitSignal(SignalName.SurfaceCrossed, false, DiveExposure());
        }
    }

    // A survey cut may move the same camera from the reef to the tower in a single frame.
    public void CameraRelocated(Camera3D camera)
    {
        if (camera == _observer)
            ResetObservation(null);
    }

    private void ResetObservation(Camera3D next)
    {
        if (IsSubmerged)
            LeaveWater();
        _split.EndCapture();
        RestoreAirborneGeometry();
        _observer = next;
        _depth = 0.0f;
        _lens.ClearFilm();
    }

    private float DiveExposure()
    {
        const float SoakSeconds = 1.25f;
        const float SoakDepthMeters = 0.85f;
        float soak = Mathf.Max(_underwaterSeconds / SoakSeconds, _maximumDepth / SoakDepthMeters);
        return Mathf.Lerp(0.18f, 1.0f, Mathf.SmoothStep(0.0f, 1.0f, soak));
    }

    public override void _ExitTree()
    {
        if (_listenerViewport != null)
        {
            ResetObservation(null);
            _listenerViewport.RemoveMeta(ListenerOwner);
            _listenerViewport = null;
        }
        RequestReady();
    }

    private void EnterWater()
    {
        _underwaterSeconds = 0.0f;
        _maximumDepth = 0.0f;
        _weatherMix = Surface.CurrentWeather.AtmosphereBlend();
        IsSubmerged = true;
        EmitSignal(SignalName.ImmersionChanged, true);
    }

    private void SeparateAirborneGeometry()
    {
        if (_originalLayers.Count > 0) return;
        foreach (var geometry in AtmosphericGeometry)
        {
            if (!GodotObject.IsInstanceValid(geometry) || geometry.IsQueuedForDeletion()) continue;
            if (!_originalLayers.TryAdd(geometry, geometry.Layers)) continue;
            geometry.Layers = (uint)AirborneMask;
        }
    }

    private void LeaveWater()
    {
        IsSubmerged = false;
        EmitSignal(SignalName.ImmersionChanged, false);
    }

    private void RestoreAirborneGeometry()
    {
        foreach (var (geometry, layers) in _originalLayers)
            if (GodotObject.IsInstanceValid(geometry) && geometry.Layers == AirborneMask)
                geometry.Layers = layers;
        _originalLayers.Clear();
    }

    internal static Godot.Environment ResolveAtmosphere(Camera3D camera)
    {
        if (camera.Environment != null)
            return camera.Environment;
        var world = camera.GetWorld3D();
        var air = world.Environment != null ? world.Environment : world.FallbackEnvironment;
        if (air == null)
            throw new InvalidOperationException("WatchStation needs a WorldEnvironment for water lighting.");
        return air;
    }
}
