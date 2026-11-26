using Godot;
using System;

internal sealed class BoatChartGeometry
{
    internal readonly record struct Shoreline(Vector2[] Closed, Rect2 Bounds);
    internal Shoreline[] Shores { get; }
    internal Vector2[] Berths { get; }

    internal BoatChartGeometry(Vector2[][] shorelines, Vector2[] berths)
    {
        ArgumentNullException.ThrowIfNull(shorelines);
        ArgumentNullException.ThrowIfNull(berths);
        Shores = Array.ConvertAll(shorelines, PrepareShoreline);
        Berths = Array.ConvertAll(berths, Finite);
    }

    private static Shoreline PrepareShoreline(Vector2[] points)
    {
        ArgumentNullException.ThrowIfNull(points);
        bool alreadyClosed = points.Length > 1 && points[0] == points[^1];
        if (points.Length - (alreadyClosed ? 1 : 0) < 3)
            throw new ArgumentException("A chart shoreline needs at least three points.", nameof(points));
        var bounds = new Rect2(Finite(points[0]), Vector2.Zero);
        var closed = new Vector2[points.Length + (alreadyClosed ? 0 : 1)];
        for (int i = 0; i < points.Length; i++)
        {
            closed[i] = Finite(points[i]);
            bounds = bounds.Expand(closed[i]);
        }
        closed[^1] = closed[0];
        if (!bounds.HasArea())
            throw new ArgumentException("A chart shoreline needs a nonzero bounding area.", nameof(points));
        return new Shoreline(closed, bounds);
    }

    private static Vector2 Finite(Vector2 point) =>
        point.IsFinite() ? point : throw new ArgumentOutOfRangeException(nameof(point));
}
