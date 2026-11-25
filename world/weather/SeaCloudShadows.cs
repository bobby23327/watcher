using Godot;
using System;

[Tool]
public partial class SeaCloudShadows : Node
{
    public const float DomainMeters = 8192.0f;
    public const int MapSide = 96;
    public const float SampleInterval = 0.30f;
    private const float MaxSunTurnCosine = 0.9994f;
    // Keep a representable directional-light carrier for sunlit texels next to a fully shaded island.
    private const float MinimumSolarGain = 1f / 1024f;
    private const float StormMoonMinimum = 0.22f;
    private const string ProjectionShader = "res://world/weather/sea_cloud_projection.gdshader";
    private readonly SubViewport[] _targets = new SubViewport[2];
    private readonly ShaderMaterial[] _projection = new ShaderMaterial[2];
    private ShaderMaterial _sky;
    private readonly IslandSunlight _island = new();
    private readonly CloudShadowReceivers _receivers = new();
    private WatchStation _station;
    private static readonly StringName[] TransportParameters =
        { "cloud_drift", "cell_axis", "storm_cell", "anvil_slip", "compact_cell", "mammatus_cover", "rain_slope", "pouch_field",
          "mammatus_patch_count", "mammatus_patches", "mammatus_feather_km", "hp_forward", "hp_rear", "hp_hook" };
    private Vector3 _lastSun;
    private int _latest;
    private float _age;
    private bool _valid;
    private bool _sampleIsland, _pendingLight, _resetLight, _moon;
    private bool _canReadLight;
    public float IslandTransmission => _island.Transmission;
    internal float IslandGain { get; private set; } = 1f;

    public override void _EnterTree()
    {
        RenderingServer.FramePostDraw += ReadIslandLight;
        GetTree().NodeAdded += OnNodeAdded;
        GetTree().NodeRemoved += _receivers.Remove;
        if (_station != null)
        {
            _receivers.Set("sea_cloud_domain_m", DomainMeters);
            BindIsland(_station);
        }
    }

    public override void _ExitTree()
    {
        RenderingServer.FramePostDraw -= ReadIslandLight;
        GetTree().NodeAdded -= OnNodeAdded;
        GetTree().NodeRemoved -= _receivers.Remove;
        _receivers.Clear();
        Invalidate(false);
    }

    internal void BindIsland(WatchStation station)
    {
        _station = station;
        foreach (GeometryInstance3D geometry in station.FindChildren("*", "GeometryInstance3D", true, false))
            if (IsMember(geometry)) _receivers.Bind(geometry);
    }

    private void OnNodeAdded(Node node)
    {
        if (node is GeometryInstance3D geometry && _station != null && IsMember(geometry))
            Callable.From(() =>
            {
                if (IsInstanceValid(this) && IsInsideTree() && IsInstanceValid(geometry) && geometry.IsInsideTree() && IsMember(geometry))
                    _receivers.Bind(geometry);
            }).CallDeferred();
    }

    private bool IsMember(Node node)
    {
        for (var parent = node.GetParent(); parent != _station; parent = parent.GetParent())
            if (parent == null || parent is WatchStation) return false;
        return true;
    }

    private void ReadIslandLight()
    {
        if (!_pendingLight) return;
        _pendingLight = false;
        _island.Request(_targets[_latest].GetTexture().GetRid(), _resetLight, _moon);
    }

    public void Setup(ShaderMaterial sky, ShaderMaterial water)
    {
        ArgumentNullException.ThrowIfNull(sky);
        ArgumentNullException.ThrowIfNull(water);
        if (_targets[0] != null) throw new InvalidOperationException("The sea cloud cache is already bound.");
        var banks = sky.GetShaderParameter("vapor").As<Texture2D>();
        var billows = sky.GetShaderParameter("billows").As<Texture3D>();
        if (banks == null || billows == null)
            throw new InvalidOperationException("Sea and sky require the same cloud density textures.");
        var shader = GD.Load<Shader>(ProjectionShader);
        _sky = sky;
        _canReadLight = RenderingServer.GetRenderingDevice() != null;
        for (int i = 0; i < _targets.Length; i++)
            CreateProjection(i, shader, banks, billows);
        _receivers.Add(water);
        _receivers.Set("sea_cloud_domain_m", DomainMeters);
    }

