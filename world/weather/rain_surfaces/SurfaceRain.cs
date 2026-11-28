using Godot;
using System;
using System.Collections.Generic;

public partial class SurfaceRain : Node
{
    private const float UpdateInterval = 0.125f;
    private const string ExteriorGroup = "rain_exterior";
    [Export] public Weather WeatherSource { get; set; }
    [Export] public ExposureField Exposure { get; set; }
    [Export] public RainSurfaceProfile Profile { get; set; }
    public RainWater Water { get; } = new();
    private RainReceivers _receivers;
    private WatchStation _station;
    private ScopedSceneNodes _nodes;
    private readonly HashSet<IRainBasin> _basins = new();
    private RainSplashes _splashes;
    private StormThunder _thunder;
    private float _elapsed;
    private readonly RainWater _previous = new();
    private readonly Dictionary<Node3D, RainWater> _samplePoints = new();
    private Func<Vector3, AirConditions> _sampleAt;

    public override void _Ready()
    {
        _station = GetParent<WatchStation>();
        ArgumentNullException.ThrowIfNull(WeatherSource);
        ArgumentNullException.ThrowIfNull(Exposure);
        _receivers = new RainReceivers(Profile);
        _sampleAt = WeatherSource.SampleAt;
        _splashes = GetNode<RainSplashes>("Splashes");
        _splashes.Bind(WeatherSource, Exposure, _basins);
        _thunder = _station.Coast.Soundscape.GetNode<StormThunder>("Thunder");
        _thunder.PressureArrived += OnThunderPressure;
        _nodes = new ScopedSceneNodes(_station, node => node is Node3D, Register, Unregister);
        Advance(WeatherSource.Conditions, 0);
    }

    internal RainWater TrackWater(Node3D point)
    {
        if (_samplePoints.TryGetValue(point, out var water)) return water;
        water = new RainWater();
        water.CopyFrom(Water);
        _samplePoints.Add(point, water);
        return water;
    }

    private void OnThunderPressure(Vector3 source, float strength)
    {
        _nodes.Flush();
        foreach (var basin in _basins) basin.ApplyPressure(strength);
    }

    private void Register(Node node)
    {
        if (node is not Node3D point || !_station.IsAncestorOf(point)) return;
        bool exterior = false;
        for (Node branch = point; branch != _station; branch = branch.GetParent())
            exterior |= branch.IsInGroup(ExteriorGroup);
        if (point is IRainBasin basin && _basins.Add(basin)) TrackWater(point);
        if (point is PorchPuddle puddle) puddle.BindRainCover(WeatherSource.Rain);
        if (!exterior || point is not GeometryInstance3D geometry) return;
        _receivers.Register(geometry);
        if (geometry is MeshInstance3D mesh) _splashes.Register(mesh);
    }

    private void Unregister(Node node)
    {
        if (node is IRainBasin basin) _basins.Remove(basin);
        if (node is Node3D point) _samplePoints.Remove(point);
        if (node is GeometryInstance3D geometry) _receivers.Remove(geometry);
        if (node is MeshInstance3D mesh) _splashes.Remove(mesh);
    }

    public override void _Process(double delta)
    {
        _elapsed += (float)(delta * WeatherSource.Clock.RateMultiplier);
        if (_elapsed < UpdateInterval) return;
        Advance(WeatherSource.Conditions, _elapsed, WeatherSource.HasSpatialAir ? _sampleAt : null);
        _elapsed = 0;
    }

    internal void Advance(AirConditions air, float seconds, Func<Vector3, AirConditions> sampleAt = null)
    {
        _nodes.Flush();
        _previous.CopyFrom(Water);
        Water.Advance(air, seconds);
        _receivers.Advance(air, seconds, _previous, Water, sampleAt);
        foreach (var (point, water) in _samplePoints)
        {
            var local = sampleAt?.Invoke(point.GlobalPosition) ?? air;
            if (point is IRainBasin && Exposure.Sample(point.GlobalPosition).Sheltered)
                local = new(local.WindFromDegrees, local.WindSpeed, 0);
            water.Advance(local, seconds);
            if (point is IRainBasin basin) basin.SetRainwater(water.Pool, Mathf.Sqrt(local.RainRate / 100f));
        }
    }

    public override void _ExitTree()
    {
        _thunder.PressureArrived -= OnThunderPressure;
        _nodes.Dispose();
        _receivers?.Clear();
        _splashes?.ClearSurfaces();
        _basins.Clear();
        _samplePoints.Clear();
        RequestReady();
    }
}
