using Godot;
using System;
using System.Collections.Generic;

[Tool]
public partial class SeaCloudShadows : Node, ISerializationListener
{
    public const float DomainMeters = 16384.0f;
    public const float NearDomainMeters = 1024f;
    public const int MapSide = 96;
    public const int FarMapSide = 256;
    public const float FarTexelMeters = DomainMeters / FarMapSide;
    public const float SampleInterval = 0.30f;
    private const float CascadeInterval = 2f * SampleInterval;
    private const float MinimumFrameInterval = 0.05f;
    private const float FarTeleportTexels = 4f;
    private const float MaxSunTurnCosine = 0.9994f;
    private const float NearReferenceHeightMeters = 50f;
    private const float NearReferenceFullLiftDegrees = 5f;
    private const float NearReferenceStartLiftDegrees = 8f;
    private const float DefaultSunCarrierGain = 1f;
    // Keep a representable directional-light carrier for sunlit texels next to a fully shaded island.
    private const float MinimumSolarGain = 1f / 1024f;
    private const float StormMoonMinimum = 0.22f;
    private const float StormProjectionRangeKm = 112f;
    private const float ProjectionPaddingKm = 0.005f;
    private const float RayAxisFloor = 0.00001f;
    private const float HpRainCenterYKm = 1.40f;
    private const float HpRainTopKm = 4.6f;
    private const float HpRainCenterZKm = -2f;
    private static readonly List<SeaCloudShadows> Active = [];
    private static readonly Vector4 EmptyBounds = new(1, 1, 0, 0);
    private static readonly Vector4 OpenBounds = new(float.MinValue, float.MinValue, float.MaxValue, float.MaxValue);
    private const string ProjectionShader = "res://world/weather/sea_cloud_projection.gdshader";
    private static class Uniform
    {
        internal static readonly StringName SolarDirection = "solar_direction";
        internal static readonly StringName WallFront = "cloud_wall_front";
        internal static readonly StringName WallMotion = "cloud_wall_motion";
        internal static readonly StringName WallCarriers = "cloud_wall_light_carriers";
        internal static readonly StringName WallMoon = "cloud_wall_moon_direction";
        internal static readonly StringName WallOpenFill = "cloud_wall_open_fill";
        internal static readonly StringName NeighborCount = "storm_neighbor_count";
        internal static readonly StringName Active = "sea_cloud_active";
        internal static readonly StringName NearActive = "sea_cloud_near_active";
        internal static readonly StringName RainMapActive = "sea_rain_map_active";
        internal static readonly StringName Center = "sea_cloud_center_xz";
        internal static readonly StringName FarCenters = "sea_cloud_far_centers";
        internal static readonly StringName HasFarCenters = "sea_cloud_has_far_centers";
        internal static readonly StringName IslandSolarGain = "island_solar_gain";
        internal static readonly StringName ProjectionLight = "sun_direction";
        internal static readonly StringName ProjectionHeight = "shadow_plane_y_m";
        internal static readonly StringName ProjectionCenter = "shadow_center_xz";
        internal static readonly StringName BackgroundRain = "background_rain_intensity";
        internal static readonly StringName Squall = "squall";
        internal static readonly StringName Calm = "anomaly";
        internal static readonly StringName Clock = "cloud_clock";
        internal static readonly StringName BoundedProjection = "bounded_storm_projection";
        internal static readonly StringName RainProjectionEnabled = "rain_projection_enabled";
        internal static readonly StringName LightBounds = "storm_light_bounds";
        internal static readonly StringName RainBounds = "storm_rain_bounds";
        internal static readonly StringName StormCell = "storm_cell";
        internal static readonly StringName CellAxis = "cell_axis";
        internal static readonly StringName CompactCell = "compact_cell";
        internal static readonly StringName StormEvolution = "storm_evolution";
        internal static readonly StringName RainSlope = "rain_slope";
        internal static readonly StringName HpForward = "hp_forward";
        internal static readonly StringName HpRear = "hp_rear";
        internal static readonly StringName HpHook = "hp_hook";
    }
    public enum SolarCarrierMode { IslandSample, Unoccluded }

    internal readonly record struct CascadeSnapshot(Texture2D Earlier, Texture2D Later, float DomainMeters, float Blend,
        Vector4 EarlierProjection, Vector4 LaterProjection, Vector2 EarlierCenter, Vector2 LaterCenter);
    internal readonly record struct Snapshot(CascadeSnapshot Near, CascadeSnapshot Far, Vector2 CenterXZ, bool Active,
        bool RainMapActive);
    private readonly record struct ProjectionFrame(Vector3 Light, Vector2 Weather, float Clock, Vector2 NearCenter,
        Vector2 FarCenter, float BackgroundRain);
    private readonly record struct LightReadback(Rid Texture, bool Reset, bool Moon, bool Crop);
    private readonly record struct ProjectionCell(Vector4 Location, Vector2 Axis, bool Compact, Vector4 Evolution,
        Vector4 Forward, Vector4 Rear, Vector4 Hook)
    {
        internal Vector2 Center => new(Location.X, Location.Y);
        internal Vector2 Across => new(-Axis.Y, Axis.X);
        internal float Precipitation => Location.Z * Evolution.Z;
        internal Vector2 Tilt(Vector2 slope) => new(slope.Dot(Axis) + 0.55f, slope.Dot(Across) - 0.16f);
    }

