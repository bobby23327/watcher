using Godot;
using System;
using System.Collections.Generic;

internal readonly record struct StructureFinish(Color Tint, float Metal, float Coating);

internal static class StructureFinishes
{
    internal static readonly StructureFinish Concrete = new(new(0.205f, 0.208f, 0.183f), 0f, 0f);
    internal static readonly StructureFinish Formwork = new(new(0.155f, 0.167f, 0.157f), 0f, 0f);
    internal static readonly StructureFinish Aggregate = new(new(0.276f, 0.248f, 0.201f), 0f, 0f);
    internal static readonly StructureFinish Steel = new(new(0.077f, 0.100f, 0.097f), 0.55f, 0.35f);
    internal static readonly StructureFinish Beam = new(new(0.112f, 0.108f, 0.088f), 0.46f, 0.42f);
    internal static readonly StructureFinish Zinc = new(new(0.231f, 0.257f, 0.233f), 0.62f, 0.42f);
    internal static readonly StructureFinish Iron = new(new(0.086f, 0.066f, 0.052f), 0.72f, 0.64f);
    internal static readonly StructureFinish Rust = new(new(0.222f, 0.100f, 0.056f), 0.35f, 0.64f);
    internal static readonly StructureFinish Primer = new(new(0.237f, 0.120f, 0.075f), 0.44f, 0.5f);
    internal static readonly StructureFinish Enamel = new(new(0.364f, 0.375f, 0.332f), 0.25f, 0.35f);
    internal static readonly StructureFinish Insignia = new(new(0.495f, 0.417f, 0.188f), 0.2f, 0.9f);
    internal static readonly StructureFinish White = new(new(0.64f, 0.63f, 0.51f), 0.07f, 0.9f);
    internal static readonly StructureFinish Black = new(new(0.021f, 0.031f, 0.032f), 0.42f, 0.35f);
    internal static readonly StructureFinish Glazing = new(new(0.045f, 0.074f, 0.079f), 0.65f, 0.9f);
    internal static readonly StructureFinish Bronze = new(new(0.254f, 0.198f, 0.100f), 0.66f, 0.68f);
}

internal sealed class StructureMesh
{
    private readonly List<Vector3> _vertices = [];
    private readonly List<Vector3> _normals = [];
    private readonly List<Color> _colors = [];
    private readonly List<Vector2> _finishes = [];
    private readonly List<int> _indices = [];

    internal int TriangleCount => _indices.Count / 3;

    internal StructureRoof.Cover RainCover()
    {
        Aabb bounds = new(_vertices[0], Vector3.Zero);
        foreach (Vector3 vertex in _vertices) bounds = bounds.Expand(vertex);
        return new(_vertices.ToArray(), _indices.ToArray(), bounds);
    }

    internal ArrayMesh Commit(Material material)
    {
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = _vertices.ToArray();
        arrays[(int)Mesh.ArrayType.Normal] = _normals.ToArray();
        arrays[(int)Mesh.ArrayType.Color] = _colors.ToArray();
        arrays[(int)Mesh.ArrayType.TexUV2] = _finishes.ToArray();
        arrays[(int)Mesh.ArrayType.Index] = _indices.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        mesh.SurfaceSetMaterial(0, material);
        return mesh;
    }

    internal void Face(ReadOnlySpan<Vector3> points, Vector3 outward, StructureFinish finish)
    {
        Vector3 normal = (points[1] - points[0]).Cross(points[2] - points[0]).Normalized();
        bool clockwise = normal.Dot(outward) < 0f;
        int first = _vertices.Count;
        for (int i = 0; i < points.Length; i++)
            Vertex(points[i], clockwise ? -normal : normal, finish);
        for (int i = 1; i < points.Length - 1; i++)
            Triangle(first, first + i, first + i + 1, clockwise);
    }

    internal void SmoothQuad(ReadOnlySpan<Vector3> points, Vector3 firstNormal, Vector3 secondNormal,
        StructureFinish finish)
    {
        bool clockwise = (points[1] - points[0]).Cross(points[2] - points[0]).Dot(firstNormal) < 0f;
        int first = _vertices.Count;
        Vertex(points[0], firstNormal, finish);
        Vertex(points[1], secondNormal, finish);
        Vertex(points[2], secondNormal, finish);
        Vertex(points[3], firstNormal, finish);
        Triangle(first, first + 1, first + 2, clockwise);
        Triangle(first, first + 2, first + 3, clockwise);
    }

    private void Vertex(Vector3 position, Vector3 normal, StructureFinish finish)
    {
        _vertices.Add(position);
        _normals.Add(normal);
        _colors.Add(finish.Tint);
        _finishes.Add(new Vector2(finish.Metal, finish.Coating));
    }

    private void Triangle(int a, int b, int c, bool clockwise)
    {
        _indices.Add(a);
        _indices.Add(clockwise ? b : c);
        _indices.Add(clockwise ? c : b);
    }
}
