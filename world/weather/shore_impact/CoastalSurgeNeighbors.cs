using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

internal static class CoastalSurgeNeighbors
{
    internal static readonly Vector2I Isolated = new(-1, -1);
    private const float MaxGapM = 4.5f;
    private const float CloseGapM = 2.0f;
    private const float CloseFacing = 0.50f, FarFacing = 0.70f;
    private const float MaximumNormalFraction = 0.60f;
    private const float MaximumNormalOffsetM = 1.15f;
    private const float CrossingClearanceM = 0.75f;

    internal static Vector2I[] Build(CoastalImpactCell[] cells)
    {
        ArgumentNullException.ThrowIfNull(cells);
        var links = Enumerable.Repeat(Isolated, cells.Length).ToArray();
        var bins = Enumerable.Range(0, cells.Length).ToLookup(i => Bucket(cells[i].Position));
        for (int i = 0; i < cells.Length; i++)
            if (IsRockFace(cells[i])) links[i] = AdjacentFaces(i, cells, Candidates(Bucket(cells[i].Position), bins).ToArray());
        return links;
    }

    private static Vector2I AdjacentFaces(int root, CoastalImpactCell[] cells, int[] near)
    {
        CoastalImpactCell origin = cells[root];
        Vector2 tangent = new(origin.Outward.Y, -origin.Outward.X);
        int left = -1, right = -1;
        foreach (int i in near.Where(i => i != root && IsRockFace(cells[i]) && SameFace(origin, cells[i]))
            .OrderBy(i => origin.Position.DistanceSquaredTo(cells[i].Position))
            .ThenBy(i => cells[i].Position.X).ThenBy(i => cells[i].Position.Y))
        {
            bool negative = tangent.Dot(cells[i].Position - origin.Position) < 0;
            if ((negative ? left : right) >= 0 || Interrupted(root, i, cells, near)) continue;
            if (negative) left = i; else right = i;
            if (left >= 0 && right >= 0) break;
        }
        // All readers use x < 0 to recognize a disconnected rock.
        return left >= 0 ? new(left, right) : new(right, -1);
    }

    private static bool Interrupted(int first, int last, CoastalImpactCell[] cells, int[] near)
    {
        Vector2 start = cells[first].Position, delta = cells[last].Position - start;
        foreach (int i in near)
        {
            if (i == first || i == last) continue;
            var middle = cells[i];
            // A pier post has its own ring, but the continuous rock bank behind it still receives the front.
            if (middle.Kind == CoastalImpactKind.Pile) continue;
            float t = (middle.Position - start).Dot(delta) / delta.LengthSquared();
            if (t <= 0.0f || t >= 1.0f || middle.Position.DistanceSquaredTo(start + t * delta) > CrossingClearanceM * CrossingClearanceM) continue;
            // A beach, separate reef, or reversing bank breaks the rock face between two aligned tips.
            if (!IsRockFace(middle) || middle.Outward.Dot(cells[first].Outward) < 0 || middle.Outward.Dot(cells[last].Outward) < 0) return true;
        }
        return false;
    }

    private static bool IsRockFace(CoastalImpactCell cell) => cell.Kind == CoastalImpactKind.Rock && !cell.IsletCenter.HasValue;

    private static Vector2I Bucket(Vector2 point) => (Vector2I)(point / MaxGapM).Floor();

    private static IEnumerable<int> Candidates(Vector2I at, ILookup<Vector2I, int> buckets)
    {
        for (int y = -1; y <= 1; y++)
        for (int x = -1; x <= 1; x++)
        foreach (int index in buckets[at + new Vector2I(x, y)]) yield return index;
    }

    private static bool SameFace(CoastalImpactCell a, CoastalImpactCell b)
    {
        Vector2 delta = b.Position - a.Position;
        float lengthSquared = delta.LengthSquared();
        if (lengthSquared <= 0 || lengthSquared > MaxGapM * MaxGapM) return false;
        float length = Mathf.Sqrt(lengthSquared);
        float facing = Mathf.Lerp(CloseFacing, FarFacing, Mathf.SmoothStep(CloseGapM, MaxGapM, length));
        if (a.Outward.Dot(b.Outward) < facing) return false;
        float normalOffset = Mathf.Max(Mathf.Abs(delta.Dot(a.Outward)), Mathf.Abs(delta.Dot(b.Outward)));
        return normalOffset <= Mathf.Min(MaximumNormalOffsetM, MaximumNormalFraction * length);
    }
}
