using Godot;
using System;
using System.Collections.Generic;

internal readonly record struct DetailFace(Vector3 A, Vector3 B, Vector3 C)
{
    public Vector3 Normal => (C - A).Cross(B - A).Normalized();
    public Vector3 Centre => (A + B + C) / 3;
    public float Area => (C - A).Cross(B - A).Length() * 0.5f;

    public Vector3 Sample(Random random)
    {
        float u = random.NextSingle(), v = random.NextSingle();
        if (u + v > 1) (u, v) = (1 - u, 1 - v);
        return A + (B - A) * u + (C - A) * v;
    }

    // A half-open interval gives a vertex shared by two edges a single crossing.
    public bool Section(Vector3 axis, float level, out Vector3 first, out Vector3 last)
    {
        Span<Vector3> hits = stackalloc Vector3[3];
        int count = 0;
        Intersect(A, B, axis, level, hits, ref count);
        Intersect(B, C, axis, level, hits, ref count);
        Intersect(C, A, axis, level, hits, ref count);
        first = count > 0 ? hits[0] : default;
        last = count == 2 ? hits[1] : first;
        return count == 2 && first.DistanceSquaredTo(last) > 0.00000001f;
    }

    private static void Intersect(Vector3 a, Vector3 b, Vector3 axis, float level, Span<Vector3> hits, ref int count)
    {
        float lo = axis.Dot(a), hi = axis.Dot(b);
        if ((lo <= level) != (hi <= level))
            hits[count++] = a.Lerp(b, (level - lo) / (hi - lo));
    }
}

internal sealed class DetailSurface
{
    private readonly List<Vector3> _points = new();
    private readonly List<Vector3> _normals = new();
    private readonly List<Color> _colors = new();
    public bool Empty => _points.Count == 0;

    public void Triangle(Vector3 a, Vector3 b, Vector3 c, Color ca, Color cb, Color cc, Vector3 outside)
    {
        var normal = (c - a).Cross(b - a);
        if (normal.LengthSquared() < 1e-14f) return;
        if (normal.Dot(outside) < 0)
        {
            (c, b) = (b, c);
            (cc, cb) = (cb, cc);
            normal = -normal;
        }
        normal = normal.Normalized();
        _points.Add(a); _points.Add(b); _points.Add(c);
        _normals.Add(normal); _normals.Add(normal); _normals.Add(normal);
        _colors.Add(ca); _colors.Add(cb); _colors.Add(cc);
    }

    public void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Color ca, Color cb, Color cc, Color cd, Vector3 outside)
    {
        Triangle(a, b, c, ca, cb, cc, outside);
        Triangle(a, c, d, ca, cc, cd, outside);
    }

    public ArrayMesh Build()
    {
        if (Empty) throw new InvalidOperationException("Cannot build an empty detail surface.");
        using var data = new Godot.Collections.Array();
        data.Resize((int)Mesh.ArrayType.Max);
        data[(int)Mesh.ArrayType.Vertex] = _points.ToArray();
        data[(int)Mesh.ArrayType.Normal] = _normals.ToArray();
        data[(int)Mesh.ArrayType.Color] = _colors.ToArray();
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, data);
        return mesh;
    }
}
