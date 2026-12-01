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
    private bool _porchWetnessEnabled;
    private WindowTowerSite _porchSite;
    internal PorchRainWetness PorchWetness { get; private set; }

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
        if (point is WindowTowerSite site) RegisterPorch(site);
        bool exterior = false;
        for (Node branch = point; branch != _station; branch = branch.GetParent())
            exterior |= branch.IsInGroup(ExteriorGroup);
        if (point is IRainBasin basin && _basins.Add(basin)) TrackWater(point);
        if (point is PorchPuddle puddle) puddle.BindRainCover(WeatherSource.Rain);
        if (!exterior || point is not GeometryInstance3D geometry || geometry.GetParent() is WindowRockSections) return;
        _receivers.Register(geometry);
        if (geometry is MeshInstance3D mesh) _splashes.Register(mesh);
    }

    private void Unregister(Node node)
    {
        if (node == _porchSite) ReleasePorch();
        if (node is IRainBasin basin) _basins.Remove(basin);
        if (node is Node3D point) _samplePoints.Remove(point);
        if (node is GeometryInstance3D geometry) _receivers.Remove(geometry);
        if (node is MeshInstance3D mesh) _splashes.Remove(mesh);
    }

    public override void _Process(double delta)
    {
        AdvancePorch();
        _elapsed += (float)(delta * WeatherSource.Clock.RateMultiplier);
        if (_elapsed < UpdateInterval) return;
        Advance(WeatherSource.Conditions, _elapsed, WeatherSource.HasSpatialAir ? _sampleAt : null);
        _elapsed = 0;
    }

    internal void SetPorchWetnessEnabled(bool enabled)
    {
        if (_porchWetnessEnabled == enabled) return;
        _porchWetnessEnabled = enabled;
        if (!enabled) { PorchWetness?.Suspend(); return; }
        PorchWetness?.Resume(WeatherSource.Clock.PlaybackSeconds);
        AdvancePorch();
    }

    private void RegisterPorch(WindowTowerSite site)
    {
        if (_porchSite != null && _porchSite != site)
            throw new InvalidOperationException("WATCH porch wetness supports one summit per station.");
        _porchSite = site;
    }

    private void AdvancePorch()
    {
        if (!_porchWetnessEnabled || _nodes == null) return;
        _nodes.Flush();
        if (_porchSite == null) return;
        var island = _station.Coast.Island as WindowStationIsland
            ?? throw new InvalidOperationException("WATCH porch wetness requires the window station island.");
        double playbackSeconds = WeatherSource.Clock.PlaybackSeconds;
        PorchWetness ??= new(_porchSite, island.PorchPaving, playbackSeconds, ReplacePorchFinish);
        PorchWetness.Advance(playbackSeconds, UpdateInterval, _sampleAt);
    }

    private void ReplacePorchFinish(MeshInstance3D mesh, int? slot, Material finish)
    {
        _receivers.Remove(mesh);
        if (slot is int index) mesh.SetSurfaceOverrideMaterial(index, finish);
        else mesh.MaterialOverride = finish;
        if (!mesh.IsInsideTree()) return;
        _receivers.Register(mesh);
        WeatherSource.GetNode<SeaCloudShadows>("SeaCloudShadows").RefreshMaterialReceiver(mesh);
    }

    private void ReleasePorch()
    {
        PorchWetness?.Dispose();
        PorchWetness = null;
        _porchSite = null;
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
        _nodes = null;
        ReleasePorch();
        _receivers?.Clear();
        _splashes?.ClearSurfaces();
        _basins.Clear();
        _samplePoints.Clear();
        RequestReady();
    }
}
