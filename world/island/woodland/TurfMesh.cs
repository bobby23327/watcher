using Godot;
using System;
using System.Collections.Generic;

[Tool]
public partial class TurfMesh : RefCounted
{
    public const float PeatDepth = 0.018f;
    public const float TurfEdgeHeight = 0.008f;
    public const float TurfCushion = 0.066f;
    private const float EdgeUnitsPerMetre = 10000f;
    private const float BarycentricTolerance = 0.00001f;
    private readonly record struct Bank(Vector3 TopA, Vector3 TopB, Vector3 RockA, Vector3 RockB);
    private readonly Dictionary<(Vector3I, Vector3I), Bank> _banks = new();
    private ArrayMesh _finished;
    private List<Vector3> _positions = new();
    private List<Vector3> _normals = new();
    private List<Vector2> _surfaceType = new();
    private List<int> _indices = new();

    public Vector3[] AddCap(Vector3 a, Vector3 b, Vector3 c, MeadowField field)
    {
        if (_finished != null)
            throw new InvalidOperationException("Cannot extend a finished turf mesh.");
        var boundary = ClipToGrass(new Vector3[] { a, b, c }, field);
        if (boundary.Length < 3)
            return Array.Empty<Vector3>();
        var surface = new List<Vector3>();
        var area = (b - a).Cross(c - a).Length();
        foreach (var point in boundary)
        {
            var cover = (b - point).Cross(c - point).Length() / area;
            surface.Add(point + Vector3.Up * SodHeight(field.Strength(point), cover));
        }
        AddTop(surface, (c - a).Cross(b - a).Normalized());
        for (int i = 0; i < surface.Count; i++)
        {
            var next = (i + 1) % surface.Count;
            RegisterBank(new Bank(surface[i], surface[next], boundary[i], boundary[next]));
        }
        return surface.ToArray();
    }

    private void AddTop(List<Vector3> surface, Vector3 normal)
    {
        var start = _positions.Count;
        foreach (var point in surface)
        {
            Vertex(point, normal, 1.0f);
        }
        for (int i = 1; i < surface.Count - 1; i++)
        {
            _indices.AddRange(new int[] { start, (start + i), (start + i + 1) });
        }
    }

    private void RegisterBank(Bank edge)
    {
        var a = (Vector3I)(edge.TopA * EdgeUnitsPerMetre).Round();
        var b = (Vector3I)(edge.TopB * EdgeUnitsPerMetre).Round();
        // Clipping adjacent sectors can round their shared rim in opposite directions.
        if (a != b && !_banks.Remove((b, a)))
            _banks.TryAdd((a, b), edge);
    }

    public static bool TrySurfaceHeight(Vector3[] polygon, Vector3 foot, out float height)
    {
        for (int i = 1; i < polygon.Length - 1; i++)
        {
            var a = polygon[0];
            var b = polygon[i] - a;
            var c = polygon[i + 1] - a;
            var ab = new Vector2(b.X, b.Z);
            var ac = new Vector2(c.X, c.Z);
            var d = new Vector2(foot.X - a.X, foot.Z - a.Z);
            var area = ab.Cross(ac);
            if (Mathf.IsZeroApprox(area)) continue;
            var u = d.Cross(ac) / area;
            var v = ab.Cross(d) / area;
            if (Mathf.Min(Mathf.Min(u, v), 1f - u - v) < -BarycentricTolerance) continue;
            height = a.Y + u * b.Y + v * c.Y;
            return true;
        }
        height = default;
        return false;
    }

    private Vector3[] ClipToGrass(Vector3[] triangle, MeadowField field)
    {
        var clipped = new List<Vector3>();
        var values = new List<float>();
        foreach (var point in triangle)
        {
            values.Add(field.Strength(point));
        }
        for (int i = 0; i < triangle.Length; i++)
        {
            var next = (i + 1) % triangle.Length;
            if (values[i] >= 0.0f)
            {
                clipped.Add(triangle[i]);
            }
            if (values[i] < 0.0f != values[next] < 0.0f)
            {
                var t = values[i] / (values[i] - values[next]);
                clipped.Add(triangle[i].Lerp(triangle[next], t));
            }
        }
        return clipped.ToArray();
    }

    public static float SodHeight(float strength, float cover)
    {
        return TurfEdgeHeight + TurfCushion * cover * Mathf.SmoothStep(0.0f, 0.72f, strength);
    }

    private void AddPeatEdge(Vector3 a, Vector3 b, Vector3 bedA, Vector3 bedB)
    {
        var start = _positions.Count;
        var outward = Vector3.Up.Cross(b - a).Normalized();
        Vertex(a, outward, 0.85f);
        Vertex(b, outward, 0.85f);
        Vertex(bedB - Vector3.Up * PeatDepth, outward, 0.0f);
        Vertex(bedA - Vector3.Up * PeatDepth, outward, 0.0f);
        _indices.AddRange(new int[] { start, (start + 2), (start + 1), start, (start + 3), (start + 2) });
    }

    private void Vertex(Vector3 point, Vector3 normal, float green)
    {
        _positions.Add(point);
        _normals.Add(normal);
        _surfaceType.Add(new Vector2(green, 0.0f));
    }

    public ArrayMesh Mesh()
    {
        if (_finished != null) return _finished;
        foreach (var bank in _banks.Values)
            AddPeatEdge(bank.TopA, bank.TopB, bank.RockA, bank.RockB);
        _banks.Clear();
        _finished = new ArrayMesh();
        if (_positions.Count == 0)
            return _finished;
        var data = new Godot.Collections.Array { };
        data.Resize((int)Godot.Mesh.ArrayType.Max);
        data[(int)Godot.Mesh.ArrayType.Vertex] = _positions.ToArray();
        data[(int)Godot.Mesh.ArrayType.Normal] = _normals.ToArray();
        data[(int)Godot.Mesh.ArrayType.TexUV2] = _surfaceType.ToArray();
        data[(int)Godot.Mesh.ArrayType.Index] = _indices.ToArray();
        _finished.AddSurfaceFromArrays(Godot.Mesh.PrimitiveType.Triangles, data);
        return _finished;
    }
}
