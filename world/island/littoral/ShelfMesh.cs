using Godot;
using System;
using System.Collections.Generic;

public partial class ShelfMesh : RefCounted
{
    public const float OuterStep = 4.0f;
    public const float ShelfStep = 1.45f;
    public const float BeachStep = 0.48f;
    public List<float> Eastings = new();
    public List<float> Northings = new();
    public List<Vector3> Positions = new();

    public ArrayMesh Build(ShelfProfile profile)
    {
        Eastings = SurveyAxis(profile.HalfSpan, -24.0f, 7.0f);
        Northings = SurveyAxis(profile.HalfSpan, 16.0f, 39.0f);
        Positions.Clear();
        var mask = new List<Color>();
        foreach (float z in Northings)
        {
            foreach (float x in Eastings)
            {
                var point = new Vector2(x, z);
                Positions.Add(new Vector3(x, profile.HeightAt(point), z));
                mask.Add(new Color(profile.SandExtent(point), 0, 0, 1));
            }
        }
        Godot.Collections.Array arrays = new Godot.Collections.Array { };
        arrays.Resize((int)Godot.Mesh.ArrayType.Max);
        arrays[(int)Godot.Mesh.ArrayType.Vertex] = Positions.ToArray();
        arrays[(int)Godot.Mesh.ArrayType.Color] = mask.ToArray();
        arrays[(int)Godot.Mesh.ArrayType.Normal] = Normals(Positions, Eastings.Count, Northings.Count);
        arrays[(int)Godot.Mesh.ArrayType.Index] = Indices(Eastings.Count, Northings.Count);
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    public float SurfaceHeight(Vector2 p)
    {
        if (Positions.Count == 0)
            throw new InvalidOperationException("Build the shelf before seating a deposit.");
        var x = Mathf.Clamp(InsertionIndex(Eastings, p.X) - 1, 0, Eastings.Count - 2);
        var z = Mathf.Clamp(InsertionIndex(Northings, p.Y) - 1, 0, Northings.Count - 2);
        var u = Mathf.InverseLerp(Eastings[x], Eastings[x + 1], p.X);
        var v = Mathf.InverseLerp(Northings[z], Northings[z + 1], p.Y);
        var cell = z * Eastings.Count + x;
        var a = Positions[cell].Y;
        var b = Positions[cell + 1].Y;
        var c = Positions[cell + Eastings.Count].Y;
        if (u + v <= 1.0f)
            return a + u * (b - a) + v * (c - a);
        var d = Positions[cell + Eastings.Count + 1].Y;
        return d + (1.0f - u) * (c - d) + (1.0f - v) * (b - d);
    }

    private static int InsertionIndex(List<float> axis, float coordinate)
    {
        int index = axis.BinarySearch(coordinate);
        return index >= 0 ? index : ~index;
    }

    private List<float> SurveyAxis(float extent, float beachStart, float beachEnd)
    {
        var axis = new List<float> { -extent };
        foreach (Vector2 band in new Godot.Collections.Array<Vector2>
        {
            new Vector2(-66, OuterStep),
            new Vector2(beachStart, ShelfStep),
            new Vector2(beachEnd, BeachStep),
            new Vector2(66, ShelfStep),
            new Vector2(extent, OuterStep)
        })
        {
            var start = axis[^1];
            var intervals = Mathf.CeilToInt((band.X - start) / band.Y);
            for (int i = 1; i < intervals + 1; i++)
            {
                axis.Add(Mathf.Lerp(start, band.X, (float)i / intervals));
            }
        }
        return axis;
    }

    private Vector3[] Normals(IReadOnlyList<Vector3> points, int cols, int rows)
    {
        var result = new Vector3[points.Count];
        for (int z = 0; z < rows; z++)
        {
            for (int x = 0; x < cols; x++)
            {
                var vertex = z * cols + x;
                var east = points[z * cols + Mathf.Min(cols - 1, x + 1)] - points[z * cols + Mathf.Max(0, x - 1)];
                var north = points[Mathf.Min(rows - 1, z + 1) * cols + x] - points[Mathf.Max(0, z - 1) * cols + x];
                result[vertex] = north.Cross(east).Normalized();
            }
        }
        return result;
    }

    private int[] Indices(int cols, int rows)
    {
        var result = new List<int>();
        for (int z = 0; z < rows - 1; z++)
        {
            for (int x = 0; x < cols - 1; x++)
            {
                var a = z * cols + x;
                var b = a + cols;
                result.AddRange(new int[] { a, (a + 1), b, (a + 1), (b + 1), b });
            }
        }
        return result.ToArray();
    }
}
