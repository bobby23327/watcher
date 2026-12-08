using Godot;
using System;
using System.Collections.Generic;
using System.IO;

public partial class IslandHlodContentTest : SceneTree
{
    private const int FarDrawLimit = 25;
    private const int MiddleDrawLimit = 80;
    private const string MaterialRoot = "res://world/voyage/island_hlod/";

    public override void _Initialize() => Callable.From(Run).CallDeferred();

    private void Run()
    {
        try
        {
            foreach (var coast in VoyageChart.Load().Coasts) CheckCoast(coast);
            Quit();
        }
        catch (InvalidDataException error)
        {
            GD.PushError(error.Message);
            Quit(1);
        }
    }

    private static void CheckCoast(VoyageCoastDefinition coast)
    {
        var profile = coast.VisualLod ?? throw new InvalidDataException($"{coast.Id} has no HLOD descriptor.");
        profile.Validate(coast.Id, coast.Proxy);
        // The three rebuilt islands use shared materials. The existing shoal proxies retain their own materials.
        bool usesSharedMaterials = coast.Id is "watch_station" or "kittiwake" or "legacy_watch";
        int far = CheckProxy(coast.Proxy, profile.VisualBounds, IslandVisualTier.Far, FarDrawLimit, usesSharedMaterials);
        int middle = CheckProxy(profile.MiddleScene, profile.VisualBounds, IslandVisualTier.Mid, MiddleDrawLimit, usesSharedMaterials);
        GD.Print($"{coast.Id} proxy surfaces: Far={far}, Mid={middle}.");
    }

    private static int CheckProxy(string path, Aabb bounds, IslandVisualTier tier, int drawLimit, bool usesSharedMaterials)
    {
        var packed = ResourceLoader.Load<PackedScene>(path) ?? throw new InvalidDataException($"Missing proxy {path}.");
        var root = packed.Instantiate<Node3D>();
        try
        {
            _ = new IslandHlodProxy(root, tier);
            var steady = ReadMeshes(root.GetNode<Node3D>("Geometry"), bounds);
            var dither = ReadMeshes(root.GetNode<Node3D>("Dither"), bounds);
            if (steady.Count != dither.Count)
                throw new InvalidDataException($"Steady and dither branches have different geometry in {path}.");
            int surfaces = CountSurfaces(steady, dither, path);
            if (usesSharedMaterials)
            {
                CheckSharedMaterial(steady, "steady");
                CheckSharedMaterial(dither, tier == IslandVisualTier.Mid ? "dither_mid" : "dither_far");
            }
            var marker = root.GetNodeOrNull<Node3D>("Marker");
            if (marker != null)
                foreach (var mesh in ReadMeshes(marker, bounds)) surfaces += mesh.Mesh.GetSurfaceCount();
            if (surfaces > drawLimit) throw new InvalidDataException($"{path} has {surfaces} proxy surfaces, budget {drawLimit}.");
            if (tier == IslandVisualTier.Far) CheckReflectionHull(root);
            return surfaces;
        }
        finally { root.Free(); }
    }

    private static void CheckSharedMaterial(List<MeshInstance3D> meshes, string name)
    {
        string path = $"{MaterialRoot}{name}.tres";
        foreach (var mesh in meshes)
            if (mesh.MaterialOverride is not ShaderMaterial material ||
                material.ResourceLocalToScene || material.ResourcePath != path)
                throw new InvalidDataException($"Proxy {mesh.Name} must use the shared material {path}.");
    }

    private static List<MeshInstance3D> ReadMeshes(Node3D branch, Aabb bounds)
    {
        var found = branch.FindChildren("*", "MeshInstance3D", true, false);
        var meshes = new List<MeshInstance3D>(found.Count);
        foreach (MeshInstance3D mesh in found)
        {
            if (mesh.Mesh == null || mesh.CastShadow != GeometryInstance3D.ShadowCastingSetting.Off)
                throw new InvalidDataException($"Proxy mesh {mesh.Name} requires mesh data and disabled shadow casting.");
            if (!bounds.Grow(0.05f).Encloses(TransformToRoot(mesh) * mesh.GetAabb()))
                throw new InvalidDataException($"Proxy mesh {mesh.Name} lies outside its visual bounding box.");
            meshes.Add(mesh);
        }
        return meshes;
    }

    private static Transform3D TransformToRoot(Node3D mesh)
    {
        var transform = Transform3D.Identity;
        for (var node = mesh; node.GetParent() is Node3D; node = (Node3D)node.GetParent())
            transform = node.Transform * transform;
        return transform;
    }

    private static int CountSurfaces(List<MeshInstance3D> steady, List<MeshInstance3D> dither, string path)
    {
        int surfaces = 0;
        for (int i = 0; i < steady.Count; i++)
        {
            if (steady[i].Mesh != dither[i].Mesh || TransformToRoot(steady[i]) != TransformToRoot(dither[i]))
                throw new InvalidDataException($"The dither branch must reuse the same mesh and pose in {path}.");
            surfaces += CountPigmentedSurfaces(steady[i]);
        }
        return surfaces;
    }

    private static int CountPigmentedSurfaces(MeshInstance3D instance)
    {
        if (instance.Mesh is not ArrayMesh mesh)
            throw new InvalidDataException($"Proxy mesh {instance.Name} requires baked surface data.");
        int count = mesh.GetSurfaceCount();
        for (int surface = 0; surface < count; surface++)
            if ((mesh.SurfaceGetFormat(surface) & Mesh.ArrayFormat.FormatColor) == 0)
                throw new InvalidDataException($"Proxy mesh {instance.Name} must retain its baked pigment.");
        return count;
    }

    private static void CheckReflectionHull(Node3D root)
    {
        var hull = root.GetNode<Node3D>("ReflectionHull");
        var meshes = hull.FindChildren("*", "MeshInstance3D", true, false);
        if (meshes.Count == 0) throw new InvalidDataException($"{root.SceneFilePath} needs reflection geometry.");
        foreach (MeshInstance3D mesh in meshes)
            if (mesh.Layers != 0 || !(mesh.IsInGroup(SeaReflectionOccluders.Group) || hull.IsInGroup(SeaReflectionOccluders.Group))
                || mesh.CastShadow != GeometryInstance3D.ShadowCastingSetting.Off)
                throw new InvalidDataException($"{root.SceneFilePath} has a reflection hull that can appear in the camera.");
    }
}