    private void CreateProjection(int index, Shader shader, Texture2D banks, Texture3D billows)
    {
        var target = new SubViewport { Name = $"CloudMap{index}", Disable3D = true, UseHdr2D = true,
            Size = new Vector2I(MapSide, MapSide), RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled };
        var pass = new ShaderMaterial { Shader = shader };
        pass.SetShaderParameter("vapor", banks);
        pass.SetShaderParameter("billows", billows);
        pass.SetShaderParameter("shadow_domain_m", DomainMeters);
        target.AddChild(new ColorRect { Size = target.Size, Material = pass });
        AddChild(target);
        _targets[index] = target;
        _projection[index] = pass;
    }

    public void Update(ShaderMaterial water, Vector3 sun, Vector2 weather, float cloudClock, float delta, bool sampleIsland = false)
    {
        if (_targets[0] == null) throw new InvalidOperationException("Bind the sea cloud cache before updating it.");
        if (delta < 0 || !float.IsFinite(delta)) throw new ArgumentOutOfRangeException(nameof(delta));
        if (!float.IsFinite(cloudClock)) throw new ArgumentOutOfRangeException(nameof(cloudClock));
        if (!sun.IsFinite() || !sun.IsNormalized()) throw new ArgumentException("Expected a unit solar direction.", nameof(sun));
        if (!weather.IsFinite() || weather != weather.Clamp(Vector2.Zero, Vector2.One))
            throw new ArgumentOutOfRangeException(nameof(weather));
        _receivers.Add(water);
        UpdateProjection(sun, weather, cloudClock, delta, sampleIsland);
    }

    private void UpdateProjection(Vector3 sun, Vector2 weather, float clock, float delta, bool sampleIsland)
    {
        _receivers.Set("solar_direction", sun);
        bool daylight = sun.Y > 0f;
        bool moon = sun.Y < 0f;
        if (moon != _moon) Invalidate(false);
        _moon = moon;
        _receivers.Set("sea_cloud_active", daylight ? 1f : 0f);
        SetIslandSampling((daylight || sampleIsland) && _canReadLight);
        if (!daylight && !_sampleIsland)
        {
            _valid = false;
            IslandGain = 1f;
            _receivers.Set("island_solar_gain", 1f);
            return;
        }
        _age += delta;
        var source = sun.Y < 0f ? -sun : sun;
        bool pausedSeek = delta == 0 && !_lastSun.IsEqualApprox(source);
        if (_valid && (pausedSeek || _lastSun.Dot(source) < MaxSunTurnCosine)) Invalidate();
        bool reset = !_valid || delta > SampleInterval;
        if (reset || _age >= SampleInterval)
            Publish(source, weather, clock, reset);
        _island.Advance(delta);
        _receivers.Set("sea_cloud_blend", Mathf.Clamp(_age / SampleInterval, 0, 1));
        IslandGain = daylight ? Mathf.Max(MinimumSolarGain, IslandTransmission) : Mathf.Lerp(StormMoonMinimum, 1f, IslandTransmission);
        _receivers.Set("island_solar_gain", daylight ? IslandGain : 1f);
    }

    private void SetIslandSampling(bool enabled)
    {
        if (enabled == _sampleIsland) return;
        _sampleIsland = enabled;
        Invalidate(false);
    }

    internal void Invalidate(bool keepLight = true)
    {
        _valid = _pendingLight = false;
        _island.Reset(keepLight);
    }

    private void Publish(Vector3 sun, Vector2 weather, float clock, bool reset)
    {
        int previous = _latest;
        _latest = 1 - previous;
        var pass = _projection[_latest];
        pass.SetShaderParameter("sun_direction", sun);
        pass.SetShaderParameter("squall", weather.X);
        pass.SetShaderParameter("anomaly", weather.Y);
        pass.SetShaderParameter("cloud_clock", clock);
        foreach (var parameter in TransportParameters)
            pass.SetShaderParameter(parameter, _sky.GetShaderParameter(parameter));
        _targets[_latest].RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        _receivers.Set("sea_cloud_earlier", _targets[reset ? _latest : previous].GetTexture());
        _receivers.Set("sea_cloud_later", _targets[_latest].GetTexture());
        _lastSun = sun;
        _valid = true;
        _pendingLight = _sampleIsland;
        _resetLight = reset;
        _age = reset ? 0.0f : _age % SampleInterval;
    }
}