    private sealed class Cascade(float domain, int side, string prefix)
    {
        internal readonly SubViewport[] Targets = new SubViewport[2];
        internal readonly ShaderMaterial[] Projection = new ShaderMaterial[2];
        internal readonly Vector4[] Rays = new Vector4[2];
        internal readonly Vector2[] Centers = new Vector2[2];
        internal readonly float Domain = domain;
        internal readonly int Side = side;
        internal readonly StringName EarlierParameter = prefix + "_earlier";
        internal readonly StringName LaterParameter = prefix + "_later";
        internal readonly StringName EarlierProjection = prefix + "_earlier_projection";
        internal readonly StringName LaterProjection = prefix + "_later_projection";
        internal readonly StringName DomainParameter = prefix + "_domain_m";
        internal readonly StringName BlendParameter = prefix + "_blend";
        internal int Latest;
        internal int Earlier;
        internal float Age;
        internal float Blend => Mathf.Min(1f, Age / CascadeInterval);
        internal ViewportTexture Texture => Targets[Latest].GetTexture();
        internal CascadeSnapshot Capture() => new(Targets[Earlier].GetTexture(), Texture, Domain, Blend,
            Rays[Earlier], Rays[Latest], Centers[Earlier], Centers[Latest]);
    }

    private readonly record struct ProjectionTarget(SubViewport View, ShaderMaterial Pass);
    private readonly Cascade _near = new(NearDomainMeters, MapSide, "sea_cloud_near");
    private readonly Cascade _far = new(DomainMeters, FarMapSide, "sea_cloud");
    private readonly Vector4[] _projectionBounds = new Vector4[Weather.MaxEventStorms + 1];
    private readonly Vector4[] _rainBounds = new Vector4[Weather.MaxEventStorms + 1];
    private ProjectionTarget _islandProjection;
    private ShaderMaterial _sky;
    private readonly IslandSunlight _island = new();
    private readonly CloudShadowReceivers _receivers = new();
    private WatchStation _station;
    private VoyageStreaming _voyageCoasts;
    internal static readonly StringName PrecipitationEnabled = "legacy_precipitation_enabled";
    private static readonly StringName[] TransportParameters =
        { "cloud_drift", "cloud_chart_origin_km", "cell_axis", "storm_cell", "storm_evolution", "anvil_slip", "compact_cell", "mammatus_cover", "rain_slope", "pouch_field",
          "mammatus_chart_origin_km", "mammatus_patch_count", "mammatus_patches", "mammatus_feather_km", "hp_forward", "hp_rear", "hp_hook",
          "cloud_wall_front", "cloud_wall_motion", PrecipitationEnabled, RainFieldMaterials.SeaLevel };
    private static readonly StringName[] NeighborParameters =
        ["storm_neighbor_cells", "storm_neighbor_frames", "storm_neighbor_evolution", "storm_neighbor_forward", "storm_neighbor_rear", "storm_neighbor_hook"];
    private const float WallShadowStepKm = 0.0015f;
    private const float WallStrengthStep = 1f / 255f;
    private const float WallCarrierRelativeTolerance = 0.012f;
    private const float WallMoonDirectionCosine = 0.999997f;
    private const float WallFillChange = 0.004f;
    private Vector4 _lastWallFront, _lastWallChart;
    private Vector3 _wallCarriers = Vector3.One, _lastWallMoon;
    private Color _lastWallFill;
    private Vector3 _lastSun;
    private Vector2 _center, _farCenter;
    private float _sampleAge, _realAge;
    private bool _valid, _daylight, _nearNext = true;
    private bool _sampleIsland, _moon, _rainMapActive, _hasFarCenter;
    private bool _precipitationEnabled = true;
    private LightReadback? _pendingLight;
    private bool _canReadLight;
    private SolarCarrierMode _solarCarrier;
    public float IslandTransmission => _island.Transmission;
    internal float IslandGain { get; private set; } = 1f;
    internal float SolarCarrierGain => _daylight && _solarCarrier == SolarCarrierMode.IslandSample ? IslandGain : DefaultSunCarrierGain;

    internal void SetPrecipitationEnabled(bool enabled)
    {
        _precipitationEnabled = enabled;
        if (enabled || !_rainMapActive) return;
        _rainMapActive = false;
        _receivers.Set(Uniform.RainMapActive, 0f);
    }

    [Export]
    public SolarCarrierMode SolarCarrier
    {
        get => _solarCarrier;
        set
        {
            if (!Enum.IsDefined(value)) throw new ArgumentOutOfRangeException(nameof(value));
            _solarCarrier = value;
        }
    }

