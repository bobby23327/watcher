using Godot;
using System;
using System.Collections.Generic;

internal sealed class WaveBarrierSegments
{
    public static WaveBarrierSegments Empty { get; } = new([]);
    private const float BucketWidthM = 4f;
    private readonly Dictionary<Vector2I, List<Edge>> _buckets = [];

    internal readonly record struct Contact(float Fraction, Vector2 Normal);
    private readonly record struct Edge(Vector2 Start, Vector2 Tangent, Vector2 Normal);

    public WaveBarrierSegments(IReadOnlyList<(Vector2 A, Vector2 B)> segments)
    {
        ArgumentNullException.ThrowIfNull(segments);
        foreach (var (a, b) in segments)
        {
            if (!a.IsFinite() || !b.IsFinite() || a == b)
                throw new ArgumentException("Waterline segments must join two distinct finite points.", nameof(segments));
            var tangent = b - a;
            Index(new(a, tangent, tangent.Orthogonal().Normalized()), Cell(a), Cell(b));
        }
    }

    private static Vector2I Cell(Vector2 point) => (Vector2I)(point / BucketWidthM).Floor();

    private void Index(Edge edge, Vector2I start, Vector2I end)
    {
        var low = start.Min(end);
        var high = start.Max(end);
        for (int z = low.Y; z <= high.Y; z++)
        for (int x = low.X; x <= high.X; x++)
        {
            var cell = new Vector2I(x, z);
            if (!_buckets.TryGetValue(cell, out var edges))
                _buckets.Add(cell, edges = []);
            edges.Add(edge);
        }
    }

    public bool TryHit(Vector2 start, Vector2 end, out Contact nearest)
    {
        nearest = new Contact(float.PositiveInfinity, Vector2.Zero);
        var low = Cell(start.Min(end));
        var high = Cell(start.Max(end));
        var movement = end - start;
        for (int z = low.Y; z <= high.Y; z++)
        for (int x = low.X; x <= high.X; x++)
        {
            if (!_buckets.TryGetValue(new Vector2I(x, z), out var edges)) continue;
            foreach (var edge in edges)
                Intersect(start, movement, edge, ref nearest);
        }
        return float.IsFinite(nearest.Fraction);
    }

    private static void Intersect(Vector2 start, Vector2 movement, Edge edge, ref Contact nearest)
    {
        float area = movement.Cross(edge.Tangent);
        if (area == 0) return;
        var offset = edge.Start - start;
        float fraction = offset.Cross(edge.Tangent) / area;
        float onEdge = offset.Cross(movement) / area;
        if (fraction < 0 || fraction > 1 || fraction >= nearest.Fraction || onEdge < 0 || onEdge > 1)
            return;
        var facing = movement.Dot(edge.Normal) > 0 ? -edge.Normal : edge.Normal;
        nearest = new Contact(fraction, facing);
    }
}
