using Godot;
using System;
using System.Collections.Generic;

public partial class SurfaceRain : Node
{
    private const float UpdateInterval = 0.125f;
    private const string ExteriorGroup = "rain_exterior";
    public RainWater Water { get; } = new();
    private readonly RainReceivers _receivers = new();
    private WatchStation _station;
    private Node3D _harbour;
    private Weather _weather;
    private PorchPuddle[] _basins;
    private RainSplashes _splashes;
    private float _elapsed;
    private readonly RainWater _previous = new();
    private readonly Dictionary<Node3D, RainWater> _samplePoints = new();
    private Func<Vector3, AirConditions> _sampleAt;

    public override void _Ready()
    {
        _station = GetParent<WatchStation>();
        _weather = _station.GetNode<Weather>("Weather");
        _sampleAt = _weather.SampleAt;
        _harbour = _station.GetNode<Node3D>("Harbour");
        _basins = [_station.GetNode<PorchPuddle>("LighthouseSite/PorchPuddle"), _station.GetNode<PorchPuddle>("OuterLandingPuddle")];
        foreach (var basin in _basins) TrackWater(basin);
        _splashes = GetNode<RainSplashes>("Splashes");
        _splashes.Bind(_weather, _station.GetNode<TowerShelter>("LighthouseSite/Shelter"), _basins);
        foreach (Node root in GetTree().GetNodesInGroup(ExteriorGroup))
        {
            if (!_station.IsAncestorOf(root)) continue;
            if (root is GeometryInstance3D geometry) Register(geometry);
            foreach (GeometryInstance3D child in root.FindChildren("*", "GeometryInstance3D", true, false))
                Register(child);
        }
        GetTree().NodeAdded += OnNodeAdded;
        GetTree().NodeRemoved += OnNodeRemoved;
        Advance(_weather.Conditions, 0);
    }

    internal RainWater TrackWater(Node3D point)
    {
        if (_samplePoints.TryGetValue(point, out var water)) return water;
        water = new RainWater();
        water.CopyFrom(Water);
        _samplePoints.Add(point, water);
        return water;
    }

    private void Register(GeometryInstance3D geometry)
    {
        _receivers.Register(geometry, _harbour.IsAncestorOf(geometry));
        if (geometry is MeshInstance3D mesh) _splashes.Register(mesh);
    }

    private void OnNodeAdded(Node node)
    {
        if (node is not GeometryInstance3D geometry || !_station.IsAncestorOf(node)) return;
        for (Node branch = node; branch != _station; branch = branch.GetParent())
            if (branch.IsInGroup(ExteriorGroup))
            {
                Register(geometry);
                return;
            }
    }

    private void OnNodeRemoved(Node node)
    {
        if (node is Node3D point) _samplePoints.Remove(point);
        if (node is GeometryInstance3D geometry) _receivers.Remove(geometry);
        if (node is MeshInstance3D mesh) _splashes.Remove(mesh);
    }

    public override void _Process(double delta)
    {
        _elapsed += (float)(delta * _weather.Clock.RateMultiplier);
        if (_elapsed < UpdateInterval) return;
        Advance(_weather.Conditions, _elapsed, _weather.HasSpatialAir ? _sampleAt : null);
        _elapsed = 0;
    }

    internal void Advance(AirConditions air, float seconds, Func<Vector3, AirConditions> sampleAt = null)
    {
        _previous.CopyFrom(Water);
        Water.Advance(air, seconds);
        _receivers.Advance(air, seconds, _previous, Water, sampleAt);
        foreach (var (point, water) in _samplePoints)
        {
            var local = sampleAt?.Invoke(point.GlobalPosition) ?? air;
            water.Advance(local, seconds);
            if (point is PorchPuddle basin)
                basin.SetRainwater(water.Pool, Mathf.Sqrt(local.RainRate / 100f));
        }
    }

    public override void _ExitTree()
    {
        GetTree().NodeAdded -= OnNodeAdded;
        GetTree().NodeRemoved -= OnNodeRemoved;
    }
}