    internal void SetCloudWall(Vector4 front, Vector4 motion)
    {
        CloudShaderSource.Record(_sky, Uniform.WallFront, front);
        CloudShaderSource.Record(_sky, Uniform.WallMotion, motion);
        if (front.W == 0f && _lastWallFront.W == 0f) return;
        // The receiver field bends with chart position and seed, independently of the billow clock.
        motion.Z = 0f;
        bool sameStrength = front.W == _lastWallFront.W || (front.W is > 0f and < 1f && _lastWallFront.W is > 0f and < 1f &&
            Mathf.Abs(front.W - _lastWallFront.W) < WallStrengthStep);
        if (motion == _lastWallChart && sameStrength && front.X == _lastWallFront.X &&
            front.Y == _lastWallFront.Y && Mathf.Abs(front.Z - _lastWallFront.Z) < WallShadowStepKm) return;
        _lastWallFront = front;
        _lastWallChart = motion;
        _receivers.Set(Uniform.WallFront, front);
        _receivers.Set(Uniform.WallMotion, motion);
    }

    internal Vector3 SetWallCarriers(Vector3 carriers, Vector3 moonDirection)
    {
        // Sample at roughly one percent steps. A light and its compensation always use the same value.
        if (carriers != _wallCarriers)
        {
            var tolerance = _wallCarriers * WallCarrierRelativeTolerance;
            var error = (carriers - _wallCarriers).Abs();
            if (carriers == Vector3.One || error.X > tolerance.X || error.Y > tolerance.Y || error.Z > tolerance.Z)
            {
                _wallCarriers = carriers;
                _receivers.Set(Uniform.WallCarriers, carriers);
            }
        }
        if (_lastWallMoon.Dot(moonDirection) < WallMoonDirectionCosine)
        {
            _lastWallMoon = moonDirection;
            _receivers.Set(Uniform.WallMoon, moonDirection);
        }
        return _wallCarriers;
    }

    internal void SetWallOpenFill(Color openFill)
    {
        float difference = Mathf.Abs(_lastWallFill.R - openFill.R) + Mathf.Abs(_lastWallFill.G - openFill.G)
            + Mathf.Abs(_lastWallFill.B - openFill.B);
        if (difference <= WallFillChange) return;
        _lastWallFill = openFill;
        _receivers.SetLand(Uniform.WallOpenFill, new Vector3(openFill.R, openFill.G, openFill.B));
    }

    internal void ApplySkyDiffuse(Vector3 mean, Vector3 east, Vector3 up, Vector3 south, float strength)
    {
        if (!mean.IsFinite() || !east.IsFinite() || !up.IsFinite() || !south.IsFinite())
            throw new ArgumentException("Expected finite sky irradiance coefficients.");
        if (!float.IsFinite(strength) || strength < 0f || strength > 1f)
            throw new ArgumentOutOfRangeException(nameof(strength));
        _receivers.SetLand("sky_diffuse_l0", mean);
        _receivers.SetLand("sky_diffuse_l1_east", east);
        _receivers.SetLand("sky_diffuse_l1_up", up);
        _receivers.SetLand("sky_diffuse_l1_south", south);
        _receivers.SetLand("sky_diffuse_strength", strength);
    }

    public override void _EnterTree()
    {
        if (!Active.Contains(this)) Active.Add(this);
        ConnectSignals();
        if (_sky != null) _receivers.Add(_sky);
        if (_lastWallFront.W > 0f) RestoreWallReceivers();
        if (_station != null || _voyageCoasts != null)
            new Callable(this, MethodName.RebindLiveReceivers).CallDeferred();
    }

    private void RebindLiveReceivers()
    {
        if (!IsInsideTree()) return;
        if (IsInstanceValid(_station)) BindIsland(_station);
        if (IsInstanceValid(_voyageCoasts) && _voyageCoasts.IsInsideTree()) BindExistingReceivers(_voyageCoasts);
    }

    private void RestoreWallReceivers()
    {
        _receivers.Set(Uniform.WallFront, _lastWallFront);
        _receivers.Set(Uniform.WallMotion, _lastWallChart);
        _receivers.Set(Uniform.WallCarriers, _wallCarriers);
        _receivers.Set(Uniform.WallMoon, _lastWallMoon);
        _receivers.SetLand(Uniform.WallOpenFill, new Vector3(_lastWallFill.R, _lastWallFill.G, _lastWallFill.B));
    }

    public override void _ExitTree()
    {
        Active.Remove(this);
        DisconnectSignals();
        _receivers.Clear();
        Invalidate(false);
        _island.ReleaseOnRenderThread();
    }

    void ISerializationListener.OnBeforeSerialize()
    {
        if (IsInsideTree()) DisconnectSignals();
    }

    void ISerializationListener.OnAfterDeserialize()
    {
        if (IsInsideTree()) ConnectSignals();
    }

    private void ConnectSignals()
    {
        var tree = GetTree();
        NodeSignal.Connect(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw, this, MethodName.ReadIslandLight);
        NodeSignal.Connect(tree, SceneTree.SignalName.NodeAdded, this, MethodName.OnNodeAdded);
        NodeSignal.Connect(tree, SceneTree.SignalName.NodeRemoved, this, MethodName.OnNodeRemoved);
    }

