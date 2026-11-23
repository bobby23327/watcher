using Godot;
using System;
using System.Collections.Generic;

[Tool]
public partial class RootMesh : RefCounted
{
    public const int Ridges = 7;
    public static readonly Color RootBark = new Color(0.199f, 0.149f, 0.098f);
    private SurfaceTool _mesh = new SurfaceTool();
    private bool _hasRoots = false;

    public RootMesh()
    {
        _mesh.Begin(Godot.Mesh.PrimitiveType.Triangles);
    }

    public void AddToe(Vector3[] path, float scale)
    {
        Vector3[] previous = System.Array.Empty<Vector3>();
        for (int i = 0; i < path.Length; i++)
        {
            var tangent = path[Math.Min(i + 1, path.Length - 1)] - path[Math.Max(i - 1, 0)];
            var sideways = tangent.Cross(Vector3.Up).Normalized();
            var t = (float)i / (path.Length - 1);
            var ring = Ring(path[i], sideways, Mathf.Lerp(0.125f, 0.008f, t) * scale);
            if (i > 0) JoinRings(previous, ring);
            previous = ring;
        }
        _hasRoots = true;
    }

    private Vector3[] Ring(Vector3 centre, Vector3 sideways, float radius)
    {
        var ring = new List<Vector3>();
        for (int i = 0; i < Ridges; i++)
        {
            var angle = Mathf.Tau * i / (float)Ridges;
            ring.Add(centre + (sideways * Mathf.Cos(angle) + Vector3.Up * Mathf.Sin(angle) * 0.79f) * radius);
        }
        return ring.ToArray();
    }

    private void JoinRings(Vector3[] a, Vector3[] b)
    {
        for (int i = 0; i < Ridges; i++)
        {
            var j = (i + 1) % Ridges;
            Triangle(a[i], b[i], b[j], i);
            Triangle(a[i], b[j], a[j], i);
        }
    }

    private void Triangle(Vector3 a, Vector3 b, Vector3 c, int side)
    {
        var normal = (c - a).Cross(b - a).Normalized();
        foreach (Vector3 point in new Godot.Collections.Array<Vector3> { a, b, c })
        {
            _mesh.SetUV2(Vector2.Zero);
            _mesh.SetNormal(normal);
            _mesh.SetColor(RootBark.Lightened(0.055f * Mathf.Abs(Mathf.Sin(side * 1.9f))));
            _mesh.AddVertex(point);
        }
    }

    public ArrayMesh Mesh()
    {
        if (!_hasRoots)
            return new ArrayMesh();
        _mesh.Index();
        return _mesh.Commit();
    }
}
