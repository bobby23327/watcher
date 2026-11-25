using Godot;
using System;
using System.Collections.Generic;

internal enum CoastalImpactKind { Beach = 0, Rock = 1, Pile = 2 }

internal readonly record struct CoastalImpactCell(Vector2 Position, Vector2 Outward, CoastalImpactKind Kind, Vector2? IsletCenter = null);

internal static class CoastalImpactCells
{
    public const int FieldSide = 256;
    public const float HalfExtentMeters = FieldSide * CoastalBathymetry.CellM / 2;
    private const float WetOffsetMeters = 0.42f;
    private const float MinimumCliffGradient = 0.65f;
    private const float CliffProbeInlandMeters = CoastalBathymetry.CellM * 0.5f;
    private const float MinimumRockFraction = 0.5f;
    private const float EmitterSpacingMeters = 3.2f;
    private const float MaximumPileSpanMeters = 1.65f;
    private const float MeshWeldMeters = 0.002f;
    private const float FaceProbeMeters = 0.008f;
    private static readonly Vector2 HalfExtent = Vector2.One * HalfExtentMeters;
    private static readonly Vector2 SurveyOrigin = Vector2.One * (CoastalBathymetry.CellM * 0.5f) - HalfExtent;
    private readonly record struct Edge(Vector2 A, Vector2 B);

    public static CoastalImpactCell[] Build(CoastalBathymetry bed, float rise, IReadOnlyList<(Vector2 A, Vector2 B)> edges)
    {
        ArgumentNullException.ThrowIfNull(bed);
        ArgumentNullException.ThrowIfNull(edges);
        if (!float.IsFinite(rise) || rise < 0 || rise > Ocean.MaxOffshoreRiseM)
            throw new ArgumentOutOfRangeException(nameof(rise));
        var contours = ConnectedContours(edges);
        var candidates = new List<CoastalImpactCell>();
        foreach (var contour in contours) AddContour(candidates, contour, bed, rise);
        AddTerrain(candidates, bed, rise);
        return SpaceEmitters(candidates);
    }

    private static void AddTerrain(List<CoastalImpactCell> candidates, CoastalBathymetry bed, float rise)
    {
        var previousRow = new float[FieldSide];
        var islets = new CoastalIslets(bed, rise);
        for (int z = 0; z < FieldSide; z++)
        {
            float left = 0;
            for (int x = 0; x < FieldSide; x++)
            {
                Vector2 point = SurveyOrigin + new Vector2(x, z) * CoastalBathymetry.CellM;
                float depth = bed.SampleWaterColumn(point, rise).X;
                if (x > 0) AddCrossing(candidates, bed, rise, islets, point, Vector2.Left, depth, left);
                if (z > 0) AddCrossing(candidates, bed, rise, islets, point, Vector2.Up, depth, previousRow[x]);
                left = previousRow[x] = depth;
            }
        }
    }

    private static void AddCrossing(List<CoastalImpactCell> cells, CoastalBathymetry bed, float rise, CoastalIslets islets,
        Vector2 point, Vector2 axis, float depth, float neighbor)
    {
        if ((depth > 0) == (neighbor > 0)) return;
        Vector2 zero = point + axis * (CoastalBathymetry.CellM * depth / (depth - neighbor));
        Vector2 gradient = bed.DepthGradient(zero, rise);
        Vector2 outward = gradient.IsZeroApprox() ? (depth > 0 ? -axis : axis) : gradient.Normalized();
        var kind = TerrainKind(bed, zero, outward, gradient.LengthSquared());
        var dry = depth > 0 ? point + axis * CoastalBathymetry.CellM : point;
        var center = kind == CoastalImpactKind.Rock ? islets.CenterAt(dry) : null;
        AddWet(cells, bed, rise, zero + outward * WetOffsetMeters, outward, kind, center);
    }

