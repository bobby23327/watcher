using Godot;
using System.Collections.Generic;

internal sealed class VoyageChartIndex
{
    private readonly Dictionary<Vector2I, List<VoyageCoastDefinition>> _sectors = new();

    public VoyageChartIndex(IReadOnlyList<VoyageCoastDefinition> coasts)
    {
        foreach (var coast in coasts) Register(coast);
    }

    public void Query(Vector2 position, float radius, HashSet<VoyageCoastDefinition> output)
    {
        output.Clear();
        float radiusSquared = radius * radius;
        var extent = new Vector2(radius, radius);
        Vector2I min = Cell(position - extent), max = Cell(position + extent);
        for (int x = min.X; x <= max.X; x++)
        for (int z = min.Y; z <= max.Y; z++)
        {
            if (!_sectors.TryGetValue(new(x, z), out var coasts)) continue;
            foreach (var coast in coasts)
                if (DistanceSquared(coast, position) <= radiusSquared) output.Add(coast);
        }
    }

    private void Register(VoyageCoastDefinition coast)
    {
        Vector2I min = Cell(coast.CoastalBounds.Position), max = Cell(coast.CoastalBounds.End);
        for (int x = min.X; x <= max.X; x++)
        for (int z = min.Y; z <= max.Y; z++)
        {
            Vector2I key = new(x, z);
            if (!_sectors.TryGetValue(key, out var bucket))
            {
                bucket = new List<VoyageCoastDefinition>();
                _sectors.Add(key, bucket);
            }
            bucket.Add(coast);
        }
    }

    internal static Vector2I Cell(Vector2 global) =>
        new(Mathf.FloorToInt(global.X / VoyageChart.SectorMeters), Mathf.FloorToInt(global.Y / VoyageChart.SectorMeters));

    internal static float Distance(VoyageCoastDefinition coast, Vector2 point) =>
        Mathf.Sqrt(DistanceSquared(coast, point));

    private static float DistanceSquared(VoyageCoastDefinition coast, Vector2 point)
    {
        var bounds = coast.CoastalBounds;
        return point.DistanceSquaredTo(point.Clamp(bounds.Position, bounds.End));
    }
}
