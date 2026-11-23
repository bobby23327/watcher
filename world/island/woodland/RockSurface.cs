using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

public sealed class RockSurface
{
    public const float CellWidth = 2.0f;
    public const float MinCapUp = 0.7f;
    public const float EdgeTolerance = 1e-05f;
    public List<Vector3> Vertices = new();
    private Dictionary<Vector2I, List<int>> _buckets = new();

    public RockSurface(ConcavePolygonShape3D collision)
    {
        if (collision == null)
            throw new InvalidOperationException("Woodland requires the basalt collision surface.");
        var faces = collision.Data;
        if (!(faces.Length >= 3 && faces.Length % 3 == 0))
            throw new InvalidOperationException("Rock collision must contain triangles.");
        for (int start = 0; start < faces.Length; start += 3)
        {
            var a = faces[start];
            var b = faces[start + 1];
            var c = faces[start + 2];
            if ((c - a).Cross(b - a).Normalized().Y > MinCapUp)
            {
                AddCap(a, b, c);
            }
        }
        if (Vertices.Count == 0)
            throw new InvalidOperationException("Basalt collision contains no upward-facing caps.");
    }

    private void AddCap(Vector3 a, Vector3 b, Vector3 c)
    {
        var start = Vertices.Count;
        Vertices.AddRange(new Vector3[] { a, b, c });
        var lo = Cell(new Vector2(Mathf.Min(a.X, Mathf.Min(b.X, c.X)), Mathf.Min(a.Z, Mathf.Min(b.Z, c.Z))));
        var hi = Cell(new Vector2(Mathf.Max(a.X, Mathf.Max(b.X, c.X)), Mathf.Max(a.Z, Mathf.Max(b.Z, c.Z))));
        for (int x = lo.X; x < hi.X + 1; x++)
        {
            for (int z = lo.Y; z < hi.Y + 1; z++)
            {
                var key = new Vector2I(x, z);
                if (!_buckets.ContainsKey(key))
                {
                    _buckets[key] = new List<int>();
                }
                _buckets[key].Add(start);
            }
        }
    }

    public float ElevationAt(Vector2 xz)
    {
        var top = -float.PositiveInfinity;
        foreach (int i in _buckets.GetValueOrDefault(Cell(xz)) ?? Enumerable.Empty<int>())
        {
            top = Mathf.Max(top, FaceHeight(i, xz));
        }
        return top;
    }

    private float FaceHeight(int i, Vector2 xz)
    {
        var a = Vertices[i];
        var ab = Vertices[i + 1] - a;
        var ac = Vertices[i + 2] - a;
        var delta = xz - new Vector2(a.X, a.Z);
        var denominator = ab.X * ac.Z - ac.X * ab.Z;
        var u = (delta.X * ac.Z - delta.Y * ac.X) / denominator;
        var v = (ab.X * delta.Y - ab.Z * delta.X) / denominator;
        if (Mathf.Min(u, Mathf.Min(v, 1.0f - u - v)) < -EdgeTolerance)
            return -float.PositiveInfinity;
        return a.Y + ab.Y * u + ac.Y * v;
    }

    private Vector2I Cell(Vector2 xz)
    {
        return (Vector2I)(xz / CellWidth).Floor();
    }
}
