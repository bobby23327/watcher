using Godot;
using System;

[Tool]
public partial class SeaCloudShadows : Node, ISerializationListener
{
    public const float DomainMeters = 8192.0f;
    public const float NearDomainMeters = 1024f;
    public const int MapSide = 96;
    public const float SampleInterval = 0.30f;
    private const float CascadeInterval = 2f * SampleInterval;
    private const float MinimumFrameInterval = 0.05f;
    private const float MaxSunTurnCosine = 0.9994f;
    private const float NearReferenceHeightMeters = 50f;
    private const float NearReferenceFullLiftDegrees = 5f;
    private const float NearReferenceStartLiftDegrees = 8f;
    private const float DefaultSunCarrierGain = 1f;
    // Keep a representable directional-light carrier for sunlit texels next to a fully shaded island.
    private const float MinimumSolarGain = 1f / 1024f;
    private const float StormMoonMinimum = 0.22f;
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
        internal static readonly StringName Center = "sea_cloud_center_xz";
        internal static readonly StringName IslandSolarGain = "island_solar_gain";
        internal static readonly StringName ProjectionLight = "sun_direction";
        internal static readonly StringName ProjectionHeight = "shadow_plane_y_m";
        internal static readonly StringName ProjectionCenter = "shadow_center_xz";
        internal static readonly StringName Squall = "squall";
        internal static readonly StringName Calm = "anomaly";
        internal static readonly StringName Clock = "cloud_clock";
    }
    public enum SolarCarrierMode { IslandSample, Unoccluded }

    internal readonly record struct CascadeSnapshot(Texture2D Earlier, Texture2D Later, float DomainMeters, float Blend,
        Vector4 EarlierProjection, Vector4 LaterProjection);
    internal readonly record struct Snapshot(CascadeSnapshot Near, CascadeSnapshot Far, Vector2 CenterXZ, bool Active);
    private readonly record struct ProjectionFrame(Vector3 Light, Vector2 Weather, float Clock, Vector2 Center);
    private readonly record struct LightReadback(Rid Texture, bool Reset, bool Moon, bool Crop);

    private sealed class Cascade(float domain, string prefix)
    {
        internal readonly SubViewport[] Targets = new SubViewport[2];
        internal readonly ShaderMaterial[] Projection = new ShaderMaterial[2];
        internal readonly Vector4[] Rays = new Vector4[2];
        internal readonly float Domain = domain;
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
        internal CascadeSnapshot Capture() => new(Targets[Earlier].GetTexture(), Texture, Domain, Blend, Rays[Earlier], Rays[Latest]);
    }

    private readonly record struct ProjectionTarget(SubViewport View, ShaderMaterial Pass);
    private readonly Cascade _near = new(NearDomainMeters, "sea_cloud_near");
    private readonly Cascade _far = new(DomainMeters, "sea_cloud");
    private ProjectionTarget _islandProjection;
    private ShaderMaterial _sky;
    private readonly IslandSunlight _island = new();
    private readonly CloudShadowReceivers _receivers = new();
    private WatchStation _station;
    private VoyageStreaming _voyageCoasts;
    private static readonly StringName[] TransportParameters =
        { "cloud_drift", "cell_axis", "storm_cell", "storm_evolution", "anvil_slip", "compact_cell", "mammatus_cover", "rain_slope", "pouch_field",
          "mammatus_chart_origin_km", "mammatus_patch_count", "mammatus_patches", "mammatus_feather_km", "hp_forward", "hp_rear", "hp_hook" };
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
    private Vector2 _center;
    private float _sampleAge, _realAge;
    private bool _valid, _daylight, _nearNext = true;
    private bool _sampleIsland, _moon;
    private LightReadback? _pendingLight;
    private bool _canReadLight;
    private SolarCarrierMode _solarCarrier;
    public float IslandTransmission => _island.Transmission;
    internal float IslandGain { get; private set; } = 1f;
    internal float SolarCarrierGain => _daylight && _solarCarrier == SolarCarrierMode.IslandSample ? IslandGain : DefaultSunCarrierGain;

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

    internal Snapshot Capture() => new(_near.Capture(), _far.Capture(), _center, _daylight);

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
            var target = CreateProjection($"{name}{i}", MapSide, cascade.Domain, shader, banks, billows);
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
        Update(water, sun, weather, cloudClock, delta, delta, Vector2.Zero, sampleIsland, -sun, delta > SampleInterval);

    internal void Update(ShaderMaterial water, Vector3 sun, Vector2 weather, float cloudClock, float delta, float realDelta,
        Vector2 center, bool sampleIsland = false) =>
        Update(water, sun, weather, cloudClock, delta, realDelta, center, sampleIsland, -sun, false);

    internal void Update(ShaderMaterial water, Vector3 sun, Vector2 weather, float cloudClock, float delta, float realDelta,
        Vector2 center, bool sampleIsland, Vector3 moonDirection) =>
        Update(water, sun, weather, cloudClock, delta, realDelta, center, sampleIsland, moonDirection, false);

    private void Update(ShaderMaterial water, Vector3 sun, Vector2 weather, float cloudClock, float delta, float realDelta,
        Vector2 center, bool sampleIsland, Vector3 moonDirection, bool seek)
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
        if (!center.IsFinite()) throw new ArgumentOutOfRangeException(nameof(center));
        if (center != _center) Invalidate();
        _center = center;
        _receivers.Add(water);
        UpdateProjection(sun, moonDirection, weather, cloudClock, delta, realDelta, sampleIsland, seek);
    }

    private void UpdateProjection(Vector3 sun, Vector3 moonDirection, Vector2 weather, float clock, float delta, float realDelta,
        bool sampleIsland, bool seek)
    {
        bool daylight = sun.Y > 0f;
        bool moon = !daylight && sampleIsland && moonDirection.Y > 0f;
        if (moon != _moon || daylight != _daylight) Invalidate(false);
        _daylight = daylight;
        _moon = moon;
        _receivers.Set(Uniform.SolarDirection, sun);
        _receivers.Set(Uniform.Active, _daylight ? 1f : 0f);
        bool needsIslandProbe = moon || (daylight && SolarCarrier == SolarCarrierMode.IslandSample);
        SetIslandSampling(needsIslandProbe && _canReadLight);
        if (_daylight || _sampleIsland)
        {
            var source = moon ? moonDirection : sun;
            _realAge += realDelta;
            _sampleAge += delta;
            _near.Age += delta;
            _far.Age += delta;
            bool pausedSeek = delta == 0f && !_lastSun.IsEqualApprox(source);
            bool sunTurn = _lastSun.Dot(source) < MaxSunTurnCosine;
            if (!_valid || seek || pausedSeek || (_realAge >= MinimumFrameInterval && (sunTurn || _sampleAge >= SampleInterval)))
                RefreshMaps(new(source, weather, clock, _center), !_valid || seek || pausedSeek || sunTurn);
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
        if (reset || _nearNext || !_daylight)
        {
            float height = _daylight ? NearPlaneHeight(frame.Light) : 0f;
            Publish(_near, frame, height, reset);
            if (_sampleIsland) QueueIslandReadback(frame, height > 0f, reset);
        }
        if (_daylight && (reset || !_nearNext)) Publish(_far, frame, 0f, reset);
        if (_daylight && !reset) _nearNext = !_nearNext;
        _receivers.Set(Uniform.Center, _center);
        _receivers.Set(Uniform.NearActive, _daylight ? 1f : 0f);
        _lastSun = frame.Light;
        _valid = true;
        _sampleAge = _realAge = 0f;
    }

    private void QueueIslandReadback(ProjectionFrame frame, bool lifted, bool reset)
    {
        if (!lifted)
        {
            _pendingLight = new(_near.Texture.GetRid(), reset, _moon, Crop: true);
            return;
        }
        DrawProjection(_islandProjection, frame, 0f);
        _pendingLight = new(_islandProjection.View.GetTexture().GetRid(), reset, _moon, Crop: false);
    }

    private void Publish(Cascade cascade, ProjectionFrame frame, float height, bool reset)
    {
        int previous = cascade.Latest;
        cascade.Latest = 1 - previous;
        cascade.Earlier = reset ? cascade.Latest : previous;
        cascade.Age = reset ? CascadeInterval : 0f;
        cascade.Rays[cascade.Latest] = new(frame.Light.X, frame.Light.Y, frame.Light.Z, height);
        DrawProjection(new(cascade.Targets[cascade.Latest], cascade.Projection[cascade.Latest]), frame, height);
        _receivers.Set(cascade.DomainParameter, cascade.Domain);
        _receivers.Set(cascade.EarlierParameter, cascade.Targets[cascade.Earlier].GetTexture());
        _receivers.Set(cascade.LaterParameter, cascade.Texture);
        _receivers.Set(cascade.EarlierProjection, cascade.Rays[cascade.Earlier]);
        _receivers.Set(cascade.LaterProjection, cascade.Rays[cascade.Latest]);
    }

    private void DrawProjection(ProjectionTarget target, ProjectionFrame frame, float height)
    {
        target.Pass.SetShaderParameter(Uniform.ProjectionLight, frame.Light);
        target.Pass.SetShaderParameter(Uniform.Squall, frame.Weather.X);
        target.Pass.SetShaderParameter(Uniform.Calm, frame.Weather.Y);
        target.Pass.SetShaderParameter(Uniform.Clock, frame.Clock);
        target.Pass.SetShaderParameter(Uniform.ProjectionCenter, frame.Center);
        target.Pass.SetShaderParameter(Uniform.ProjectionHeight, height);
        CopyTransport(target.Pass, TransportParameters);
        using var count = _sky.GetShaderParameter(Uniform.NeighborCount);
        target.Pass.SetShaderParameter(Uniform.NeighborCount, count);
        if (count.VariantType == Variant.Type.Int && count.AsInt32() > 0) CopyTransport(target.Pass, NeighborParameters);
        target.View.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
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
