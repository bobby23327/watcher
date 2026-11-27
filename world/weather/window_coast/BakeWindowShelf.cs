using Godot;
using System;

public partial class BakeWindowShelf : ResourceBake
{
    private const string MeshPath = "res://world/weather/window_coast/continental_shelf.res";
    private const int HalfWidthM = 168, CellM = 1;
    private const int Side = HalfWidthM * 2 / CellM + 1;

    protected override void Bake()
    {
        var vertices = new Vector3[Side * Side];
        var normals = new Vector3[vertices.Length];
        var masks = new Color[vertices.Length];
        for (int z = 0; z < Side; z++)
        for (int x = 0; x < Side; x++)
        {
            var p = new Vector2(x * CellM - HalfWidthM, z * CellM - HalfWidthM);
            int i = z * Side + x;
            vertices[i] = new(p.X, WindowSediment.Height(p), p.Y);
            float east = WindowSediment.Height(p + Vector2.Right) - WindowSediment.Height(p - Vector2.Right);
            float south = WindowSediment.Height(p + Vector2.Down) - WindowSediment.Height(p - Vector2.Down);
            normals[i] = new Vector3(-east, 2 * CellM, -south).Normalized();
            masks[i] = new(WindowSediment.Sand(p), 0, 0, 1);
        }
        Save(vertices, normals, masks);
        Quit();
    }

    private static void Save(Vector3[] vertices, Vector3[] normals, Color[] masks)
    {
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices;
        arrays[(int)Mesh.ArrayType.Normal] = normals;
        arrays[(int)Mesh.ArrayType.Color] = masks;
        arrays[(int)Mesh.ArrayType.Index] = Indices();
        using var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        var error = ResourceSaver.Save(mesh, MeshPath, ResourceSaver.SaverFlags.Compress);
        if (error != Error.Ok) throw new InvalidOperationException($"Cannot save the WATCH sediment shelf ({error}).");
        GD.Print($"Baked {vertices.Length} shelf samples on a {CellM} m grid.");
    }

    private static int[] Indices()
    {
        var indices = new int[6 * (Side - 1) * (Side - 1)];
        int i = 0;
        for (int z = 0; z < Side - 1; z++)
        for (int x = 0; x < Side - 1; x++)
        {
            int a = z * Side + x, b = a + Side;
            indices[i++] = a;
            indices[i++] = a + 1;
            indices[i++] = b;
            indices[i++] = b;
            indices[i++] = a + 1;
            indices[i++] = b + 1;
        }
        return indices;
    }
}
