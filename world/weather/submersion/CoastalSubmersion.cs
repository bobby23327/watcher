using Godot;
using System;
using System.Collections.Generic;

[GlobalClass]
public partial class CoastalSubmersion : Node3D
{
    [Signal]
    public delegate void ImmersionChangedEventHandler(bool submerged);

    public const int AirborneLayer = 19;
    public const int AirborneMask = 1 << AirborneLayer - 1;
    public const float WeatherResponseSeconds = 1.6f;
    [Export]
    public CoastalWaterOptics Optics { get; set; }
    [Export]
    public NodePath SeaMeshPath { get; set; } = new NodePath("../Weather/Sea");
    [Export(PropertyHint.Range, "0.01,0.3,0.01,suffix:m")]
    public float WaterlineHysteresis { get; set; } = 0.06f;
    [Export]
    public Godot.Collections.Array<NodePath> AtmosphericGeometry { get; set; } = new Godot.Collections.Array<NodePath>
    {
        new NodePath("../Weather/Rain"),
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
    private WatchStation _station;
    private MeshInstance3D _seaMesh;
    private float _depth = 0.0f;
    private Camera3D _camera;
    private Godot.Environment _originalEnvironment;
    private Godot.Environment _waterEnvironment;
    private ShaderMaterial _surface;
    private Variant _priorScatter;
    private Variant _priorExtinction;
    private bool _originalAirborneVisibility = false;
    private Godot.Collections.Array<GeometryInstance3D> _precipitation = new();
    private List<uint> _originalLayers = new();
    private Vector2 _weatherMix = Vector2.Zero;

    public override void _Ready()
    {
        _station = (WatchStation)GetParent();
        _seaMesh = (MeshInstance3D)GetNode(SeaMeshPath);
        if (_station == null)
            throw new InvalidOperationException("Submersion must be a direct child of WatchStation.");
        if (Optics == null)
            throw new InvalidOperationException("Submersion requires a CoastalWaterOptics resource.");
        if (!(_seaMesh.MaterialOverride is ShaderMaterial))
            throw new InvalidOperationException("Submersion needs a sea surface ShaderMaterial.");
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
        if (IsSubmerged && (!GodotObject.IsInstanceValid(_camera) || observer != _camera))
        {
            LeaveWater();
        }
        if (!GodotObject.IsInstanceValid(observer))
        {
            _depth = 0.0f;
            return;
        }
        var eye = observer.GetCameraTransform().Origin;
        var immersion = _station.SeaHeightAt(new Vector2(eye.X, eye.Z)) - eye.Y;
        _depth = Mathf.Max(0.0f, immersion);
        if (!IsSubmerged && immersion >= WaterlineHysteresis)
        {
            EnterWater(observer);
        }
        else if (IsSubmerged && immersion <= -WaterlineHysteresis)
        {
            LeaveWater();
        }
        if (IsSubmerged)
        {
            UpdateEnvironment(delta);
        }
    }

    public override void _ExitTree()
    {
        if (IsSubmerged)
        {
            LeaveWater();
        }
    }

    private void EnterWater(Camera3D observer)
    {
        _camera = observer;
        _originalEnvironment = _camera.Environment;
        _waterEnvironment = Optics.MakeCameraEnvironment(Atmosphere());
        _surface = (ShaderMaterial)_seaMesh.MaterialOverride;
        _priorScatter = _surface.GetShaderParameter("submerged_scatter");
        _priorExtinction = _surface.GetShaderParameter("submerged_extinction");
        _weatherMix = WeatherTarget();
        SetOptics();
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
        _surface.SetShaderParameter("submerged_scatter", _priorScatter);
        _surface.SetShaderParameter("submerged_extinction", _priorExtinction);
        _surface = null;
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

    private Vector2 WeatherTarget()
    {
        return new Vector2(_station.Weather == WatchStation.SeaState.Squall ? 1 : 0, _station.Weather == WatchStation.SeaState.DeadCalm ? 1 : 0);
    }

    private void UpdateEnvironment(float delta)
    {
        _weatherMix = _weatherMix.Lerp(WeatherTarget(), 1.0f - Mathf.Exp(-delta / WeatherResponseSeconds));
        SetOptics();
    }

    private void SetOptics()
    {
        Optics.Apply(_waterEnvironment, Atmosphere(), _depth, _weatherMix);
        var tint = _waterEnvironment.FogLightColor.SrgbToLinear() * _waterEnvironment.FogLightEnergy;
        _surface.SetShaderParameter("submerged_scatter", new Vector3(tint.R, tint.G, tint.B));
        _surface.SetShaderParameter("submerged_extinction", _waterEnvironment.FogDensity);
    }
}
