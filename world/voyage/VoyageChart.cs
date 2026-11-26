using Godot;
using System;
using System.Collections.Generic;
using System.IO;

public readonly record struct VoyageBerth(string Id, Vector3 Land, Vector3 Boat, float Yaw);

public sealed class VoyageChart
{
    public const string ManifestPath = "res://world/voyage/north_reach.tres";
    public const float SectorMeters = 512f;

    private readonly VoyageCoastDepth _destinationDepth;
    private readonly Dictionary<string, VoyageCoastDepth> _shelves = new(StringComparer.Ordinal);
    internal VoyageChartIndex Index { get; }
    internal IReadOnlyList<VoyageCoastDefinition> Coasts { get; }
    public Rect2 Bounds { get; }
    public Vector2[][] Shorelines { get; }
    public IReadOnlyList<VoyageBerth> Berths { get; }
    public VoyageBerth HomeBerth { get; }
    public Rect2 DestinationBedBounds => _destinationDepth.Bounds;

    public static VoyageChart Load() => new(ResourceLoader.Load<VoyageChartDefinition>(ManifestPath)
        ?? throw new InvalidDataException($"Cannot load the voyage chart: {ManifestPath}"));

    public VoyageChart(VoyageChartDefinition definition)
    {
        ArgumentNullException.ThrowIfNull(definition);
        Bounds = definition.Bounds;
        ValidateBounds(Bounds, "chart");
        Coasts = definition.Coasts;
        var coastById = new Dictionary<string, VoyageCoastDefinition>(StringComparer.Ordinal);
        var shorelines = new List<Vector2[]>();
        var berths = new List<VoyageBerth>();
        foreach (var coast in Coasts)
        {
            ValidateCoast(coast, coastById);
            AppendShoreline(shorelines, coast.Shoreline, coast.Center);
            AppendShoreline(shorelines, coast.SecondaryShoreline, coast.Center);
            berths.Add(new(coast.Id, coast.Landing, coast.Mooring, coast.Heading));
        }
        if (definition.HomeId == definition.DestinationId || !coastById.ContainsKey(definition.DestinationId))
            throw new InvalidDataException("The chart requires a separate destination coast.");
        Berths = berths.AsReadOnly();
        int home = berths.FindIndex(berth => berth.Id == definition.HomeId);
        if (home < 0) throw new InvalidDataException("The chart's home berth must exist.");
        HomeBerth = berths[home];
        Shorelines = shorelines.ToArray();
        ConfigureShelves(definition.HomeId);
        _destinationDepth = _shelves[definition.DestinationId];
        Index = new(Coasts);
    }

    public float DestinationDepth(Vector2 globalXz) => _destinationDepth.Sample(globalXz);
    public Texture2D CreateDestinationDepthTexture() => _destinationDepth.CreateTexture();

    internal float DepthAt(Vector2 globalXz)
    {
        if (_shelves.Count == 1) return DestinationDepth(globalXz);
        foreach (var shelf in _shelves.Values)
        {
            float depth = shelf.Sample(globalXz);
            if (float.IsFinite(depth)) return depth;
        }
        return float.PositiveInfinity;
    }

    internal VoyageCoastDepth NearestShelf(Vector2 globalXz)
    {
        if (_shelves.Count == 1) return _destinationDepth;
        var nearest = _destinationDepth;
        float best = float.PositiveInfinity;
        foreach (var shelf in _shelves.Values)
        {
            var extent = shelf.Bounds;
            float distance = globalXz.DistanceSquaredTo(globalXz.Clamp(extent.Position, extent.End));
            if (distance >= best) continue;
            best = distance;
            nearest = shelf;
        }
        return nearest;
    }

    private void ConfigureShelves(string homeId)
    {
        foreach (var coast in Coasts)
        {
            if (coast.Id == homeId) continue;
            var shelf = new VoyageCoastDepth(coast);
            foreach (var existing in _shelves.Values)
                if (existing.Bounds.Intersects(shelf.Bounds))
                    throw new InvalidDataException($"Surveyed shelf '{coast.Id}' overlaps another voyage shelf.");
            _shelves.Add(coast.Id, shelf);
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
    }

    private static void ValidateScene(string path, string id)
    {
        if (!path.StartsWith("res://", StringComparison.Ordinal) ||
            !path.EndsWith(".tscn", StringComparison.Ordinal) || !ResourceLoader.Exists(path, "PackedScene"))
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
