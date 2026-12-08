using Godot;
using System;
using System.Collections.Generic;
using System.IO;

public readonly record struct VoyageBerth(string Id, Vector3 Land, Vector3 Boat, float Yaw)
{
    private const float DockSpawnClearance = 0.12f;
    public Vector3 LandingFeet => Land + Vector3.Up * DockSpawnClearance;
}

internal readonly record struct VoyageBeacon(string Id, string Callsign, string DisplayName, Vector2 Center)
{
    internal static VoyageBeacon ForCoast(VoyageCoastDefinition coast)
    {
        string callsign = string.IsNullOrWhiteSpace(coast.BeaconCallsign)
            ? coast.Id.ToUpperInvariant()
            : coast.BeaconCallsign;
        string displayName = string.IsNullOrWhiteSpace(coast.DisplayName) ? callsign : coast.DisplayName;
        return new(coast.Id, callsign, displayName, coast.Center);
    }
}

public sealed class VoyageChart
{
    public const string ManifestPath = "res://world/voyage/north_reach.tres";
    public const float SectorMeters = 512f;

    // Godot can reuse the native cached manifest between patrols, so its managed instance must outlive them.
    private static readonly object InstalledManifestLock = new();
    private static VoyageChartDefinition _installedManifest;
    private static Dictionary<string, VoyageCoastDepth> _installedShelves;
    private static Dictionary<string, Vector4> _installedHillShapes;

    private readonly VoyageCoastDepth _destinationDepth;
    private readonly bool _isInstalledManifest;
    internal VoyageShelfSectors Shelves { get; } = new();
    internal WorldHydrographyMap Hydrography { get; }
    internal VoyageChartIndex Index { get; }
    internal IReadOnlyList<VoyageCoastDefinition> Coasts { get; }
    internal VoyageBuoyLayout BuoyLayout { get; }
    internal VoyageObstacle[] Obstacles { get; }
    internal string ObstacleRevision { get; }
    internal VoyageObstacleIndex ObstacleIndex { get; }
    public Rect2 Bounds { get; }
    public Vector2[][] Shorelines { get; }
    public IReadOnlyList<VoyageBerth> Berths { get; }
    public VoyageBerth HomeBerth { get; }
    private readonly VoyageBeacon _homeBeacon;
    private readonly VoyageBeacon _destinationBeacon;
    private readonly VoyageBeacon[] _beacons;
    public Rect2 DestinationBedBounds => _destinationDepth.Bounds;

    public static VoyageChart Load() => CreateInstalledChart(KeepInstalledManifest());

    internal static VoyageChart Load(VoyageChartDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (!string.Equals(definition.ResourcePath, ManifestPath, StringComparison.Ordinal))
            throw new InvalidDataException($"Expected the installed voyage chart '{ManifestPath}', found '{definition.ResourcePath}'.");
        return CreateInstalledChart(KeepInstalledManifest(definition));
    }

    private static VoyageChartDefinition KeepInstalledManifest(VoyageChartDefinition prepared = null)
    {
        lock (InstalledManifestLock)
            return _installedManifest ??= prepared ?? ResourceLoader.Load<VoyageChartDefinition>(ManifestPath)
                ?? throw new InvalidDataException($"Cannot load the voyage chart: {ManifestPath}");
    }

    internal static bool TryGetInstalledHillShape(VoyageChartDefinition chart, string coastId, out Vector4 shape)
    {
        lock (InstalledManifestLock)
        {
            if (ReferenceEquals(chart, _installedManifest) && _installedHillShapes != null
                && _installedHillShapes.TryGetValue(coastId, out shape))
                return true;
        }
        shape = default;
        return false;
    }

    internal static void CacheInstalledHillShape(VoyageChartDefinition chart, string coastId, Vector4 shape)
    {
        lock (InstalledManifestLock)
        {
            if (!ReferenceEquals(chart, _installedManifest)) return;
            _installedHillShapes ??= new(StringComparer.Ordinal);
            _installedHillShapes[coastId] = shape;
        }
    }

    private static VoyageChart CreateInstalledChart(VoyageChartDefinition definition)
    {
        if (definition.BuoyLayout == null)
            throw new InvalidDataException($"The voyage chart requires its baked buoy layout: {ManifestPath}");
        if (definition.BuoyLayout.Routes is not { Length: > 0 })
            throw new InvalidDataException($"The voyage chart requires baked buoy routes: {ManifestPath}");
        if (definition.ObstacleLayout == null)
            throw new InvalidDataException($"The voyage chart requires its baked obstacle layout: {ManifestPath}");
        return new(definition, installed: true);
    }

