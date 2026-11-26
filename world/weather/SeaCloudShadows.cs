using Godot;
using System;

[Tool]
public partial class SeaCloudShadows : Node
{
    public const float DomainMeters = 8192.0f;
    public const float NearDomainMeters = 1024f;
    public const int MapSide = 96;
    public const float SampleInterval = 0.30f;
    private const float CascadeInterval = 2f * SampleInterval;
    private const float MinimumFrameInterval = 0.05f;
    private const float MaxSunTurnCosine = 0.9994f;
    // Keep a representable directional-light carrier for sunlit texels next to a fully shaded island.
    private const float MinimumSolarGain = 1f / 1024f;
    private const float StormMoonMinimum = 0.22f;
    private const string ProjectionShader = "res://world/weather/sea_cloud_projection.gdshader";
    private static class Uniform
    {
        internal static readonly StringName SolarDirection = "solar_direction";
        internal static readonly StringName Active = "sea_cloud_active";
        internal static readonly StringName NearActive = "sea_cloud_near_active";
        internal static readonly StringName Center = "sea_cloud_center_xz";
        internal static readonly StringName IslandSolarGain = "island_solar_gain";
        internal static readonly StringName ProjectionLight = "sun_direction";
        internal static readonly StringName ProjectionCenter = "shadow_center_xz";
        internal static readonly StringName Squall = "squall";
        internal static readonly StringName Calm = "anomaly";
        internal static readonly StringName Clock = "cloud_clock";
    }
    internal readonly record struct CascadeSnapshot(Texture2D Earlier, Texture2D Later, float DomainMeters, float Blend);
    internal readonly record struct Snapshot(CascadeSnapshot Near, CascadeSnapshot Far, Vector2 CenterXZ, bool Active);

    private sealed class Cascade(float domain, string prefix)
    {
        internal readonly SubViewport[] Targets = new SubViewport[2];
        internal readonly ShaderMaterial[] Projection = new ShaderMaterial[2];
        internal readonly float Domain = domain;
        internal readonly StringName EarlierParameter = prefix + "_earlier";
        internal readonly StringName LaterParameter = prefix + "_later";
        internal readonly StringName DomainParameter = prefix + "_domain_m";
        internal readonly StringName BlendParameter = prefix + "_blend";
        internal int Latest;
        internal int Earlier;
        internal float Age;
        internal float Blend => Mathf.Min(1f, Age / CascadeInterval);
        internal ViewportTexture Texture => Targets[Latest].GetTexture();
        internal CascadeSnapshot Capture() => new(Targets[Earlier].GetTexture(), Texture, Domain, Blend);
    }

    private readonly Cascade _near = new(NearDomainMeters, "sea_cloud_near");
    private readonly Cascade _far = new(DomainMeters, "sea_cloud");
    private ShaderMaterial _sky;
    private readonly IslandSunlight _island = new();
    private readonly CloudShadowReceivers _receivers = new();
    private WatchStation _station;
    private static readonly StringName[] TransportParameters =
        { "cloud_drift", "cell_axis", "storm_cell", "anvil_slip", "compact_cell", "mammatus_cover", "rain_slope", "pouch_field",
          "mammatus_patch_count", "mammatus_patches", "mammatus_feather_km", "hp_forward", "hp_rear", "hp_hook" };
    private Vector3 _lastSun;
    private Vector2 _center;
    private float _sampleAge, _realAge;
    private bool _valid, _daylight, _nearNext = true;
    private bool _sampleIsland, _pendingLight, _resetLight, _moon;
    private bool _canReadLight;
    public float IslandTransmission => _island.Transmission;
    internal float IslandGain { get; private set; } = 1f;

    public override void _EnterTree()
    {
        RenderingServer.FramePostDraw += ReadIslandLight;
        GetTree().NodeAdded += OnNodeAdded;
        GetTree().NodeRemoved += _receivers.Remove;
        if (_station != null) BindIsland(_station);
    }