    private void DisconnectSignals()
    {
        var tree = GetTree();
        NodeSignal.Disconnect(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw, this, MethodName.ReadIslandLight);
        NodeSignal.Disconnect(tree, SceneTree.SignalName.NodeAdded, this, MethodName.OnNodeAdded);
        NodeSignal.Disconnect(tree, SceneTree.SignalName.NodeRemoved, this, MethodName.OnNodeRemoved);
    }

    internal void BindCloudReceiver(ShaderMaterial material)
    {
        ArgumentNullException.ThrowIfNull(material);
        _receivers.Add(material);
    }

    internal void UnbindCloudReceiver(ShaderMaterial material) => _receivers.Remove(material);

    internal void BindIsland(WatchStation station)
    {
        ArgumentNullException.ThrowIfNull(station);
        _station = station;
        // The player and launch belong to the visit alongside its station, and boarding reparents the player.
        Node domain = station.GetParent() is IslandVisit visit ? visit : station;
        BindExistingReceivers(domain);
    }

    internal void BindVoyageCoasts(VoyageStreaming coasts)
    {
        ArgumentNullException.ThrowIfNull(coasts);
        if (_voyageCoasts == coasts) return;
        if (_voyageCoasts != null || !IsInsideTree() || !coasts.IsInsideTree() || coasts.GetTree() != GetTree())
            throw new InvalidOperationException("Cloud shadow receivers require one active voyage streamer in the same scene tree.");
        _voyageCoasts = coasts;
        BindExistingReceivers(coasts);
    }

    internal void UnbindVoyageCoasts(VoyageStreaming coasts)
    {
        if (coasts == null || _voyageCoasts != coasts) return;
        _voyageCoasts = null;
        var nodes = coasts.FindChildren("*", "GeometryInstance3D", true, false);
        using var storage = (Godot.Collections.Array)nodes;
        foreach (var node in nodes) _receivers.Remove(node);
    }

    private void BindExistingReceivers(Node root)
    {
        var nodes = root.FindChildren("*", "GeometryInstance3D", true, false);
        using var storage = (Godot.Collections.Array)nodes;
        foreach (GeometryInstance3D geometry in nodes)
            if (geometry.IsNodeReady() && geometry.IsInsideTree() && IsMember(geometry)) _receivers.Bind(geometry);
    }

    private void OnNodeAdded(Node node)
    {
        if (node is GeometryInstance3D geometry && IsMember(geometry))
            new Callable(this, MethodName.BindAddedReceiver).CallDeferred(geometry);
    }

    private void BindAddedReceiver(GeometryInstance3D geometry)
    {
        if (IsInsideTree() && IsInstanceValid(geometry) && geometry.IsInsideTree() && IsMember(geometry))
            _receivers.Bind(geometry);
    }

    internal static void RefreshActiveReceivers(GeometryInstance3D geometry)
    {
        ArgumentNullException.ThrowIfNull(geometry);
        for (int i = 0; i < Active.Count; i++)
        {
            var shadows = Active[i];
            if (IsInstanceValid(shadows) && shadows.IsInsideTree() && shadows.IsMember(geometry))
                shadows.RefreshMaterialReceiver(geometry);
        }
    }

    internal void RefreshMaterialReceiver(GeometryInstance3D geometry)
    {
        _receivers.Remove(geometry);
        BindAddedReceiver(geometry);
    }

    private void OnNodeRemoved(Node node) => _receivers.Remove(node);

    private bool IsMember(Node node)
    {
        for (var parent = node.GetParent(); parent != null; parent = parent.GetParent())
        {
            if (parent is VoyageStreaming) return parent == _voyageCoasts;
            if (parent is WatchStation) return parent == _station;
            if (parent is IslandVisit) return parent == _station?.GetParent();
            if (parent is Viewport) return false;
        }
        return false;
    }

    internal bool CanCapture => _far.Targets[^1] != null;

    internal Snapshot Capture() => new(_near.Capture(), _far.Capture(), _center, _daylight, _rainMapActive);

    internal static Vector2 SnapFarCenter(Vector2 worldXZ) =>
        new(Mathf.Floor(worldXZ.X / FarTexelMeters) * FarTexelMeters,
            Mathf.Floor(worldXZ.Y / FarTexelMeters) * FarTexelMeters);

    internal void Rebase(Vector2 shiftMeters)
    {
        if (shiftMeters == Vector2.Zero) return;
        _center += shiftMeters;
        _farCenter += shiftMeters;
        for (int i = 0; i < 2; i++)
        {
            _near.Centers[i] += shiftMeters;
            _far.Centers[i] += shiftMeters;
        }
        _receivers.Set(Uniform.Center, _center);
        PublishFarCenters();
    }

    private void ReadIslandLight()
    {
        if (_pendingLight is not { } request) return;
        _pendingLight = null;
        _island.Request(request.Texture, request.Reset, request.Moon, request.Crop);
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
        if (_canReadLight) _islandProjection = CreateProjection("IslandCloudProbe", IslandSunlight.CropSide,
            NearDomainMeters * IslandSunlight.CropSide / MapSide, shader, banks, billows);
        _receivers.Add(water);
        _receivers.Add(sky);
    }