    private static CoastalImpactKind TerrainKind(CoastalBathymetry bed, Vector2 contact, Vector2 outward, float slopeSquared)
    {
        if (slopeSquared < MinimumCliffGradient * MinimumCliffGradient) return CoastalImpactKind.Beach;
        // The seaward toe of a vertical cliff can sample sand. Its absorbing face lies just inland of the crossing.
        float rockFraction = (bed.Sample(contact).Y + bed.Sample(contact - outward * CliffProbeInlandMeters).Y) * 0.5f;
        return rockFraction >= MinimumRockFraction ? CoastalImpactKind.Rock : CoastalImpactKind.Beach;
    }

    private static List<List<Edge>> ConnectedContours(IReadOnlyList<(Vector2 A, Vector2 B)> segments)
    {
        var adjacent = new Dictionary<Vector2, List<int>>();
        for (int i = 0; i < segments.Count; i++)
        {
            var (a, b) = segments[i];
            if (!a.IsFinite() || !b.IsFinite() || a == b)
                throw new ArgumentException("Each waterline segment requires two distinct finite endpoints.", nameof(segments));
            Link(adjacent, a, i);
            Link(adjacent, b, i);
        }
        var visited = new bool[segments.Count];
        var contours = new List<List<Edge>>();
        for (int i = 0; i < segments.Count; i++)
            if (!visited[i]) contours.Add(TraceContour(i, adjacent, segments, visited));
        return contours;
    }

    // A cut interpolated from opposite ends of a shared mesh edge can differ by several float ULPs.
    private static Vector2 Weld(Vector2 v) => v.Snapped(Vector2.One * MeshWeldMeters);

    private static void Link(Dictionary<Vector2, List<int>> adjacent, Vector2 p, int index)
    {
        Vector2 key = Weld(p);
        if (!adjacent.TryGetValue(key, out var neighbors)) adjacent.Add(key, neighbors = []);
        neighbors.Add(index);
    }

    private static List<Edge> TraceContour(int first, Dictionary<Vector2, List<int>> adjacent,
        IReadOnlyList<(Vector2 A, Vector2 B)> segments, bool[] visited)
    {
        var contour = new List<Edge>();
        var queue = new Queue<int>();
        queue.Enqueue(first);
        visited[first] = true;
        while (queue.TryDequeue(out int i))
        {
            var (a, b) = segments[i];
            contour.Add(new Edge(a, b));
            Visit(adjacent[Weld(a)], queue, visited);
            Visit(adjacent[Weld(b)], queue, visited);
        }
        return contour;
    }

    private static void Visit(List<int> neighbors, Queue<int> queue, bool[] visited)
    {
        foreach (int i in neighbors)
        {
            if (visited[i]) continue;
            visited[i] = true;
            queue.Enqueue(i);
        }
    }

    private static void AddContour(List<CoastalImpactCell> cells, List<Edge> contour, CoastalBathymetry bed, float rise)
    {
        Vector2 low = contour[0].A, high = low;
        var odd = new HashSet<Vector2>();
        foreach (var (a, b) in contour)
        {
            low = low.Min(a).Min(b);
            high = high.Max(a).Max(b);
            if (!odd.Add(Weld(a))) odd.Remove(Weld(a));
            if (!odd.Add(Weld(b))) odd.Remove(Weld(b));
        }
        bool closed = odd.Count == 0;
        if (high.X < -HalfExtentMeters || low.X >= HalfExtentMeters ||
            high.Y < -HalfExtentMeters || low.Y >= HalfExtentMeters) return;
        if (closed && (high - low).Length() <= MaximumPileSpanMeters)
        {
            // One point represents the whole wraparound event, even when a post straddles four texels.
            AddWet(cells, bed, rise, (low + high) * 0.5f, Vector2.Right, CoastalImpactKind.Pile);
            return;
        }
        foreach (var edge in contour) AddBarrierFace(cells, bed, rise, edge, contour, closed);
    }

    private static bool IsInside(Vector2 p, List<Edge> contour)
    {
        bool inside = false;
        foreach (var (a, b) in contour)
        {
            if ((a.Y > p.Y) == (b.Y > p.Y)) continue;
            if (p.X < Mathf.Lerp(a.X, b.X, (p.Y - a.Y) / (b.Y - a.Y))) inside = !inside;
        }
        return inside;
    }

