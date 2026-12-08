#if TOOLS
using Godot;
using System.IO;
using System.Linq;

internal static class VoyagePipelineSources
{
    private const string Legacy = "res://world/voyage/legacy_watch/";
    private const string Kittiwake = "res://world/voyage/island/";
    private const string Hlod = "res://world/voyage/island_hlod/";
    private const string ObservedReef = "breathing-reef-01";

    internal readonly record struct Source(string Location, GeometryInstance3D Geometry, MultiMesh Batch = null,
        bool Skinned = false)
    {
        internal GeometryInstance3D.ShadowCastingSetting CastShadow => Geometry.CastShadow;
        internal GeometryInstance3D.GIModeEnum GI => Geometry.GIMode;
        internal bool Fade => Geometry.VisibilityRangeFadeMode != GeometryInstance3D.VisibilityRangeFadeModeEnum.Disabled
            && (Geometry.VisibilityRangeBeginMargin > 0f || Geometry.VisibilityRangeEndMargin > 0f);
        internal bool Transparent => Geometry.Transparency > 0f;
    }

    internal delegate void AddSurface(Source source, Mesh mesh, int surface, ShaderMaterial material);

    internal static void Read(AddSurface add)
    {
        var reef = VoyageChart.Load().Obstacles.Single(obstacle => obstacle.Id == ObservedReef);
        if (reef.Kind != VoyageObstacleKind.BreathingReef)
            throw new InvalidDataException($"The observed reef {ObservedReef} must use its breathing reef layout.");
        ReadReef(reef, proxy: true, add);
        ReadReef(reef, proxy: false, add);
        foreach (string island in new[] { "watch_station", "legacy_watch", "kittiwake" })
        foreach (string tier in new[] { "far", "mid" })
            ReadScene($"{Hlod}{island}_{tier}.scn", add);
        ReadScene(Legacy + "coast.tscn", add);
        ReadScene(Kittiwake + "kittiwake_coast.tscn", add);
        ReadReflection(add);
    }

    private static T Require<T>(string path) where T : Resource =>
        GD.Load<T>(path) ?? throw new FileNotFoundException($"Missing voyage pipeline source {path}.", path);

    private static void ReadScene(string path, AddSurface add)
    {
        var scene = Require<PackedScene>(path).Instantiate<Node3D>();
        try
        {
            if (scene is LegacyWatchCoast coast) coast.PopulateBakedSections();
            ReadNode(scene, path, add);
        }
        finally { scene.Free(); }
    }

    private static void ReadReef(VoyageObstacle reef, bool proxy, AddSurface add)
    {
        var node = VoyageReefKit.CreateVisual(reef, proxy);
        try
        {
            if (node is not MeshInstance3D { Mesh: { } mesh, MaterialOverride: ShaderMaterial material } visual ||
                mesh.GetSurfaceCount() == 0 || material.Shader?.ResourcePath != VoyagePipelineMaterials.Reef)
                throw new InvalidDataException($"The production {reef.Id} sample requires a reef stone mesh.");
            string tier = proxy ? "proxy" : "near";
            GD.Print($"Voyage reef source {reef.Id}/{tier}: {reef.Kind} variant {reef.Variant} seed {reef.Seed}.");
            for (int surface = 0; surface < mesh.GetSurfaceCount(); surface++)
                add(new($"{reef.Id}/{tier}", visual), mesh, surface, material);
        }
        finally { node.Free(); }
    }

    private static void ReadReflection(AddSurface add)
    {
        var fortress = new VoyageObstacle("fortress-01", VoyageObstacleKind.Fortress, 0, default, 0f, 0);
        var root = VoyageStructureKit.CreateVisual(fortress, proxy: true);
        try
        {
            var sector = root.GetChild<MeshInstance3D>(0);
            sector.GIMode = GeometryInstance3D.GIModeEnum.Disabled;
            add(new("fortress-01/reflection", sector), sector.Mesh, 0, VoyageStructureReflection.CreateCaptureMaterial());
        }
        finally { root.Free(); }
    }

    private static void ReadNode(Node node, string location, AddSurface add)
    {
        if (node is Viewport) return;
        if (node is MeshInstance3D { Layers: > 0, Mesh: { } mesh } visual)
        {
            bool skinned = visual.Skin != null;
            for (int surface = 0; surface < mesh.GetSurfaceCount(); surface++)
                AddMaterialPasses(new(location, visual, Skinned: skinned), mesh, surface, visual.GetActiveMaterial(surface), add);
        }
        if (node is MultiMeshInstance3D { Layers: > 0, Multimesh: { InstanceCount: > 0, Mesh: { } model } batch } instanced)
            for (int surface = 0; surface < model.GetSurfaceCount(); surface++)
                AddMaterialPasses(new(location, instanced, batch), model, surface,
                    instanced.MaterialOverride ?? model.SurfaceGetMaterial(surface), add);
        foreach (var child in node.GetChildren()) ReadNode(child, location, add);
    }

    private static void AddMaterialPasses(Source source, Mesh mesh, int surface, Material material, AddSurface add)
    {
        AddPasses(source, mesh, surface, material, add);
        if (mesh.SurfaceGetMaterial(surface) is { } baseMaterial && baseMaterial != material)
            AddPasses(source, mesh, surface, baseMaterial, add);
        AddPasses(source, mesh, surface, source.Geometry.MaterialOverlay, add);
    }

    private static void AddPasses(Source source, Mesh mesh, int surface, Material material, AddSurface add)
    {
        for (var pass = material; pass != null; pass = pass.NextPass)
            if (pass is ShaderMaterial shader && VoyagePipelineMaterials.Contains(shader)) add(source, mesh, surface, shader);
    }
}
#endif