    private void CreateCascade(Cascade cascade, string name, Shader shader, Texture2D banks, Texture3D billows)
    {
        for (int i = 0; i < cascade.Targets.Length; i++)
        {
            var target = CreateProjection($"{name}{i}", cascade.Side, cascade.Domain, shader, banks, billows);
            cascade.Targets[i] = target.View;
            cascade.Projection[i] = target.Pass;
        }
    }

    private ProjectionTarget CreateProjection(string name, int side, float domain, Shader shader, Texture2D banks, Texture3D billows)
    {
        var view = new SubViewport { Name = name, Disable3D = true, UseHdr2D = true,
            Size = new Vector2I(side, side), RenderTargetUpdateMode = SubViewport.UpdateMode.Disabled };
        var pass = new ShaderMaterial { Shader = shader };
        pass.SetShaderParameter("vapor", banks);
        pass.SetShaderParameter("billows", billows);
        pass.SetShaderParameter("shadow_domain_m", domain);
        view.AddChild(new ColorRect { Size = view.Size, Material = pass });
        AddChild(view);
        return new(view, pass);
    }

    public void Update(ShaderMaterial water, Vector3 sun, Vector2 weather, float cloudClock, float delta, bool sampleIsland = false) =>
        Update(water, sun, weather, cloudClock, delta, delta, Vector2.Zero, Vector2.Zero, sampleIsland, -sun, 0f, false, delta > SampleInterval, snapFar: false);

    internal void Update(ShaderMaterial water, Vector3 sun, Vector2 weather, float cloudClock, float delta, float realDelta,
        Vector2 center, bool sampleIsland = false) =>
        Update(water, sun, weather, cloudClock, delta, realDelta, center, center, sampleIsland, -sun, 0f, false, false, snapFar: false);

    internal void Update(ShaderMaterial water, Vector3 sun, Vector2 weather, float cloudClock, float delta, float realDelta,
        Vector2 center, bool sampleIsland, Vector3 moonDirection) =>
        Update(water, sun, weather, cloudClock, delta, realDelta, center, center, sampleIsland, moonDirection, 0f, false, false, snapFar: false);

    internal void Update(ShaderMaterial water, Vector3 sun, Vector2 weather, float cloudClock, float delta, float realDelta,
        Vector2 stationCenter, Vector2 observerCenter, bool sampleIsland, Vector3 moonDirection, float backgroundRainIntensity, bool hasRainSources) =>
        Update(water, sun, weather, cloudClock, delta, realDelta, stationCenter, observerCenter, sampleIsland, moonDirection,
            backgroundRainIntensity, hasRainSources, false, snapFar: true);

    private void Update(ShaderMaterial water, Vector3 sun, Vector2 weather, float cloudClock, float delta, float realDelta,
        Vector2 center, Vector2 farTarget, bool sampleIsland, Vector3 moonDirection, float backgroundRainIntensity,
        bool hasRainSources, bool seek, bool snapFar)
    {
        if (_sky == null) throw new InvalidOperationException("Bind the sea cloud cache before updating it.");
        ArgumentNullException.ThrowIfNull(water);
        if (delta < 0 || !float.IsFinite(delta)) throw new ArgumentOutOfRangeException(nameof(delta));
        if (realDelta < 0 || !float.IsFinite(realDelta)) throw new ArgumentOutOfRangeException(nameof(realDelta));
        if (!float.IsFinite(cloudClock)) throw new ArgumentOutOfRangeException(nameof(cloudClock));
        if (!sun.IsFinite() || !sun.IsNormalized()) throw new ArgumentException("Expected a unit solar direction.", nameof(sun));
        if (!moonDirection.IsFinite() || !moonDirection.IsNormalized())
            throw new ArgumentException("Expected a unit lunar direction.", nameof(moonDirection));
        if (!weather.IsFinite() || weather != weather.Clamp(Vector2.Zero, Vector2.One))
            throw new ArgumentOutOfRangeException(nameof(weather));
        if (!center.IsFinite() || !farTarget.IsFinite()) throw new ArgumentOutOfRangeException(nameof(center));
        if (!float.IsFinite(backgroundRainIntensity) || backgroundRainIntensity < 0f || backgroundRainIntensity > 1f)
            throw new ArgumentOutOfRangeException(nameof(backgroundRainIntensity));
        if (center != _center) Invalidate();
        _center = center;
        var nextFar = snapFar ? SnapFarCenter(farTarget) : farTarget;
        bool farTeleport = _hasFarCenter && _valid
            && nextFar.DistanceSquaredTo(_far.Centers[_far.Latest]) > FarTexelMeters * FarTexelMeters * FarTeleportTexels * FarTeleportTexels;
        _farCenter = nextFar;
        _hasFarCenter = true;
        _receivers.Add(water);
        UpdateProjection(sun, moonDirection, weather, cloudClock, delta, realDelta, sampleIsland,
            backgroundRainIntensity, hasRainSources, seek, farTeleport);
    }