    private static void AddBarrierFace(List<CoastalImpactCell> cells, CoastalBathymetry bed, float rise, Edge edge,
        List<Edge> contour, bool closed)
    {
        Vector2 delta = edge.B - edge.A;
        float enter = 0, leave = 1;
        if (!Clip(edge.A.X, delta.X, ref enter, ref leave) || !Clip(edge.A.Y, delta.Y, ref enter, ref leave)) return;
        Vector2 a = edge.A.Lerp(edge.B, enter), b = edge.A.Lerp(edge.B, leave);
        Vector2 outward = delta.Normalized().Orthogonal();
        if (closed && IsInside((a + b) * 0.5f + outward * FaceProbeMeters, contour)) outward = -outward;
        int count = Math.Max(1, Mathf.CeilToInt(a.DistanceTo(b) / CoastalBathymetry.CellM));
        for (int i = 0; i < count; i++)
        {
            var contact = a.Lerp(b, (i + 0.5f) / count);
            AddWet(cells, bed, rise, contact + outward * WetOffsetMeters, outward, CoastalImpactKind.Rock);
            if (!closed) AddWet(cells, bed, rise, contact - outward * WetOffsetMeters, -outward, CoastalImpactKind.Rock);
        }
    }

    private static bool Clip(float start, float delta, ref float enter, ref float leave)
    {
        if (delta == 0) return Mathf.Abs(start) < HalfExtentMeters;
        float a = (-HalfExtentMeters - start) / delta, b = (HalfExtentMeters - start) / delta;
        enter = Mathf.Max(enter, Mathf.Min(a, b));
        leave = Mathf.Min(leave, Mathf.Max(a, b));
        return enter < leave;
    }

    private static void AddWet(List<CoastalImpactCell> cells, CoastalBathymetry bed, float rise,
        Vector2 p, Vector2 outward, CoastalImpactKind kind, Vector2? islet = null)
    {
        if (p.X < -HalfExtentMeters || p.Y < -HalfExtentMeters || p.X >= HalfExtentMeters || p.Y >= HalfExtentMeters) return;
        if (bed.SampleWaterColumn(p, rise).X > 0) cells.Add(new(p, outward, kind, islet));
    }

    private static CoastalImpactCell[] SpaceEmitters(List<CoastalImpactCell> proposals)
    {
        proposals.Sort((a, b) =>
        {
            int kind = b.Kind.CompareTo(a.Kind);
            if (kind != 0) return kind;
            if (a.Position != b.Position) return a.Position < b.Position ? -1 : 1;
            if (a.Outward == b.Outward) return 0;
            return a.Outward < b.Outward ? -1 : 1;
        });
        var occupied = new HashSet<Vector2I>();
        var islets = new HashSet<Vector2>();
        var buckets = new Dictionary<Vector2I, List<CoastalImpactCell>>();
        var cells = new List<CoastalImpactCell>();
        foreach (var cell in proposals)
        {
            var texel = (Vector2I)(cell.Position + HalfExtent).Floor();
            var bucket = (Vector2I)(cell.Position / EmitterSpacingMeters).Floor();
            if (occupied.Contains(texel) || IsCrowded(cell, bucket, buckets)) continue;
            if (cell.IsletCenter is Vector2 center && !islets.Add(center)) continue;
            occupied.Add(texel);
            if (!buckets.TryGetValue(bucket, out var neighbors)) buckets.Add(bucket, neighbors = []);
            neighbors.Add(cell);
            cells.Add(cell);
        }
        return cells.ToArray();
    }

    private static bool IsCrowded(CoastalImpactCell cell, Vector2I bucket, Dictionary<Vector2I, List<CoastalImpactCell>> buckets)
    {
        if (cell.Kind == CoastalImpactKind.Pile) return false;
        for (int z = -1; z <= 1; z++)
        for (int x = -1; x <= 1; x++)
        {
            if (!buckets.TryGetValue(bucket + new Vector2I(x, z), out var neighbors)) continue;
            foreach (var other in neighbors)
                if (other.Outward.Dot(cell.Outward) >= 0 &&
                    other.Position.DistanceSquaredTo(cell.Position) < EmitterSpacingMeters * EmitterSpacingMeters) return true;
        }
        return false;
    }
}
