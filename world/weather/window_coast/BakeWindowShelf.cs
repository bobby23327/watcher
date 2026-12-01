using Godot;
using System;

public partial class BakeWindowShelf : ResourceBake
{
    private const string MeshPath = "res://world/weather/window_coast/continental_shelf.res";
    private const string SectionsPath = "res://world/weather/window_coast/continental_shelf_sections.scn";
    private const string SedimentPath = "res://world/island/littoral/sediment.tres";
    private const int HalfWidthM = 168, CellM = 1;
    private const int Side = HalfWidthM * 2 / CellM + 1;
    private const int SectionsPerSide = 4;
    private const int SectionCells = (Side - 1) / SectionsPerSide;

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
        using var survey = BuildMesh(vertices, normals, masks, Side);
        Save(survey, MeshPath);
        SaveSections(vertices, normals, masks);
        GD.Print($"Baked {vertices.Length} shelf samples on a {CellM} m grid and {SectionsPerSide * SectionsPerSide} render sections.");
        Quit();
    }

    private static void SaveSections(Vector3[] vertices, Vector3[] normals, Color[] masks)
    {
        var sediment = GD.Load<ShaderMaterial>(SedimentPath)
            ?? throw new InvalidOperationException($"Missing shelf material at {SedimentPath}.");
        var root = new Node3D { Name = "SedimentSections" };
        try
        {
            for (int z = 0; z < SectionsPerSide; z++)
            for (int x = 0; x < SectionsPerSide; x++)
            {
                var section = new MeshInstance3D { Name = $"Sediment_{x}_{z}",
                    Mesh = BuildMesh(Section(vertices, x, z), Section(normals, x, z), Section(masks, x, z), SectionCells + 1),
                    MaterialOverride = sediment };
                root.AddChild(section);
                section.Owner = root;
            }
            using var scene = new PackedScene();
            if (scene.Pack(root) != Error.Ok) throw new InvalidOperationException("Cannot pack the WATCH sediment sections.");
            Save(scene, SectionsPath);
        }
        finally { root.Free(); }
    }

    private static T[] Section<T>(T[] survey, int x, int z)
    {
        // Copy the same boundary samples into both meshes to preserve positions and interpolants across seams.
        int side = SectionCells + 1;
        var samples = new T[side * side];
        int start = z * SectionCells * Side + x * SectionCells;
        for (int row = 0; row < side; row++)
            Array.Copy(survey, start + row * Side, samples, row * side, side);
        return samples;
    }

    private static ArrayMesh BuildMesh(Vector3[] vertices, Vector3[] normals, Color[] masks, int side)
    {
        using var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = vertices;
        arrays[(int)Mesh.ArrayType.Normal] = normals;
        arrays[(int)Mesh.ArrayType.Color] = masks;
        arrays[(int)Mesh.ArrayType.Index] = Indices(side);
        var mesh = new ArrayMesh();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return mesh;
    }

    private static void Save(Resource resource, string path)
    {
        var error = ResourceSaver.Save(resource, path, ResourceSaver.SaverFlags.Compress);
        if (error != Error.Ok) throw new InvalidOperationException($"Cannot save {path} ({error}).");
    }

    private static int[] Indices(int side)
    {
        var indices = new int[6 * (side - 1) * (side - 1)];
        int i = 0;
        for (int z = 0; z < side - 1; z++)
        for (int x = 0; x < side - 1; x++)
        {
            int a = z * side + x, b = a + side;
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