    private void UpdateProjection(Vector3 sun, Vector3 moonDirection, Vector2 weather, float clock, float delta, float realDelta,
        bool sampleIsland, float backgroundRainIntensity, bool hasRainSources, bool seek, bool farTeleport)
    {
        bool daylight = sun.Y > 0f;
        bool moon = !daylight && sampleIsland && moonDirection.Y > 0f;
        bool rainActive = _precipitationEnabled && (daylight || hasRainSources)
            && (hasRainSources || backgroundRainIntensity > 0.001f || weather.X > 0.15f);
        if (moon != _moon || daylight != _daylight || (!daylight && rainActive != _rainMapActive)) Invalidate(false);
        _daylight = daylight;
        _moon = moon;
        _rainMapActive = rainActive;
        _receivers.Set(Uniform.SolarDirection, sun);
        _receivers.Set(Uniform.Active, _daylight ? 1f : 0f);
        _receivers.Set(Uniform.RainMapActive, _rainMapActive ? 1f : 0f);
        bool needsIslandProbe = moon || (daylight && SolarCarrier == SolarCarrierMode.IslandSample);
        SetIslandSampling(needsIslandProbe && _canReadLight);
        if (_daylight || _sampleIsland || _rainMapActive)
        {
            var source = _daylight ? sun : _sampleIsland ? moonDirection : Vector3.Down;
            _realAge += realDelta;
            _sampleAge += delta;
            _near.Age += delta;
            _far.Age += delta;
            bool pausedSeek = delta == 0f && !_lastSun.IsEqualApprox(source);
            bool sunTurn = (_daylight || _sampleIsland) && _lastSun.Dot(source) < MaxSunTurnCosine;
            bool periodic = _realAge >= MinimumFrameInterval && (sunTurn || _sampleAge >= SampleInterval);
            if (!_valid || seek || pausedSeek || periodic)
            {
                RefreshMaps(new(source, weather, clock, _center, _farCenter, backgroundRainIntensity),
                    !_valid || seek || pausedSeek || sunTurn);
            }
            else if (farTeleport && (_daylight || _rainMapActive))
            {
                Publish(_far, new(source, weather, clock, _center, _farCenter, backgroundRainIntensity), _farCenter, 0f, reset: false);
                PublishFarCenters();
            }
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
        _receivers.Set(Uniform.IslandSolarGain, SolarCarrierGain);
    }

    private void SetIslandSampling(bool enabled)
    {
        if (enabled == _sampleIsland) return;
        _sampleIsland = enabled;
        Invalidate(false);
    }

    internal void Invalidate(bool keepLight = true)
    {
        _valid = false;
        _pendingLight = null;
        _island.Reset(keepLight);
    }

    internal static float NearPlaneHeight(Vector3 light)
    {
        float fullLift = Mathf.Sin(Mathf.DegToRad(NearReferenceFullLiftDegrees));
        float startLift = Mathf.Sin(Mathf.DegToRad(NearReferenceStartLiftDegrees));
        return NearReferenceHeightMeters * (1f - Mathf.SmoothStep(fullLift, startLift, light.Y));
    }

    private void RefreshMaps(ProjectionFrame frame, bool reset)
    {
        if (reset) _nearNext = true;
        bool updateNear = (_daylight || _sampleIsland) && (reset || _nearNext || !_daylight);
        if (updateNear)
        {
            float height = _daylight ? NearPlaneHeight(frame.Light) : 0f;
            Publish(_near, frame, frame.NearCenter, height, reset);
            if (_sampleIsland) QueueIslandReadback(frame, height > 0f, reset);
        }
        bool updateFar = (_daylight && (reset || !_nearNext))
            || (!_daylight && _rainMapActive && (reset || !_nearNext || !_sampleIsland));
        if (updateFar)
        {
            var farFrame = _daylight ? frame : frame with { Light = Vector3.Down };
            Publish(_far, farFrame, frame.FarCenter, 0f, reset);
        }
        if ((_daylight || (_sampleIsland && _rainMapActive)) && !reset) _nearNext = !_nearNext;
        _receivers.Set(Uniform.Center, _center);
        PublishFarCenters();
        _receivers.Set(Uniform.NearActive, _daylight ? 1f : 0f);
        _lastSun = frame.Light;
        _valid = true;
        _sampleAge = _realAge = 0f;
    }

    private void PublishFarCenters()
    {
        var earlier = _far.Centers[_far.Earlier];
        var later = _far.Centers[_far.Latest];
        _receivers.Set(Uniform.HasFarCenters, true);
        _receivers.Set(Uniform.FarCenters, new Vector4(earlier.X, earlier.Y, later.X, later.Y));
    }

    private void QueueIslandReadback(ProjectionFrame frame, bool lifted, bool reset)
    {
        if (!lifted)
        {
            _pendingLight = new(_near.Texture.GetRid(), reset, _moon, Crop: true);
            return;
        }
        DrawProjection(_islandProjection, frame, frame.NearCenter, 0f);
        _pendingLight = new(_islandProjection.View.GetTexture().GetRid(), reset, _moon, Crop: false);
    }

    private void Publish(Cascade cascade, ProjectionFrame frame, Vector2 center, float height, bool reset)
    {
        int previous = cascade.Latest;
        cascade.Latest = 1 - previous;
        cascade.Earlier = reset ? cascade.Latest : previous;
        cascade.Age = reset ? CascadeInterval : 0f;
        cascade.Rays[cascade.Latest] = new(frame.Light.X, frame.Light.Y, frame.Light.Z, height);
        cascade.Centers[cascade.Latest] = center;
        if (reset) cascade.Centers[cascade.Earlier] = center;
        DrawProjection(new(cascade.Targets[cascade.Latest], cascade.Projection[cascade.Latest]), frame, center, height);
        _receivers.Set(cascade.DomainParameter, cascade.Domain);
        _receivers.Set(cascade.EarlierParameter, cascade.Targets[cascade.Earlier].GetTexture());
        _receivers.Set(cascade.LaterParameter, cascade.Texture);
        _receivers.Set(cascade.EarlierProjection, cascade.Rays[cascade.Earlier]);
        _receivers.Set(cascade.LaterProjection, cascade.Rays[cascade.Latest]);
    }

    private void DrawProjection(ProjectionTarget target, ProjectionFrame frame, Vector2 center, float height)
    {
        target.Pass.SetShaderParameter(Uniform.ProjectionLight, frame.Light);
        target.Pass.SetShaderParameter(Uniform.Squall, frame.Weather.X);
        target.Pass.SetShaderParameter(Uniform.Calm, frame.Weather.Y);
        target.Pass.SetShaderParameter(Uniform.Clock, frame.Clock);
        target.Pass.SetShaderParameter(Uniform.ProjectionCenter, center);
        target.Pass.SetShaderParameter(Uniform.ProjectionHeight, height);
        target.Pass.SetShaderParameter(Uniform.BackgroundRain, frame.BackgroundRain);
        CopyTransport(target.Pass, TransportParameters);
        using var count = _sky.GetShaderParameter(Uniform.NeighborCount);
        target.Pass.SetShaderParameter(Uniform.NeighborCount, count);
        if (count.VariantType == Variant.Type.Int && count.AsInt32() > 0) CopyTransport(target.Pass, NeighborParameters);
        if (_canReadLight) PrepareBounds(target, frame, height, count.AsInt32());
        target.View.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
    }

    private void PrepareBounds(ProjectionTarget target, ProjectionFrame frame, float height, int neighbors)
    {
        bool bounded = target.View.Size.X == FarMapSide;
        var pass = target.Pass;
        Span<ProjectionCell> cells = stackalloc ProjectionCell[Weather.MaxEventStorms + 1];
        int count = ReadCells(pass, cells, neighbors);
        bool rain = frame.BackgroundRain > 0.001f || frame.Weather.X > 0.15f || Parameter<Vector4>(pass, Uniform.WallFront).W > 0f;
        var slope = Parameter<Vector2>(pass, Uniform.RainSlope);
        for (int i = 0; i < count; i++)
        {
            var cell = cells[i];
            rain |= cell.Precipitation > 0.001f;
            if (!bounded) continue;
            _projectionBounds[i] = LightBounds(cell, slope, frame.Light, height * 0.001f);
            _rainBounds[i] = RainBounds(cell, slope);
        }
        pass.SetShaderParameter(Uniform.RainProjectionEnabled, rain && frame.Weather.Y < 1f);
        if (!bounded) return;
        pass.SetShaderParameter(Uniform.BoundedProjection, true);
        pass.SetShaderParameter(Uniform.LightBounds, _projectionBounds);
        pass.SetShaderParameter(Uniform.RainBounds, _rainBounds);
    }

    private static int ReadCells(ShaderMaterial material, Span<ProjectionCell> cells, int neighbors)
    {
        cells[0] = new(Parameter<Vector4>(material, Uniform.StormCell), Parameter<Vector2>(material, Uniform.CellAxis),
            Parameter<bool>(material, Uniform.CompactCell), Parameter<Vector4>(material, Uniform.StormEvolution),
            Parameter<Vector4>(material, Uniform.HpForward), Parameter<Vector4>(material, Uniform.HpRear), Parameter<Vector4>(material, Uniform.HpHook));
        if (neighbors == 0) return 1;
        var locations = Parameter<Vector4[]>(material, NeighborParameters[0]);
        var frames = Parameter<Vector4[]>(material, NeighborParameters[1]);
        var stages = Parameter<Vector4[]>(material, NeighborParameters[2]);
        var forwards = Parameter<Vector4[]>(material, NeighborParameters[3]);
        var rears = Parameter<Vector4[]>(material, NeighborParameters[4]);
        var hooks = Parameter<Vector4[]>(material, NeighborParameters[5]);
        for (int i = 0; i < neighbors; i++)
            cells[i + 1] = new(locations[i], new(frames[i].X, frames[i].Y), forwards[i].Z == 0f, stages[i], forwards[i], rears[i], hooks[i]);
        return neighbors + 1;
    }

    private static T Parameter<[MustBeVariant] T>(ShaderMaterial material, StringName name)
    {
        using var value = material.GetShaderParameter(name);
        if (value.VariantType != Variant.Type.Nil) return value.As<T>();
        using var fallback = RenderingServer.ShaderGetParameterDefault(material.Shader.GetRid(), name);
        return fallback.As<T>();
    }

    private static Vector4 LightBounds(ProjectionCell cell, Vector2 slope, Vector3 light, float height)
    {
        if (cell.Location.Z <= 0.001f || light.Y <= 0f) return EmptyBounds;
        if (!cell.Axis.IsNormalized()) return OpenBounds;
        // Match cell_bounds in supercell.gdshaderinc. The march cannot sample outside this box.
        var low = cell.Compact ? new Vector3(-5.8f, 0.01f, -5.8f) : new Vector3(-31f, 0.12f, -26f);
        var high = cell.Compact ? new Vector3(6f, 6.7f, 5.8f) : new Vector3(38f, 17.8f, 27f);
        var bounds = ProjectBox(cell, low, high, light, height, Math.Max(light.Y, RayAxisFloor));
        if (cell.Compact || cell.Precipitation < 0.001f) return bounds;
        // The HP chord uses a sheared ellipsoid, clipped to nonzero rain between sea level and 4.6 km.
        var tilt = cell.Tilt(slope);
        var first = tilt * HpRainCenterYKm;
        var last = tilt * (HpRainCenterYKm - HpRainTopKm);
        var rainLow = first.Min(last) + new Vector2(-22f, HpRainCenterZKm - 19f);
        var rainHigh = first.Max(last) + new Vector2(22f, HpRainCenterZKm + 19f);
        var rain = ProjectBox(cell, new(rainLow.X, 0f, rainLow.Y), new(rainHigh.X, HpRainTopKm, rainHigh.Y), light, height, light.Y);
        return Union(bounds, rain);
    }

    private static Vector4 ProjectBox(ProjectionCell cell, Vector3 low, Vector3 high, Vector3 light, float height, float slope)
    {
        float start = Math.Max(0f, (low.Y - height) / slope);
        float end = Math.Min(StormProjectionRangeKm, (high.Y - height) / slope);
        if (end < start) return EmptyBounds;
        var a = new Vector2(light.X, light.Z) * start;
        var b = new Vector2(light.X, light.Z) * end;
        var bounds = WorldBox(cell, new(low.X, low.Z), new(high.X, high.Z));
        var min = new Vector2(bounds.X, bounds.Y) - a.Max(b);
        var max = new Vector2(bounds.Z, bounds.W) - a.Min(b);
        return Box(min, max);
    }

    private static Vector4 RainBounds(ProjectionCell cell, Vector2 slope)
    {
        if (cell.Precipitation <= 0.001f) return EmptyBounds;
        if (cell.Compact)
        {
            var center = cell.Center + slope * 1.2f;
            var radius = Vector2.One * CloudWind.ShowerEdgeKm;
            return Box(center - radius, center + radius);
        }
        if (!cell.Axis.IsNormalized()) return OpenBounds;
        var tilt = cell.Tilt(slope) * HpRainCenterYKm;
        return Union(LobeBounds(cell, cell.Forward, tilt), Union(LobeBounds(cell, cell.Rear, tilt), LobeBounds(cell, cell.Hook, tilt)));
    }

    private static Vector4 LobeBounds(ProjectionCell cell, Vector4 lobe, Vector2 tilt)
    {
        var center = new Vector2(lobe.X, lobe.Y) + tilt;
        var radius = new Vector2(Math.Abs(lobe.Z), Math.Abs(lobe.W));
        return WorldBox(cell, center - radius, center + radius);
    }

    private static Vector4 WorldBox(ProjectionCell cell, Vector2 low, Vector2 high)
    {
        float inverse = 1f / cell.Axis.LengthSquared();
        var mid = (low + high) * 0.5f;
        var radius = (high - low) * 0.5f;
        var center = cell.Center + (cell.Axis * mid.X + cell.Across * mid.Y) * inverse;
        var extent = (cell.Axis.Abs() * radius.X + cell.Across.Abs() * radius.Y) * inverse;
        return Box(center - extent, center + extent);
    }

    private static Vector4 Box(Vector2 low, Vector2 high) => new(low.X - ProjectionPaddingKm, low.Y - ProjectionPaddingKm,
        high.X + ProjectionPaddingKm, high.Y + ProjectionPaddingKm);

    private static Vector4 Union(Vector4 a, Vector4 b)
    {
        if (a == EmptyBounds) return b;
        if (b == EmptyBounds) return a;
        return new(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Max(a.Z, b.Z), Math.Max(a.W, b.W));
    }

    private void CopyTransport(ShaderMaterial target, StringName[] parameters)
    {
        foreach (var parameter in parameters)
        {
            using var value = _sky.GetShaderParameter(parameter);
            target.SetShaderParameter(parameter, value);
        }
    }
}