    public VoyageChart(VoyageChartDefinition definition) : this(definition, installed: false) { }

    private VoyageChart(VoyageChartDefinition definition, bool installed)
    {
        ArgumentNullException.ThrowIfNull(definition);
        _isInstalledManifest = installed;
        Bounds = definition.Bounds;
        ValidateBounds(Bounds, "chart");
        Hydrography = definition.Hydrography;
        Hydrography?.Validate(Bounds);
        BuoyLayout = definition.BuoyLayout;
        BuoyLayout?.Validate(Bounds);
        Obstacles = definition.ObstacleLayout?.Resolve(Bounds) ?? [];
        ObstacleRevision = definition.ObstacleLayout?.Revision;
        ObstacleIndex = new(Obstacles);
        Coasts = definition.Coasts;
        var coastById = new Dictionary<string, VoyageCoastDefinition>(StringComparer.Ordinal);
        var shorelines = new List<Vector2[]>();
        var berths = new List<VoyageBerth>();
        var beacons = new List<VoyageBeacon>();
        foreach (var coast in Coasts)
        {
            ValidateCoast(coast, coastById);
            AppendShoreline(shorelines, coast.Shoreline, coast.Center);
            AppendShoreline(shorelines, coast.SecondaryShoreline, coast.Center);
            berths.Add(new(coast.Id, coast.Landing, coast.Mooring, coast.Heading));
            beacons.Add(VoyageBeacon.ForCoast(coast));
        }
        if (definition.HomeId == definition.DestinationId || !coastById.ContainsKey(definition.DestinationId))
            throw new InvalidDataException("The chart requires a separate destination coast.");
        ValidateBuoyDestinations(coastById, definition.HomeId);
        Berths = berths.AsReadOnly();
        int home = berths.FindIndex(berth => berth.Id == definition.HomeId);
        if (home < 0) throw new InvalidDataException("The chart's home berth must exist.");
        HomeBerth = berths[home];
        _homeBeacon = VoyageBeacon.ForCoast(coastById[definition.HomeId]);
        _destinationBeacon = VoyageBeacon.ForCoast(coastById[definition.DestinationId]);
        _beacons = beacons.ToArray();
        Shorelines = shorelines.ToArray();
        _destinationDepth = ConfigureShelves(definition.HomeId, definition.DestinationId);
        Index = new(Coasts);
    }

    public float DestinationDepth(Vector2 globalXz) => _destinationDepth.Sample(globalXz);

    private void ValidateBuoyDestinations(Dictionary<string, VoyageCoastDefinition> coasts, string homeId)
    {
        if (BuoyLayout == null) return;
        foreach (var route in BuoyLayout.Routes)
            if (route.DestinationId == homeId || !coasts.ContainsKey(route.DestinationId))
                throw new InvalidDataException($"Buoy route '{route.Id}' requires a charted destination coast.");
    }

    internal VoyageBeacon BeaconFrom(string lastBerthId) =>
        lastBerthId == HomeBerth.Id ? _destinationBeacon : _homeBeacon;

    internal bool TryGetBeacon(string coastId, out VoyageBeacon beacon)
    {
        foreach (var candidate in _beacons)
        {
            if (string.Equals(candidate.Id, coastId, StringComparison.Ordinal))
            {
                beacon = candidate;
                return true;
            }
        }
        beacon = default;
        return false;
    }

    internal VoyageBeacon NextBeacon(VoyageBeacon current, string lastBerthId, Func<VoyageBeacon, bool> allowed = null)
    {
        int index = Array.IndexOf(_beacons, current);
        if (index < 0) throw new ArgumentException("The receiver target must belong to the chart.", nameof(current));
        for (int step = 1; step <= _beacons.Length; step++)
        {
            var candidate = _beacons[(index + step) % _beacons.Length];
            if (candidate.Id == lastBerthId) continue;
            if (allowed != null && !allowed(candidate)) continue;
            return candidate;
        }
        if (allowed == null || allowed(current)) return current;
        throw new InvalidOperationException("No charted beacon matches the active receiver filter.");
    }

    public Texture2D CreateDestinationDepthTexture() => _destinationDepth.CreateTexture();

    internal float DepthAt(Vector2 globalXz)
    {
        float depth = Shelves.DepthAt(globalXz);
        if (!float.IsFinite(depth) && Hydrography != null) depth = Hydrography.DeepSounding(globalXz);
        return Mathf.Min(depth, -ObstacleIndex.ReefElevationAt(globalXz));
    }

