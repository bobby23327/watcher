#if TOOLS
using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

internal static class VoyagePipelineSources
{
    private const string Legacy = "res://world/voyage/legacy_watch/";
    private const string Kittiwake = "res://world/voyage/island/";
    private const string Hlod = "res://world/voyage/island_hlod/";
    private const string ObservedReef = "breathing-reef-01";
    private const string BoatScene = "res://game/voyage/boat/survey_boat.tscn";
    private const string LegacyCoast = Legacy + "coast.tscn";
    private const string KittiwakeCoast = Kittiwake + "kittiwake_coast.tscn";
    private static readonly string[] OpeningScenes =
    [
        "res://world/watch_station.tscn", BoatScene, "res://world/lighthouse/lighthouse.tscn",
        "res://world/quarters/quarters.tscn", "res://game/keeper/keeper.tscn",
    ];
    private static readonly string[] OpeningDirectories =
    [
        "res://world/island/window_station", "res://world/island/window_facilities",
        "res://world/island/window_habitat", "res://game/voyage/instruments",
    ];
    private static readonly string[] SailingDirectories = [Legacy, Kittiwake, Hlod];
    private static readonly string[] ResourceExtensions = [".tscn", ".scn", ".tres", ".res"];
    private const Mesh.ArrayFormat SkinUv = Mesh.ArrayFormat.FormatBones | Mesh.ArrayFormat.FormatTexUV;

    internal enum Route { Opening, Sailing }
    internal enum Attachment { Player, StructureReflection }
    internal enum SampleScope { Voyage, Helm, Legacy }
    internal readonly record struct Source(string Location, GeometryInstance3D Geometry, MultiMesh Batch = null,
        bool Skinned = false, Attachment Target = Attachment.Player, bool SkinUv = false)
    {
        internal GeometryInstance3D.ShadowCastingSetting CastShadow => Geometry.CastShadow;
        internal GeometryInstance3D.GIModeEnum GI => Geometry.GIMode;
        internal bool Fade => Geometry.VisibilityRangeFadeMode != GeometryInstance3D.VisibilityRangeFadeModeEnum.Disabled
            && (Geometry.VisibilityRangeBeginMargin > 0f || Geometry.VisibilityRangeEndMargin > 0f);
        internal bool Transparent => Geometry.Transparency > 0f;
        internal SampleScope Scope => Location == BoatScene ? SampleScope.Helm :
            Location.StartsWith(Legacy, StringComparison.Ordinal) ? SampleScope.Legacy : SampleScope.Voyage;
    }

    internal delegate void AddSurface(Source source, Mesh mesh, int surface, Material material);

