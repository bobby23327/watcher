#if TOOLS
using Godot;
using System.Collections.Generic;

internal static class IslandHlodClustering
{
    private const float FarGridMeters = 0.62f;
    private const float MidGridMeters = 0.18f;
    private const float DegenerateAreaSquared = 1e-16f;

    internal static (IslandHlodVertex[] Vertices, int[] Indices) Candidate(IslandHlodVertex[] source, int[] indices, IslandHlodTier tier)
    {
        float step = tier == IslandHlodTier.Far ? FarGridMeters : MidGridMeters;
        var positions = new IslandHlodVertex[source.Length];
        var grid = Vector3.One * step;
        // Use the same island-local grid on each side of a source section boundary.
        for (int index = 0; index < source.Length; index++)
            positions[index] = source[index] with { Position = source[index].Position.Snapped(grid) };
        var used = new HashSet<(Vector3, Vector3, Vector3)>();
        var triangles = new List<int>(indices.Length);
        for (int start = 0; start < indices.Length; start += 3)
        {
            var a = positions[indices[start]].Position;
            var b = positions[indices[start + 1]].Position;
            var c = positions[indices[start + 2]].Position;
            if ((b - a).Cross(c - a).LengthSquared() <= DegenerateAreaSquared || !used.Add(FaceKey(a, b, c))) continue;
            triangles.Add(indices[start]);
            triangles.Add(indices[start + 1]);
            triangles.Add(indices[start + 2]);
        }
        return (positions, triangles.ToArray());
    }

    private static (Vector3, Vector3, Vector3) FaceKey(Vector3 a, Vector3 b, Vector3 c)
    {
        if (Compare(a, b) > 0) (a, b) = (b, a);
        if (Compare(b, c) > 0) (b, c) = (c, b);
        if (Compare(a, b) > 0) (a, b) = (b, a);
        return (a, b, c);
    }

    private static int Compare(Vector3 a, Vector3 b) => (a.X, a.Y, a.Z).CompareTo((b.X, b.Y, b.Z));
}
#endif
