using Godot;
using System;
using System.Collections.Generic;

internal sealed class WaveBarrierSlice
{
    private const int VerticesPerFace = 3;
    private readonly Lazy<Vertex[]> _survey;

    private readonly record struct Vertex(Vector2 Xz, float Elevation, float RiseWeight)
    {
        public float Freeboard(float rise) => Elevation - rise * RiseWeight;
    }

    public WaveBarrierSlice(Vector3[] triangles, Transform3D pose, CoastalBathymetry bed)
    {
        if (triangles.Length % VerticesPerFace != 0)
            throw new ArgumentException("A barrier mesh must supply whole triangles.", nameof(triangles));
        // A worker can survey a new pose once. Tide-only changes reuse its immutable vertices and rise weights.
        _survey = new Lazy<Vertex[]>(() => SurveyVertices(triangles, pose, bed));
    }

    private static Vertex[] SurveyVertices(Vector3[] local, Transform3D pose, CoastalBathymetry bed)
    {
        var vertices = new Vertex[local.Length];
        for (int i = 0; i < local.Length; ++i)
        {
            Vector3 point = pose * local[i];
            if (!point.IsFinite()) throw new InvalidOperationException("Wave barrier vertices must be finite.");
            var xz = new Vector2(point.X, point.Z);
            vertices[i] = new Vertex(xz, point.Y, bed.OffshoreRiseAt(xz, 1f));
        }
        return vertices;
    }

    public static IReadOnlyList<(Vector2 A, Vector2 B)> WaterlineAt(WaveBarrierSlice[] slices, float rise, float tide = 0)
    {
        RequireWaterLevel(rise, tide);
        var segments = new List<(Vector2 A, Vector2 B)>();
        foreach (var slice in slices) slice.AppendWaterline(rise, segments, tide);
        return segments;
    }

    internal static void RequireWaterLevel(float rise, float tide = 0)
    {
        if (!float.IsFinite(rise) || rise < 0 || rise > Ocean.MaxOffshoreRiseM)
            throw new ArgumentOutOfRangeException(nameof(rise));
        if (!float.IsFinite(tide)) throw new ArgumentOutOfRangeException(nameof(tide));
    }

    internal void AppendWaterline(float rise, List<(Vector2 A, Vector2 B)> segments, float tide = 0)
    {
        var vertices = _survey.Value;
        for (int i = 0; i < vertices.Length; i += VerticesPerFace)
            CutFace(vertices[i], vertices[i + 1], vertices[i + 2], rise, segments, tide);
    }

    internal bool TryRogueBarrier(float rise, float tide, Vector2 focus, Vector2 heading, out RogueBarrier barrier, out float distance)
    {
        var edges = new List<(Vector2 A, Vector2 B)>();
        var vertices = _survey.Value;
        for (int i = 0; i < vertices.Length; i += VerticesPerFace)
            CutFace(vertices[i], vertices[i + 1], vertices[i + 2], rise, edges, tide);
        barrier = default;
        distance = float.PositiveInfinity;
        if (edges.Count == 0) return false;
        float along = float.NegativeInfinity, left = float.PositiveInfinity, right = float.NegativeInfinity;
        foreach (var (a, b) in edges)
        {
            along = Mathf.Max(along, Mathf.Max(heading.Dot(a), heading.Dot(b)));
            left = Mathf.Min(left, Mathf.Min(heading.Cross(a), heading.Cross(b)));
            right = Mathf.Max(right, Mathf.Max(heading.Cross(a), heading.Cross(b)));
            distance = Mathf.Min(distance, Geometry2D.GetClosestPointToSegment(focus, a, b).DistanceSquaredTo(focus));
        }
        float top = float.NegativeInfinity;
        foreach (var vertex in vertices) top = Mathf.Max(top, vertex.Freeboard(rise) - tide);
        barrier = new(new Vector4(along, left, right, top), heading);
        return true;
    }

    private static void CutFace(Vertex a, Vertex b, Vertex c, float rise, List<(Vector2 A, Vector2 B)> segments, float tide = 0)
    {
        float ha = a.Freeboard(rise) - tide, hb = b.Freeboard(rise) - tide, hc = c.Freeboard(rise) - tide;
        if ((ha > 0) == (hb > 0) && (hb > 0) == (hc > 0)) return;
        // Keeping vertices on the plane on one side makes neighbouring faces agree at exact crossings.
        if ((ha > 0) == (hb > 0)) AddCrossing(c.Xz, a.Xz, b.Xz, hc, ha, hb, segments);
        else if ((hb > 0) == (hc > 0)) AddCrossing(a.Xz, b.Xz, c.Xz, ha, hb, hc, segments);
        else AddCrossing(b.Xz, c.Xz, a.Xz, hb, hc, ha, segments);
    }

    private static void AddCrossing(Vector2 tip, Vector2 left, Vector2 right, float tipHeight,
        float leftHeight, float rightHeight, List<(Vector2 A, Vector2 B)> segments)
    {
        Vector2 a = tip.Lerp(left, tipHeight / (tipHeight - leftHeight));
        Vector2 b = tip.Lerp(right, tipHeight / (tipHeight - rightHeight));
        if (a != b) segments.Add((a, b));
    }
}