    internal static void ReadPrograms(Route route, Action<Material, bool> add)
    {
        AddSurface surface = (source, _, _, material) => add(material, source.SkinUv);
        var directories = route == Route.Opening ? OpeningDirectories : SailingDirectories;
        IEnumerable<string> paths = directories.SelectMany(directory => ShaderProgramBake.FindResources(directory, ResourceExtensions));
        paths = route == Route.Opening ? OpeningScenes.Concat(paths) : paths.Concat(StructurePaths());
        foreach (string path in paths.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal))
            ReadResource(path, surface, add);
    }

    private static void ReadResource(string path, AddSurface surface, Action<Material, bool> material)
    {
        switch (ShaderProgramBake.Require<Resource>(path))
        {
            case PackedScene scene:
                ReadScene(scene, path, surface);
                break;
            case Material finish:
                AddPasses(finish, pass => material(pass, false));
                break;
            case Mesh mesh:
                for (int index = 0; index < mesh.GetSurfaceCount(); index++)
                    AddPasses(mesh.SurfaceGetMaterial(index), pass => material(pass, HasSkinUv(mesh, index)));
                break;
        }
    }

    internal static void ReadSamples(AddSurface add)
    {
        ReadSelectedSamples((source, mesh, surface, material) =>
        {
            if (VoyagePipelineMaterials.Contains(material) && ShouldWarm(source, material))
                add(source, mesh, surface, material);
        });
    }

    private static bool ShouldWarm(Source source, Material material)
    {
        if (material is ShaderMaterial shader &&
            VoyagePipelineMaterials.RequiredShaders.Contains(shader.Shader.ResourcePath, StringComparer.Ordinal)) return true;
        return source.Scope is SampleScope.Helm or SampleScope.Legacy;
    }

    private static void ReadSelectedSamples(AddSurface add)
    {
        ReadScene(BoatScene, add);
        var reef = VoyageChart.Load().Obstacles.Single(obstacle => obstacle.Id == ObservedReef);
        if (reef.Kind != VoyageObstacleKind.BreathingReef)
            throw new InvalidDataException($"The observed reef {ObservedReef} must use its breathing reef layout.");
        ReadReef(reef, proxy: true, add);
        ReadReef(reef, proxy: false, add);
        foreach (string island in new[] { "watch_station", "legacy_watch", "kittiwake" })
        foreach (string tier in new[] { "far", "mid" })
            ReadScene($"{Hlod}{island}_{tier}.scn", add);
        ReadScene(LegacyCoast, add);
        ReadScene(KittiwakeCoast, add);
        foreach (string path in StructurePaths()) ReadStructure(path, add);
        ReadScene(Legacy + "facilities.tscn", add);
        ReadScene(Legacy + "lighthouse.tscn", add);
        ReadRunoff(add);
        ReadLeviathan(add);
    }

    private static IEnumerable<string> StructurePaths() =>
        VoyageChart.Load().Obstacles.Where(obstacle => obstacle.IsMegastructure)
            .SelectMany(obstacle => new[] { VoyageStructureKit.VisualScenePath(obstacle, true),
                VoyageStructureKit.VisualScenePath(obstacle, false) }).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal);

    private static void ReadScene(string path, AddSurface add) =>
        ReadScene(ShaderProgramBake.Require<PackedScene>(path), path, add);

    private static void ReadScene(PackedScene scene, string path, AddSurface add)
    {
        var root = scene.Instantiate();
        try
        {
            if (root is LegacyWatchCoast coast) coast.PopulateBakedSections();
            ReadNode(root, path, add);
        }
        finally { root.Free(); }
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

    private static void ReadStructure(string path, AddSurface add)
    {
        var root = ShaderProgramBake.Require<PackedScene>(path).Instantiate<Node3D>();
        try
        {
            ReadNode(root, path, add);
            var capture = VoyageStructureReflection.CreateCaptureMaterial();
            foreach (var child in root.GetChildren())
            {
                if (child is not MeshInstance3D { Mesh: { } mesh } sector)
                    throw new InvalidDataException($"Expected a baked reflection sector in {path}.");
                sector.GIMode = GeometryInstance3D.GIModeEnum.Disabled;
                sector.CastShadow = GeometryInstance3D.ShadowCastingSetting.Off;
                for (int surface = 0; surface < mesh.GetSurfaceCount(); surface++)
                    add(new(path, sector, Target: Attachment.StructureReflection), mesh, surface, capture);
            }
        }
        finally { root.Free(); }
    }

    private static void ReadRunoff(AddSurface add)
    {
        var sample = RegionalGraphicsSources.RunoffSample().CreateProbe();
        try { ReadNode(sample, VoyagePipelineMaterials.Runoff, add); }
        finally { sample.Free(); }
    }

    private static void ReadLeviathan(AddSurface add)
    {
        var root = VoyageLeviathanVisuals.CreatePipelineSources(LeviathanMeshBuilder.Build());
        try { ReadNode(root, VoyageLeviathanVisuals.SkinShader, add); }
        finally { root.Free(); }
    }

    internal static FogVolume ReadSearchlight()
    {
        var boat = ShaderProgramBake.Require<PackedScene>(BoatScene).Instantiate<Node3D>();
        try
        {
            var beam = boat.GetNode<SpotLight3D>("Deck/Searchlight");
            var volume = beam.GetNode<FogVolume>("Scatter");
            if (volume.Material is not ShaderMaterial material || material.Shader?.ResourcePath != VoyagePipelineMaterials.Searchlight)
                throw new InvalidDataException("The helm probe requires the survey boat's fog material.");
            return new FogVolume { Shape = volume.Shape, Size = Vector3.One * beam.SpotRange, Material = material };
        }
        finally { boat.Free(); }
    }

    private static void ReadNode(Node node, string location, AddSurface add)
    {
        if (node is Viewport) return;
        if (node is StationDetailModel { IsLoaded: false } detail) ReadDetail(detail, location, add);
        if (node is MeshInstance3D { Layers: > 0, Mesh: { } mesh } visual)
        {
            bool skinned = visual.Skin != null;
            for (int surface = 0; surface < mesh.GetSurfaceCount(); surface++)
                AddMaterialPasses(new(location, visual, Skinned: skinned, SkinUv: HasSkinUv(mesh, surface)),
                    mesh, surface, visual.GetActiveMaterial(surface), add);
        }
        if (node is MultiMeshInstance3D { Layers: > 0, Multimesh: { Mesh: { } model } batch } instanced)
            for (int surface = 0; surface < model.GetSurfaceCount(); surface++)
                AddMaterialPasses(new(location, instanced, batch), model, surface,
                    instanced.MaterialOverride ?? model.SurfaceGetMaterial(surface), add);
        foreach (var child in node.GetChildren()) ReadNode(child, location, add);
    }

    private static void ReadDetail(StationDetailModel detail, string location, AddSurface add)
    {
        string path = detail.ModelPath;
        if (string.IsNullOrWhiteSpace(path)) throw new InvalidDataException($"Missing detail model for {location}/{detail.Name}.");
        var model = detail.InstantiateModel(ShaderProgramBake.Require<PackedScene>(path));
        try { ReadNode(model, location, add); }
        finally { model.Free(); }
    }

    private static void AddMaterialPasses(Source source, Mesh mesh, int surface, Material material, AddSurface add)
    {
        void Add(Material pass) => add(source, mesh, surface, pass);
        AddPasses(material, Add);
        if (mesh.SurfaceGetMaterial(surface) is { } baseMaterial && baseMaterial != material)
            AddPasses(baseMaterial, Add);
        AddPasses(source.Geometry.MaterialOverlay, Add);
    }

    private static bool HasSkinUv(Mesh mesh, int surface) =>
        mesh is ArrayMesh array && (array.SurfaceGetFormat(surface) & SkinUv) == SkinUv;

    private static void AddPasses(Material material, Action<Material> add)
    {
        for (var pass = material; pass != null; pass = pass.NextPass)
            if (pass is BaseMaterial3D or ShaderMaterial) add(pass);
    }
}
#endif
