#if TOOLS
using Godot;

internal static class ObstacleBakeGeometry
{
    internal static Vector2[] Outline(VoyageObstacle obstacle)
    {
        var half = obstacle.HalfSize;
        return [obstacle.ToChart(-half), obstacle.ToChart(new(half.X, -half.Y)),
            obstacle.ToChart(half), obstacle.ToChart(new(-half.X, half.Y))];
    }

    internal static Vector2[] Outline(Rect2 area) =>
        [area.Position, new(area.End.X, area.Position.Y), area.End, new(area.Position.X, area.End.Y)];

    internal static float DistanceSquared(Vector2[] outline, Vector2 start, Vector2 end)
    {
        if (Geometry2D.IsPointInPolygon(start, outline) || Geometry2D.IsPointInPolygon(end, outline)) return 0f;
        float nearest = float.PositiveInfinity;
        for (int i = 0; i < outline.Length; i++)
            nearest = Mathf.Min(nearest, SegmentDistanceSquared(start, end, outline[i], outline[(i + 1) % outline.Length]));
        return nearest;
    }

    internal static float DistanceSquared(Vector2[] first, Vector2[] second)
    {
        if (Geometry2D.IsPointInPolygon(first[0], second)) return 0f;
        float nearest = float.PositiveInfinity;
        for (int i = 0; i < second.Length; i++)
            nearest = Mathf.Min(nearest, DistanceSquared(first, second[i], second[(i + 1) % second.Length]));
        return nearest;
    }

    private static float SegmentDistanceSquared(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
    {
        var first = b - a;
        var second = d - c;
        float cross = first.Cross(second);
        if (cross != 0f)
        {
            float t = (c - a).Cross(second) / cross;
            float u = (c - a).Cross(first) / cross;
            if (t is >= 0f and <= 1f && u is >= 0f and <= 1f) return 0f;
        }
        return Mathf.Min(Mathf.Min(BuoyBakeWater.DistanceSquared(a, c, d), BuoyBakeWater.DistanceSquared(b, c, d)),
            Mathf.Min(BuoyBakeWater.DistanceSquared(c, a, b), BuoyBakeWater.DistanceSquared(d, a, b)));
    }
}
#endif