    public override void _ExitTree()
    {
        RenderingServer.FramePostDraw -= ReadIslandLight;
        GetTree().NodeAdded -= OnNodeAdded;
        GetTree().NodeRemoved -= _receivers.Remove;
        _receivers.Clear();
        Invalidate(false);
        _island.ReleaseOnRenderThread();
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

    internal Snapshot Capture() => new(_near.Capture(), _far.Capture(), _center, _daylight);

    private void ReadIslandLight()
    {
        if (!_pendingLight) return;
        _pendingLight = false;
        _island.Request(_near.Texture.GetRid(), _resetLight, _moon);
    }

    public void Setup(ShaderMaterial sky, ShaderMaterial water)
    {
        ArgumentNullException.ThrowIfNull(sky);
        ArgumentNullException.ThrowIfNull(water);
        if (_sky != null) throw new InvalidOperationException("The sea cloud cache is already bound.");
        var banks = sky.GetShaderParameter("vapor").As<Texture2D>();
        var billows = sky.GetShaderParameter("billows").As<Texture3D>();
        if (banks == null || billows == null)
            throw new InvalidOperationException("Sea and sky require the same cloud density textures.");
        var shader = GD.Load<Shader>(ProjectionShader);
        _sky = sky;
        _canReadLight = RenderingServer.GetRenderingDevice() != null;
        CreateCascade(_near, "NearCloudMap", shader, banks, billows);
        CreateCascade(_far, "CloudMap", shader, banks, billows);
        _receivers.Add(water);
    }

    private void CreateCascade(Cascade cascade, string name, Shader shader, Texture2D banks, Texture3D billows)
    {
        for (int i = 0; i < cascade.Targets.Length; i++)
        {
            var target = new SubViewport { Name = $"{name}{i}", Disable3D = true, UseHdr2D = true,
                Size = new Vector2I(MapSide, MapSide), RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled };
            var pass = new ShaderMaterial { Shader = shader };
            pass.SetShaderParameter("vapor", banks);
            pass.SetShaderParameter("billows", billows);
            pass.SetShaderParameter("shadow_domain_m", cascade.Domain);
            target.AddChild(new ColorRect { Size = target.Size, Material = pass });
            AddChild(target);
            cascade.Targets[i] = target;
            cascade.Projection[i] = pass;
        }
    }

    public void Update(ShaderMaterial water, Vector3 sun, Vector2 weather, float cloudClock, float delta, bool sampleIsland = false) =>
        Update(water, sun, weather, cloudClock, delta, delta, Vector2.Zero, sampleIsland, delta > SampleInterval);

    internal void Update(ShaderMaterial water, Vector3 sun, Vector2 weather, float cloudClock, float delta, float realDelta,
        Vector2 center, bool sampleIsland = false) =>
        Update(water, sun, weather, cloudClock, delta, realDelta, center, sampleIsland, false);

    private void Update(ShaderMaterial water, Vector3 sun, Vector2 weather, float cloudClock, float delta, float realDelta,
        Vector2 center, bool sampleIsland, bool seek)
    {
        if (_sky == null) throw new InvalidOperationException("Bind the sea cloud cache before updating it.");
        ArgumentNullException.ThrowIfNull(water);
        if (delta < 0 || !float.IsFinite(delta)) throw new ArgumentOutOfRangeException(nameof(delta));
        if (realDelta < 0 || !float.IsFinite(realDelta)) throw new ArgumentOutOfRangeException(nameof(realDelta));
        if (!float.IsFinite(cloudClock)) throw new ArgumentOutOfRangeException(nameof(cloudClock));
        if (!sun.IsFinite() || !sun.IsNormalized()) throw new ArgumentException("Expected a unit solar direction.", nameof(sun));
        if (!weather.IsFinite() || weather != weather.Clamp(Vector2.Zero, Vector2.One))
            throw new ArgumentOutOfRangeException(nameof(weather));
        if (!center.IsFinite()) throw new ArgumentOutOfRangeException(nameof(center));
        if (center != _center) Invalidate();
        _center = center;
        _receivers.Add(water);
        UpdateProjection(sun, weather, cloudClock, delta, realDelta, sampleIsland, seek);
    }

    private void UpdateProjection(Vector3 sun, Vector2 weather, float clock, float delta, float realDelta,
        bool sampleIsland, bool seek)
    {
        bool moon = sun.Y < 0f;
        bool daylight = sun.Y > 0f;
        if (moon != _moon || daylight != _daylight) Invalidate(false);
        _daylight = daylight;
        _moon = moon;
        _receivers.Set(Uniform.SolarDirection, sun);
        _receivers.Set(Uniform.Active, _daylight ? 1f : 0f);
        SetIslandSampling((_daylight || sampleIsland) && _canReadLight);
        if (_daylight || _sampleIsland)
        {
            var source = moon ? -sun : sun;
            _realAge += realDelta;
            _sampleAge += delta;
            _near.Age += delta;
            _far.Age += delta;
            bool pausedSeek = delta == 0f && !_lastSun.IsEqualApprox(source);
            bool sunTurn = _lastSun.Dot(source) < MaxSunTurnCosine;
            if (!_valid || seek || pausedSeek || (_realAge >= MinimumFrameInterval && (sunTurn || _sampleAge >= SampleInterval)))
                RefreshMaps(source, weather, clock, !_valid || seek || pausedSeek || sunTurn);
            _island.Advance(delta);
        }
        else _valid = false;
        PublishLight();
    }

    private void PublishLight()
    {
        _receivers.Set(_near.BlendParameter, _near.Blend);
        _receivers.Set(_far.BlendParameter, _far.Blend);
        IslandGain = _daylight ? Mathf.Max(MinimumSolarGain, IslandTransmission)
            : _sampleIsland ? Mathf.Lerp(StormMoonMinimum, 1f, IslandTransmission) : 1f;
        _receivers.Set(Uniform.IslandSolarGain, _daylight ? IslandGain : 1f);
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

    private void RefreshMaps(Vector3 sun, Vector2 weather, float clock, bool reset)
    {
        if (reset) _nearNext = true;
        if (reset || _nearNext || !_daylight)
        {
            Publish(_near, sun, weather, clock, reset);
            _pendingLight = _sampleIsland;
            _resetLight = reset;
        }
        if (_daylight && (reset || !_nearNext)) Publish(_far, sun, weather, clock, reset);
        if (_daylight && !reset) _nearNext = !_nearNext;
        _receivers.Set(Uniform.Center, _center);
        _receivers.Set(Uniform.NearActive, _daylight ? 1f : 0f);
        _lastSun = sun;
        _valid = true;
        _sampleAge = _realAge = 0f;
    }

    private void Publish(Cascade cascade, Vector3 sun, Vector2 weather, float clock, bool reset)
    {
        int previous = cascade.Latest;
        cascade.Latest = 1 - previous;
        cascade.Earlier = reset ? cascade.Latest : previous;
        cascade.Age = reset ? CascadeInterval : 0f;
        var pass = cascade.Projection[cascade.Latest];
        pass.SetShaderParameter(Uniform.ProjectionLight, sun);
        pass.SetShaderParameter(Uniform.Squall, weather.X);
        pass.SetShaderParameter(Uniform.Calm, weather.Y);
        pass.SetShaderParameter(Uniform.Clock, clock);
        pass.SetShaderParameter(Uniform.ProjectionCenter, _center);
        foreach (var parameter in TransportParameters)
            pass.SetShaderParameter(parameter, _sky.GetShaderParameter(parameter));
        cascade.Targets[cascade.Latest].RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        _receivers.Set(cascade.DomainParameter, cascade.Domain);
        _receivers.Set(cascade.EarlierParameter, cascade.Targets[cascade.Earlier].GetTexture());
        _receivers.Set(cascade.LaterParameter, cascade.Texture);
    }
}
