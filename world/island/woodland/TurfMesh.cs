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
    private readonly record struct Bank(Vector3 TopA, Vector3 TopB, Vector3 RockA, Vector3 RockB, float ExposureA, float ExposureB);
    private readonly Dictionary<(Vector3I, Vector3I), Bank> _banks = new();
    private ArrayMesh _finished;
    private List<Vector3> _positions = new();
    private List<Vector3> _normals = new();
    private List<Vector2> _surfaceType = new();
    private readonly List<Vector2> _rimDistance = new();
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
        int first = _positions.Count;
        AddTop(surface, a, b, c, field);
        for (int i = 0; i < surface.Count; i++)
        {
            var next = (i + 1) % surface.Count;
            RegisterBank(new Bank(surface[i], surface[next], boundary[i], boundary[next],
                _surfaceType[first + i].Y, _surfaceType[first + next].Y));
        }
        return surface.ToArray();
    }

    private void AddTop(List<Vector3> surface, Vector3 centre, Vector3 b, Vector3 c, MeadowField field)
    {
        var start = _positions.Count;
        var normal = (c - centre).Cross(b - centre).Normalized();
        var lip = new Vector2(c.X - b.X, c.Z - b.Z);
        foreach (var point in surface)
        {
            var radial = new Vector3(point.X - centre.X, 0, point.Z - centre.Z);
            float growth = field.Strength(point);
            float edge = Mathf.Abs(lip.Cross(new Vector2(point.X - b.X, point.Z - b.Z))) / lip.Length();
            edge = Mathf.Min(edge, Mathf.Max(0, growth) * 2.5f);
            var cushion = (normal.Lerp(Vector3.Up, 0.46f) + radial * 0.25f).Normalized();
            Vertex(point, cushion, 1, field.WestHollowExposure(point, growth), edge);
        }
        for (int i = 1; i < surface.Count - 1; i++)
        {
            _indices.AddRange(new int[] { start, (start + i), (start + i + 1) });
        }
    }

    private void RegisterBank(Bank edge)
    {
        var a = EdgeKey(edge.TopA);
        var b = EdgeKey(edge.TopB);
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

    public static Vector3[] ClipToGrass(Vector3[] triangle, MeadowField field)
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

    private void AddPeatEdge(Bank bank, Vector3 sideA, Vector3 sideB)
    {
        int start = _positions.Count;
        AddBankProfile(bank.TopA, bank.RockA, sideA, bank.ExposureA);
        AddBankProfile(bank.TopB, bank.RockB, sideB, bank.ExposureB);
        for (int i = start; i < start + 2; i++)
            _indices.AddRange([i, i + 4, i + 3, i, i + 1, i + 4]);
    }

    private void AddBankProfile(Vector3 top, Vector3 rock, Vector3 outward, float exposure)
    {
        float roll = Mathf.Min(0.026f, 0.008f + (top.Y - rock.Y) * 0.45f);
        Vertex(top, (Vector3.Up + outward * 0.17f).Normalized(), 1, exposure);
        Vertex(top.Lerp(rock, 0.46f) + outward * roll, (Vector3.Up * 0.60f + outward).Normalized(), 0.66f, exposure);
        Vertex(rock - Vector3.Up * PeatDepth + outward * (roll + 0.004f), outward, 0);
    }

    private void Vertex(Vector3 point, Vector3 normal, float green, float exposure = 0, float rimDistance = 0)
    {
        _positions.Add(point);
        _normals.Add(normal);
        _surfaceType.Add(new Vector2(green, exposure));
        _rimDistance.Add(new Vector2(rimDistance, 0));
    }

    private static Vector3I EdgeKey(Vector3 p) => (Vector3I)(p * EdgeUnitsPerMetre).Round();

    private void CloseBanks()
    {
        var sides = new Dictionary<Vector3I, Vector3>();
        foreach (var bank in _banks.Values)
        {
            var side = Vector3.Up.Cross(bank.TopB - bank.TopA).Normalized();
            var a = EdgeKey(bank.TopA);
            var b = EdgeKey(bank.TopB);
            sides[a] = sides.GetValueOrDefault(a) + side;
            sides[b] = sides.GetValueOrDefault(b) + side;
        }
        foreach (var bank in _banks.Values)
            AddPeatEdge(bank, sides[EdgeKey(bank.TopA)].Normalized(), sides[EdgeKey(bank.TopB)].Normalized());
        _banks.Clear();
    }

    public ArrayMesh Mesh()
    {
        if (_finished != null) return _finished;
        CloseBanks();
        _finished = new ArrayMesh();
        if (_positions.Count == 0)
            return _finished;
        var data = new Godot.Collections.Array { };
        data.Resize((int)Godot.Mesh.ArrayType.Max);
        data[(int)Godot.Mesh.ArrayType.Vertex] = _positions.ToArray();
        data[(int)Godot.Mesh.ArrayType.Normal] = _normals.ToArray();
        data[(int)Godot.Mesh.ArrayType.TexUV] = _rimDistance.ToArray();
        data[(int)Godot.Mesh.ArrayType.TexUV2] = _surfaceType.ToArray();
        data[(int)Godot.Mesh.ArrayType.Index] = _indices.ToArray();
        _finished.AddSurfaceFromArrays(Godot.Mesh.PrimitiveType.Triangles, data);
        return _finished;
    }
}
