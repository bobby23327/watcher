using Godot;
using System.Collections.Generic;
using System.Linq;

internal static class CoastalSurgeNeighbors
{
    internal static readonly Vector2I Isolated = new(-1, -1);
    private const float SegmentMeters = 7.5f;
    private const float MinimumFacing = 0.85f;
    private const float MaximumNormalOffset = 0.38f;

    internal static Vector2I[] Build(CoastalImpactCell[] cells)
    {
        var links = Enumerable.Repeat(Isolated, cells.Length).ToArray();
        var rocks = Enumerable.Range(0, cells.Length)
            .Where(i => cells[i].Kind == CoastalImpactKind.Rock && !cells[i].IsletCenter.HasValue)
            .OrderBy(i => cells[i].Position.X).ThenBy(i => cells[i].Position.Y).ToArray();
        var buckets = rocks.ToLookup(i => Bucket(cells[i].Position));
        foreach (int root in rocks)
        {
            if (links[root] != Isolated) continue;
            var near = Candidates(Bucket(cells[root].Position), buckets)
                .Where(i => i != root && links[i] == Isolated && SameFace(cells[root], cells[i]))
                .OrderBy(i => cells[root].Position.DistanceSquaredTo(cells[i].Position)).ToArray();
            if (near.Length == 0) continue;
            int a = near[0], b = near.Skip(1).FirstOrDefault(i => SameFace(cells[a], cells[i]), -1);
            links[root] = new(a, b);
            links[a] = new(root, b);
            if (b >= 0) links[b] = new(root, a);
        }
        return links;
    }

    private static Vector2I Bucket(Vector2 point) => (Vector2I)(point / SegmentMeters).Floor();

    private static IEnumerable<int> Candidates(Vector2I at, ILookup<Vector2I, int> buckets)
    {
        for (int y = -1; y <= 1; y++)
        for (int x = -1; x <= 1; x++)
        foreach (int index in buckets[at + new Vector2I(x, y)]) yield return index;
    }

    private static bool SameFace(CoastalImpactCell a, CoastalImpactCell b)
    {
        var delta = b.Position - a.Position;
        if (delta.LengthSquared() > SegmentMeters * SegmentMeters || a.Outward.Dot(b.Outward) < MinimumFacing) return false;
        var direction = delta.Normalized();
        return Mathf.Max(Mathf.Abs(direction.Dot(a.Outward)), Mathf.Abs(direction.Dot(b.Outward))) < MaximumNormalOffset;
    }
}
