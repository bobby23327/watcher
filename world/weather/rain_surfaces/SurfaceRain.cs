using Godot;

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
    private bool _changed;

    public override void _Ready()
    {
        _station = GetParent<WatchStation>();
        _weather = _station.GetNode<Weather>("Weather");
        _harbour = _station.GetNode<Node3D>("Harbour");
        _basins = [_station.GetNode<PorchPuddle>("LighthouseSite/PorchPuddle"), _station.GetNode<PorchPuddle>("OuterLandingPuddle")];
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

    private void Register(GeometryInstance3D geometry)
    {
        _receivers.Register(geometry, _harbour.IsAncestorOf(geometry));
        if (geometry is MeshInstance3D mesh) _splashes.Register(mesh);
        _changed = true;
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
        if (node is GeometryInstance3D geometry) _receivers.Remove(geometry);
        if (node is MeshInstance3D mesh) _splashes.Remove(mesh);
    }

    public override void _Process(double delta)
    {
        _elapsed += (float)(delta * _weather.Clock.RateMultiplier);
        if (_elapsed < UpdateInterval) return;
        Advance(_weather.Conditions, _elapsed, _weather.RainRateAt);
        _elapsed = 0;
    }

    internal void Advance(AirConditions air, float seconds, System.Func<Vector3, float> rainAt = null)
    {
        float ground = Water.Ground, pool = Water.Pool;
        var walls = Water.Walls;
        Water.Advance(air, seconds);
        if (_changed || ground != Water.Ground || pool != Water.Pool || walls != Water.Walls)
            _receivers.Present(Water);
        foreach (var basin in _basins)
        {
            float rate = rainAt?.Invoke(basin.GlobalPosition) ?? air.RainRate;
            basin.SetRainwater(Water.Pool, Mathf.Sqrt(rate / 100f));
        }
        _changed = false;
    }

    public override void _ExitTree()
    {
        GetTree().NodeAdded -= OnNodeAdded;
        GetTree().NodeRemoved -= OnNodeRemoved;
    }
}
