using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using GDictionary = Godot.Collections.Dictionary;

internal static class ErodedRockMeshes
{
    internal const string MeshKey = "baked_rock_mesh";

    internal static void Bind(string source, Godot.Collections.Array<GDictionary> rocks)
    {
        if (string.IsNullOrWhiteSpace(source) || !source.StartsWith("res://", StringComparison.Ordinal)
            || !source.EndsWith(".glb", StringComparison.OrdinalIgnoreCase))
            throw new FormatException("A coast erosion bake must name a project GLB resource.");
        var scene = GD.Load<PackedScene>(source)
            ?? throw new InvalidOperationException($"Cannot load the eroded coast scene {source}.");
        var root = scene.Instantiate<Node3D>();
        try
        {
            var surfaces = ReadSurfaces(root);
            foreach (var rock in rocks)
            {
                string name = rock["name"].AsString();
                if (!surfaces.Remove(name, out var mesh))
                    throw new FormatException($"The erosion bake {source} has no geometry for {name}.");
                rock[MeshKey] = mesh;
            }
            if (surfaces.Count != 0)
                throw new FormatException($"Unexpected rocks in the erosion bake {source}: {string.Join(", ", surfaces.Keys)}.");
        }
        finally
        {
            root.Free();
        }
    }

    private static Dictionary<string, ArrayMesh> ReadSurfaces(Node3D root)
    {
        var result = new Dictionary<string, ArrayMesh>(StringComparer.Ordinal);
        foreach (var node in root.FindChildren("*", "MeshInstance3D", true, false).Cast<MeshInstance3D>())
        {
            if (node.Mesh is not ArrayMesh mesh || mesh.GetSurfaceCount() != 1
                || mesh.SurfaceGetPrimitiveType(0) != Mesh.PrimitiveType.Triangles || mesh.SurfaceGetArrayIndexLen(0) <= 0)
                throw new FormatException($"Expected a single indexed triangle surface for {node.Name}.");
            for (Node3D ancestor = node; ancestor != null; ancestor = ancestor.GetParentNode3D())
                if (!ancestor.Transform.IsEqualApprox(Transform3D.Identity))
                    throw new FormatException($"The erosion asset is outside its surveyed rock frame at {ancestor.Name}.");
            result.Add(node.Name, mesh);
        }
        return result;
    }
}
