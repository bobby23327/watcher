#if TOOLS
using Godot;
using System;
using System.IO;
using System.Linq;

internal static class IslandHlodScene
{
    private const int FarDrawBudget = 25;
    private const int MidDrawBudget = 80;
    private const uint ReflectionOnlyLayers = 0;
    private const string ReflectionGroup = "sea_reflection_occluder";
    private const string ShaderRoot = "res://world/voyage/island_hlod/";

    internal sealed record Stage(PackedScene Scene, Aabb Bounds, int Surfaces, int Triangles, int InputTriangles,
        float MeshError, float FeatureError) : IDisposable
    {
        internal void Save(string path)
        {
            var error = ResourceSaver.Save(Scene, path, ResourceSaver.SaverFlags.Compress);
            if (error != Error.Ok) throw new IOException($"Could not save {path}: {error}.");
        }

        internal void Report(string path)
        {
            GD.Print(FormattableString.Invariant($"{path} {Surfaces} surfaces, {Triangles}/{InputTriangles} triangles, mesh error {MeshError:F5} m, omission {FeatureError:F5} m, {Bounds:F5}"));
        }

        public void Dispose() => Scene.Dispose();
    }

    internal static Stage Prepare(string path, IslandHlodTier tier, IslandHlodBatches batches, StandardMaterial3D markerMaterial)
    {
        var root = new Node3D { Name = Path.GetFileNameWithoutExtension(path).ToPascalCase() };
        try
        {
            Assemble(root, tier, batches, markerMaterial);
            var bounds = Validate(root, tier, path, out var draws, out var triangles);
            var scene = new PackedScene();
            var error = scene.Pack(root);
            if (error != Error.Ok)
            {
                scene.Dispose();
                throw new InvalidDataException($"Could not pack {path}: {error}.");
            }
            return new Stage(scene, bounds, draws, triangles, batches.InputTriangles, batches.LodErrorMeters, batches.FeatureErrorMeters);
        }
        finally { root.Free(); }
    }
    private static void Assemble(Node3D root, IslandHlodTier tier, IslandHlodBatches batches, StandardMaterial3D markerMaterial)
    {
        var geometry = Add(root, root, new Node3D { Name = "Geometry" });
        var dither = Add(root, root, new Node3D { Name = "Dither", Visible = false });
        var steady = LoadMaterial("steady");
        var fading = LoadMaterial(tier == IslandHlodTier.Mid ? "dither_mid" : "dither_far");
        bool authoredHull = batches.Ordered.Any(cell => cell.Key.Part == IslandHlodPart.Reflection);
        var hull = tier == IslandHlodTier.Far ? Add(root, root, new Node3D { Name = "ReflectionHull" }) : null;
        var reflection = hull != null && !authoredHull ? new IslandHlodReflection() : null;
        foreach (var (cell, batch) in batches.Ordered)
        {
            var mesh = batch.CreateMesh();
            if (cell.Part == IslandHlodPart.Reflection) { AddReflection(root, hull, cell.Label, mesh); continue; }
            if (cell.Part == IslandHlodPart.Marker)
            {
                var marker = Add(root, root, new Node3D { Name = "Marker" });
                Add(root, marker, Instance(cell.Label, mesh, markerMaterial));
                continue;
            }
            Add(root, geometry, Instance(cell.Label, mesh, steady));
            Add(root, dither, Instance(cell.Label, mesh, fading));
            if (reflection != null && cell.Part is IslandHlodPart.Land or IslandHlodPart.Tower)
                reflection.Add(mesh);
        }
        if (reflection != null) AddReflection(root, hull, "ElevationHull", reflection.CreateMesh());
    }

    private static T Add<T>(Node3D owner, Node3D parent, T node) where T : Node3D
    {
        parent.AddChild(node);
        node.Owner = owner;
        return node;
    }

    private static MeshInstance3D Instance(string name, ArrayMesh mesh, Material material) => new()
    {
        Name = name, Mesh = mesh, MaterialOverride = material, CastShadow = GeometryInstance3D.ShadowCastingSetting.Off,
        GIMode = GeometryInstance3D.GIModeEnum.Disabled,
    };

    private static ShaderMaterial LoadMaterial(string name) =>
        GD.Load<ShaderMaterial>($"{ShaderRoot}{name}.tres")
        ?? throw new InvalidDataException($"The shared island proxy material {name} must be available before baking.");

    private static void AddReflection(Node3D root, Node3D hull, string name, ArrayMesh mesh)
    {
        if (hull == null) throw new InvalidDataException("Only Far can provide reflection occlusion.");
        var source = Instance(name, mesh, null);
        source.Layers = ReflectionOnlyLayers;
        source.AddToGroup(ReflectionGroup, true);
        Add(root, hull, source);
    }

