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
    [Export]
    public CoastalWaterOptics Optics { get; set; }
    [Export]
    public Weather Surface { get; set; }
    [Export(PropertyHint.Range, "0.01,0.3,0.01,suffix:m")]
    public float WaterlineHysteresis { get; set; } = 0.06f;
    [Export]
    public Godot.Collections.Array<NodePath> AtmosphericGeometry { get; set; } = new Godot.Collections.Array<NodePath>
    {
        new NodePath("../Weather/Rain"),
        new NodePath("../Weather/Rain/NearDrops"),
        new NodePath("../Weather/SuspendedRain"),
        new NodePath("../Weather/Sea/Surf")
    };
    public bool IsSubmerged
    {
        get => _waterEnvironment != null;
    }
    public float DepthBelowSurface
    {
        get => _depth;
    }
    private float _depth = 0.0f;
    private Camera3D _camera;
    private Godot.Environment _originalEnvironment;
    private Godot.Environment _waterEnvironment;
    private bool _originalAirborneVisibility = false;
    private Godot.Collections.Array<GeometryInstance3D> _precipitation = new();
    private List<uint> _originalLayers = new();
    private Vector2 _weatherMix = Vector2.Zero;
    private Camera3D _observer;
    private float _underwaterSeconds;
    private float _maximumDepth;
    private float _previousImmersion;
    private WetLens _lens;

    public override void _Ready()
    {
        _lens = GetNode<WetLens>("WetLens");
        if (Surface == null)
            throw new InvalidOperationException("Submersion requires the weather surface it samples.");
        if (Optics == null)
            throw new InvalidOperationException("Submersion requires a CoastalWaterOptics resource.");
        foreach (var path in AtmosphericGeometry)
        {
            var geometry = (GeometryInstance3D)GetNode(path);
            if (geometry == null)
                throw new InvalidOperationException(string.Format("Expected atmospheric geometry at {0}.", path));
            _precipitation.Add(geometry);
        }
    }

    public override void _Process(double deltaSeconds)
    {
        float delta = (float)deltaSeconds;
        var observer = GetViewport().GetCamera3D();
        bool continuous = GodotObject.IsInstanceValid(observer) && observer == _observer;
        if (!continuous)
            ResetObservation(observer);
        if (!GodotObject.IsInstanceValid(observer))
            return;
        var eye = observer.GetCameraTransform().Origin;
        var immersion = Surface.SampleHeight(new Vector2(eye.X, eye.Z)) - eye.Y;
        _depth = Mathf.Max(0.0f, immersion);
        UpdateWaterline(observer, immersion, delta, continuous);
        _previousImmersion = immersion;
        if (IsSubmerged)
        {
            _underwaterSeconds += delta;
            _maximumDepth = Mathf.Max(_maximumDepth, _depth);
            UpdateEnvironment((float)(deltaSeconds * Surface.Clock.RateMultiplier));
        }
    }

    private void UpdateWaterline(Camera3D observer, float immersion, float delta, bool continuous)
    {
        if (!IsSubmerged && immersion >= WaterlineHysteresis)
        {
            EnterWater(observer);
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
        ResetObservation(null);
    }

    private void EnterWater(Camera3D observer)
    {
        _underwaterSeconds = 0.0f;
        _maximumDepth = 0.0f;
        _camera = observer;
        _originalEnvironment = _camera.Environment;
        _waterEnvironment = Optics.MakeCameraEnvironment(Atmosphere());
        _weatherMix = Surface.CurrentWeather.AtmosphereBlend();
        Optics.Apply(_waterEnvironment, Atmosphere(), _depth, _weatherMix);
        _camera.Environment = _waterEnvironment;
        // Precipitation shares the sea's reflection layer. Only the submerged observer filters it.
        _originalAirborneVisibility = _camera.GetCullMaskValue(AirborneLayer);
        _originalLayers.Clear();
        foreach (var geometry in _precipitation)
        {
            _originalLayers.Add(geometry.Layers);
            geometry.Layers = (uint)AirborneMask;
        }
        _camera.SetCullMaskValue(AirborneLayer, false);
        EmitSignal(SignalName.ImmersionChanged, true);
    }

    private void LeaveWater()
    {
        if (GodotObject.IsInstanceValid(_camera))
        {
            if (_camera.Environment == _waterEnvironment)
            {
                _camera.Environment = _originalEnvironment;
            }
            _camera.SetCullMaskValue(AirborneLayer, _originalAirborneVisibility);
        }
        for (int index = 0; index < _precipitation.Count; index++)
        {
            var geometry = _precipitation[index];
            if (GodotObject.IsInstanceValid(geometry) && geometry.Layers == AirborneMask)
            {
                geometry.Layers = (uint)_originalLayers[index];
            }
        }
        _camera = null;
        _originalEnvironment = null;
        _waterEnvironment = null;
        EmitSignal(SignalName.ImmersionChanged, false);
    }

    private Godot.Environment Atmosphere()
    {
        if (_originalEnvironment != null)
            return _originalEnvironment;
        var world = _camera.GetWorld3D();
        var air = world.Environment != null ? world.Environment : world.FallbackEnvironment;
        if (air == null)
            throw new InvalidOperationException("WatchStation needs a WorldEnvironment for water lighting.");
        return air;
    }

    private void UpdateEnvironment(float delta)
    {
        _weatherMix = _weatherMix.Lerp(Surface.CurrentWeather.AtmosphereBlend(), 1.0f - Mathf.Exp(-delta / WeatherResponseSeconds));
        Optics.Apply(_waterEnvironment, Atmosphere(), _depth, _weatherMix);
    }
}