    private VoyageCoastDepth ConfigureShelves(string homeId, string destinationId)
    {
        VoyageCoastDepth destination = null;
        foreach (var coast in Coasts)
        {
            if (coast.Id == homeId) continue;
            VoyageCoastDepth shelf = null;
            if (_isInstalledManifest)
            {
                lock (InstalledManifestLock)
                {
                    if (_installedShelves != null) _installedShelves.TryGetValue(coast.Id, out shelf);
                }
            }
            if (shelf == null)
            {
                shelf = new VoyageCoastDepth(coast);
                if (_isInstalledManifest)
                {
                    lock (InstalledManifestLock)
                    {
                        _installedShelves ??= new(StringComparer.Ordinal);
                        _installedShelves[coast.Id] = shelf;
                    }
                }
            }
            Shelves.Register(shelf);
            if (coast.Id == destinationId) destination = shelf;
        }
        return destination ?? throw new InvalidDataException("The chart requires a destination sounding.");
    }

    internal void ReleaseInstalledSoundingSources()
    {
        if (!_isInstalledManifest) return;
        lock (InstalledManifestLock)
        {
            if (_installedManifest == null) return;
            _installedHillShapes ??= new(StringComparer.Ordinal);
            foreach (var coast in _installedManifest.Coasts)
            {
                if (coast.Id == HomeBerth.Id || coast.Soundings == null || coast.WaterlineGrid == null) continue;
                if (!_installedHillShapes.ContainsKey(coast.Id))
                    _installedHillShapes[coast.Id] = OceanHillCoast.ComputeCoastShape(coast, null);
                // Keep the installed manifest pinned for Godot's resource cache while freeing decoded source rasters.
                coast.Soundings = null;
            }
        }
    }

    private void ValidateCoast(VoyageCoastDefinition coast, Dictionary<string, VoyageCoastDefinition> coastById)
    {
        ArgumentNullException.ThrowIfNull(coast);
        if (string.IsNullOrWhiteSpace(coast.Id) || !coastById.TryAdd(coast.Id, coast))
            throw new InvalidDataException($"Invalid or duplicate voyage ID: '{coast.Id}'.");
        ValidateBounds(coast.CoastalBounds, coast.Id);
        if (!Bounds.Encloses(coast.CoastalBounds) || !coast.CoastalBounds.HasPoint(coast.Center))
            throw new InvalidDataException($"Invalid position or coverage for coast '{coast.Id}'.");
        if (!coast.Landing.IsFinite() || !coast.Mooring.IsFinite() || !float.IsFinite(coast.Heading)
            || !coast.CoastalBounds.HasPoint(Xz(coast.Landing)) || !coast.CoastalBounds.HasPoint(Xz(coast.Mooring)))
            throw new InvalidDataException($"Berth '{coast.Id}' must be finite and within its coast.");
        ValidateScene(coast.CollisionAndTerrain, coast.Id);
        if (coast.Facilities.Length != 0) ValidateScene(coast.Facilities, coast.Id);
        if (coast.Proxy.Length != 0) ValidateScene(coast.Proxy, coast.Id);
        if (coast.VisualLod is not { } profile) return;
        profile.Validate(coast.Id, coast.Proxy);
        ValidateScene(profile.MiddleScene, coast.Id);
    }

    private static void ValidateScene(string path, string id)
    {
        if (!path.StartsWith("res://", StringComparison.Ordinal) ||
            Path.GetExtension(path) is not (".tscn" or ".scn") || !ResourceLoader.Exists(path, "PackedScene"))
            throw new InvalidDataException($"Coast '{id}' has an unavailable scene: '{path}'.");
    }

    private static void AppendShoreline(List<Vector2[]> list, Vector2[] local, Vector2 center)
    {
        if (local.Length == 0) return;
        if (local.Length < 3) throw new InvalidDataException("A shoreline contour requires at least three vertices.");
        var global = new Vector2[local.Length];
        for (int i = 0; i < local.Length; i++)
        {
            if (!local[i].IsFinite()) throw new InvalidDataException("Shoreline coordinates must be finite.");
            global[i] = local[i] + center;
        }
        list.Add(global);
    }

    private static void ValidateBounds(Rect2 bounds, string id)
    {
        if (!bounds.Position.IsFinite() || !bounds.Size.IsFinite() || bounds.Size.X <= 0 || bounds.Size.Y <= 0)
            throw new InvalidDataException($"'{id}' must have finite positive bounds.");
    }

    private static Vector2 Xz(Vector3 position) => new(position.X, position.Z);
}