    internal static Aabb Check(string path, IslandHlodTier tier)
    {
        using var scene = ResourceLoader.Load<PackedScene>(path, cacheMode: ResourceLoader.CacheMode.Ignore) ?? throw new FileNotFoundException("Bake the island proxy before checking it.", path);
        var instance = scene.Instantiate<Node3D>();
        try
        {
            var bounds = Validate(instance, tier, path, out int draws, out int triangles);
            GD.Print(FormattableString.Invariant($"{path} verified {draws} surfaces, {triangles} triangles, {bounds:F5}"));
            return bounds;
        }
        finally { instance.Free(); }
    }

    private static Aabb Validate(Node3D root, IslandHlodTier tier, string path, out int draws, out int triangles)
    {
        var steady = root.GetNode<Node3D>("Geometry");
        var dither = root.GetNode<Node3D>("Dither");
        if (!steady.Visible || dither.Visible || steady.GetChildCount() != dither.GetChildCount())
            throw new InvalidDataException($"Invalid steady and dither branches in {path}.");
        var meshes = steady.GetChildren().Cast<MeshInstance3D>().ToArray();
        foreach (var mesh in meshes) ValidatePair(mesh, dither.GetNode<MeshInstance3D>(new NodePath(mesh.Name)), tier);
        if (!Path.GetFileName(path).StartsWith("legacy_watch_", StringComparison.Ordinal))
            ValidateLandShell(meshes, path);
        ValidateHull(root, tier);
        var marker = root.GetNodeOrNull<Node3D>("Marker")?.GetChildren().Cast<MeshInstance3D>() ?? [];
        var visible = meshes.Concat(marker).ToArray();
        draws = visible.Sum(mesh => mesh.Mesh.GetSurfaceCount());
        triangles = visible.Sum(mesh => ((ArrayMesh)mesh.Mesh).SurfaceGetArrayIndexLen(0) / 3);
        int budget = tier == IslandHlodTier.Far ? FarDrawBudget : MidDrawBudget;
        if (draws < 1 || draws > budget || triangles < 1)
            throw new InvalidDataException($"{path} has {draws}/{budget} surfaces and {triangles} triangles.");
        return visible.Select(mesh => mesh.Mesh.GetAabb()).Aggregate((left, right) => left.Merge(right));
    }

    private static void ValidateLandShell(MeshInstance3D[] meshes, string path)
    {
        var vertices = new System.Collections.Generic.List<IslandHlodVertex>();
        var triangles = new System.Collections.Generic.List<int>();
        foreach (var mesh in meshes.Where(mesh => mesh.Name.ToString().StartsWith("Land_", StringComparison.Ordinal)))
        {
            using var arrays = mesh.Mesh.SurfaceGetArrays(0);
            int offset = vertices.Count;
            var points = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            foreach (var point in points)
                vertices.Add(new(mesh.Transform * point, default, default, default));
            triangles.AddRange(arrays[(int)Mesh.ArrayType.Index].AsInt32Array().Select(index => index + offset));
        }
        if (triangles.Count == 0 || !new IslandHlodTopology(vertices.ToArray(), triangles.ToArray()).IsClosed)
            throw new InvalidDataException($"Open or nonmanifold terrain shell in {path} after spatial batching.");
    }

    private static void ValidatePair(MeshInstance3D steady, MeshInstance3D dither, IslandHlodTier tier)
    {
        if (steady.Mesh != dither.Mesh || steady.CastShadow != GeometryInstance3D.ShadowCastingSetting.Off
            || dither.CastShadow != GeometryInstance3D.ShadowCastingSetting.Off)
            throw new InvalidDataException($"{steady.Name} must reuse its dither mesh and disable realtime shadows.");
        var opaque = steady.MaterialOverride as ShaderMaterial;
        var transition = dither.MaterialOverride as ShaderMaterial;
        if (opaque?.Shader.ResourcePath != ShaderRoot + "steady.gdshader" ||
            transition?.Shader.ResourcePath != ShaderRoot + "dither.gdshader" ||
            transition.GetShaderParameter("is_mid").AsBool() != (tier == IslandHlodTier.Mid))
            throw new InvalidDataException($"{steady.Name} has an invalid HLOD material.");
    }

    private static void ValidateHull(Node3D root, IslandHlodTier tier)
    {
        var hull = root.GetNodeOrNull<Node3D>("ReflectionHull");
        if (tier == IslandHlodTier.Mid)
        {
            if (hull != null) throw new InvalidDataException("Mid must use Far's reflection hull.");
            return;
        }
        if (hull == null || !hull.Visible || hull.GetChildCount() == 0)
            throw new InvalidDataException("Far needs its own reflection hull.");
        foreach (var source in hull.GetChildren().Cast<MeshInstance3D>())
            if (!source.IsInGroup(ReflectionGroup) || source.Layers != ReflectionOnlyLayers ||
                source.CastShadow != GeometryInstance3D.ShadowCastingSetting.Off)
                throw new InvalidDataException($"{source.Name} is not a layerless reflection source.");
    }
}
#endif
