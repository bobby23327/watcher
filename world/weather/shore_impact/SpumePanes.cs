using Godot;
using System;
using System.Collections.Generic;

internal static class SpumePanes
{
    private const int Capacity = 16;

    internal static void Bind(ShaderMaterial material, Vector3[] faces)
    {
        var panels = new Dictionary<Vector4, Vector2>();
        for (int i = 0; i < faces.Length; i += 3)
            CollectTriangle(faces.AsSpan(i, 3), panels);
        if (panels.Count == 0 || panels.Count > Capacity)
            throw new ArgumentException("Lantern glazing requires one to sixteen vertical panes.", nameof(faces));
        var edges = new Vector4[Capacity];
        var heights = new Vector2[Capacity];
        var bounds = new Vector3(0, float.PositiveInfinity, float.NegativeInfinity);
        int at = 0;
        foreach (var (edge, height) in panels)
        {
            edges[at] = edge;
            heights[at++] = height;
            bounds.X = Mathf.Max(bounds.X, Mathf.Max(new Vector2(edge.X, edge.Y).Length(), new Vector2(edge.Z, edge.W).Length()));
            bounds.Y = Mathf.Min(bounds.Y, height.X);
            bounds.Z = Mathf.Max(bounds.Z, height.Y);
        }
        material.SetShaderParameter("pane_count", at);
        material.SetShaderParameter("pane_edges", edges);
        material.SetShaderParameter("pane_limits", heights);
        material.SetShaderParameter("glazing_bounds", bounds);
    }

    private static void CollectTriangle(ReadOnlySpan<Vector3> triangle, Dictionary<Vector4, Vector2> panels)
    {
        var start = new Vector2(triangle[0].X, triangle[0].Z);
        var end = start;
        var limits = new Vector2(triangle[0].Y, triangle[0].Y);
        foreach (var point in triangle)
        {
            var corner = new Vector2(point.X, point.Z);
            if (corner != start && corner != end && end != start)
                throw new ArgumentException("Lantern glazing requires vertical rectangular panels.", nameof(triangle));
            if (corner != start) end = corner;
            limits = new(Mathf.Min(limits.X, point.Y), Mathf.Max(limits.Y, point.Y));
        }
        if (end == start || limits.X >= limits.Y)
            throw new ArgumentException("Glazing panels require positive width and height.", nameof(triangle));
        if (end.X < start.X || (end.X == start.X && end.Y < start.Y)) (end, start) = (start, end);
        var key = new Vector4(start.X, start.Y, end.X, end.Y);
        panels[key] = panels.TryGetValue(key, out var old)
            ? new(Mathf.Min(limits.X, old.X), Mathf.Max(limits.Y, old.Y)) : limits;
    }
}
