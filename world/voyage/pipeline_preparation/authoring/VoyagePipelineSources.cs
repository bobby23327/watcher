#if TOOLS
using Godot;
using System;
using System.IO;

internal static class VoyagePipelineSources
{
    private const string Legacy = "res://world/voyage/legacy_watch/";
    private const string Kittiwake = "res://world/voyage/island/";
    private const string Hlod = "res://world/voyage/island_hlod/";
    private const string Root = "res://world/voyage/obstacles/";
    private const string ReflectionShader = Root + "surface/voyage_structure_reflection_capture.gdshader";

    internal readonly record struct Source(string Group, GeometryInstance3D Geometry, MultiMesh Batch = null,
        bool Skinned = false, bool Capture = false)
    {
        internal GeometryInstance3D.ShadowCastingSetting CastShadow => Capture
            ? GeometryInstance3D.ShadowCastingSetting.Off : Geometry.CastShadow;
        internal GeometryInstance3D.GIModeEnum GI => Geometry.GIMode;
        internal bool Fade => !Capture && Geometry.VisibilityRangeFadeMode != GeometryInstance3D.VisibilityRangeFadeModeEnum.Disabled
            && (Geometry.VisibilityRangeBeginMargin > 0f || Geometry.VisibilityRangeEndMargin > 0f);
        internal bool Transparent => !Capture && Geometry.Transparency > 0f;
    }

    internal delegate void AddSurface(Source source, Mesh mesh, int surface, Material material);

    internal static void Read(Window tree, AddSurface add)
    {
        foreach (string island in new[] { "watch_station", "legacy_watch", "kittiwake" })
        foreach (string tier in new[] { "far", "mid" })
            ReadScene($"{Hlod}{island}_{tier}.scn", "Hlod", add);
        ReadScene(Legacy + "coast.tscn", "LegacyCoast", add);
        ReadScene(Legacy + "facilities.tscn", "LegacyFacilities", add);
        ReadScene(Kittiwake + "kittiwake_coast.tscn", "KittiwakeCoast", add);
        ReadScene(Kittiwake + "kittiwake_lookout.tscn", "KittiwakeLookout", add);
        using var capture = new ShaderMaterial { Shader = Require<Shader>(ReflectionShader) };
        foreach (var kind in Enum.GetValues<VoyageObstacleKind>())
        {
            var obstacle = new VoyageObstacle(string.Empty, kind, 0, Vector2.Zero, 0f, 0);
            if (!obstacle.IsMegastructure) continue;
            for (int variant = 0; variant < 2; variant++)
            foreach (bool proxy in new[] { true, false })
                ReadScene(VoyageStructureKit.VisualScenePath(obstacle with { Variant = variant }, proxy),
                    "Structure", add, capture);
        }
        ReadBridge(tree, add);
    }

    private static T Require<T>(string path) where T : Resource =>
        GD.Load<T>(path) ?? throw new FileNotFoundException($"Missing voyage pipeline source {path}.", path);

    private static void ReadScene(string path, string group, AddSurface add, Material capture = null)
    {
        var scene = Require<PackedScene>(path).Instantiate<Node3D>();
        try
        {
            if (scene is LegacyWatchCoast coast) coast.PopulateBakedSections();
            ReadNode(scene, group, add, capture);
        }
        finally { scene.Free(); }
    }

    private static void ReadBridge(Window tree, AddSurface add)
    {
        var bridge = Require<PackedScene>(Legacy + "terrain/rope_bridge.tscn").Instantiate<CoastalRopeBridge>();
        try
        {
            // The production bridge creates its rig and skinned deck when it enters the tree.
            bridge.ProcessMode = Node.ProcessModeEnum.Disabled;
            tree.AddChild(bridge);
            ReadNode(bridge, "Bridge", add, null);
        }
        finally { bridge.Free(); }
    }

    private static void ReadNode(Node node, string group, AddSurface add, Material capture)
    {
        if (node is Viewport) return;
        if (node is MeshInstance3D { Layers: > 0, Mesh: { } mesh } visual)
        {
            bool skinned = visual.Skin != null;
            for (int surface = 0; surface < mesh.GetSurfaceCount(); surface++)
            {
                AddMaterialPasses(new(group, visual, Skinned: skinned), mesh, surface, visual.GetActiveMaterial(surface), add);
                if (capture != null) add(new("Reflection", visual, Capture: true), mesh, surface, capture);
            }
        }
        if (node is MultiMeshInstance3D { Layers: > 0, Multimesh: { InstanceCount: > 0, Mesh: { } model } batch } instanced)
            for (int surface = 0; surface < model.GetSurfaceCount(); surface++)
                AddMaterialPasses(new(group, instanced, batch), model, surface,
                    instanced.MaterialOverride ?? model.SurfaceGetMaterial(surface), add);
        foreach (var child in node.GetChildren()) ReadNode(child, group, add, capture);
    }

    private static void AddMaterialPasses(Source source, Mesh mesh, int surface, Material material, AddSurface add)
    {
        add(source, mesh, surface, material);
        AddPasses(source, mesh, surface, material?.NextPass, add);
        if (mesh.SurfaceGetMaterial(surface) is { } baseMaterial && baseMaterial != material)
            AddPasses(source, mesh, surface, baseMaterial, add);
        AddPasses(source, mesh, surface, source.Geometry.MaterialOverlay, add);
    }

    private static void AddPasses(Source source, Mesh mesh, int surface, Material material, AddSurface add)
    {
        for (var pass = material; pass != null; pass = pass.NextPass) add(source, mesh, surface, pass);
    }
}
#endif
