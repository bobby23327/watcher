using Godot;
using System;

internal static class BounceSurfaces
{
    private const float TowerFoundation = 22.0f;
    private const string IslandMeshes = "res://world/island/meshes/";
    private static readonly string[] Routes = { "north", "west", "east", "south", "dock" };
    private static readonly string[] TowerStructures =
        { "Shaft", "IronGallery", "LanternRoom", "Clockwork" };
    private static readonly string[] InteriorStructures = { "DeckFinishes", "Decks", "LanternControls" };

    public static void Populate(Node3D stage)
    {
        var basalt = GD.Load<ArrayMesh>(IslandMeshes + "basalt_columns.res");
        stage.AddChild(new MeshInstance3D { Mesh = BasaltBouncePigment.Project(basalt) });
        AddStone(stage, "tower_paving", TowerCourt.PavingTint);
        foreach (var route in Routes)
            AddStone(stage, route + "_treads", Walkway.Ashlar);
        var footing = new Transform3D(Basis.Identity, Vector3.Up * TowerFoundation);
        AddArchitecture(stage, "res://world/lighthouse/lighthouse.tscn", TowerStructures, footing);
        AddArchitecture(stage, "res://world/quarters/quarters.tscn", InteriorStructures, footing);
    }

    public static void PopulateSummit(Node3D stage, WindowStationIsland island, Aabb bounds)
    {
        var stone = new StandardMaterial3D { AlbedoColor = LimestonePigment(island.CliffStone) };
        var towerFromIsland = island.TowerPose.AffineInverse();
        // The bake omits transient wetness and vegetation. The rock and path contact faces use the actual patrol meshes.
        foreach (MeshInstance3D surface in island.FindChildren("*", "MeshInstance3D", true, false))
        {
            if (WindowShelf.IsRenderSection(surface) || WindowRockSections.IsRenderSection(surface)
                || surface.CastShadow == GeometryInstance3D.ShadowCastingSetting.ShadowsOnly) continue;
            var mesh = WindowShelf.SurveyGeometry(surface);
            var transform = towerFromIsland * StationTransform(surface);
            if (!bounds.Intersects(transform * mesh.GetAabb())) continue;
            var instance = new MeshInstance3D { Mesh = mesh, Transform = transform };
            if (surface.MaterialOverride == island.CliffStone) instance.MaterialOverride = stone;
            stage.AddChild(instance);
        }
        AddArchitecture(stage, "res://world/lighthouse/lighthouse.tscn", ["Shaft", "EntryPorch"], Transform3D.Identity);
    }

    private static Color LimestonePigment(ShaderMaterial finish)
    {
        const string parameter = "weathered_limestone";
        var tint = finish.GetShaderParameter(parameter);
        if (tint.VariantType == Variant.Type.Nil)
            tint = RenderingServer.ShaderGetParameterDefault(finish.Shader.GetRid(), parameter);
        if (tint.VariantType != Variant.Type.Color || tint.AsColor().Luminance <= 0f)
            throw new InvalidOperationException($"The summit bake requires the diffuse limestone color from {finish.Shader.ResourcePath}.");
        return tint.AsColor();
    }

    private static void AddStone(Node3D stage, string name, Color pigment)
    {
        var stone = GD.Load<ArrayMesh>(IslandMeshes + name + ".res");
        var finish = new StandardMaterial3D { AlbedoColor = pigment.LinearToSrgb() };
        stage.AddChild(new MeshInstance3D { Mesh = stone, MaterialOverride = finish });
    }

    private static void AddArchitecture(Node3D stage, string scene, string[] paths, Transform3D footing)
    {
        var building = GD.Load<PackedScene>(scene).Instantiate<Node3D>();
        building.Transform = footing;
        foreach (var node in building.FindChildren("*", "Node3D", true, false))
            if (node is StationDetailModel detail) detail.LoadImmediately();
        foreach (var path in paths)
            CopyStructure(building.GetNode<Node3D>(path), stage);
        building.Free();
    }

    private static void CopyStructure(Node3D structure, Node3D stage)
    {
        if (structure is MeshInstance3D rootMesh)
            CopyMesh(rootMesh, stage);
        foreach (MeshInstance3D instance in structure.FindChildren("*", "MeshInstance3D", true, false))
            CopyMesh(instance, stage);
    }

    private static void CopyMesh(MeshInstance3D source, Node3D stage)
    {
        var geometry = new ArrayMesh();
        for (int surface = 0; surface < source.Mesh.GetSurfaceCount(); surface++)
        {
            var finish = source.GetActiveMaterial(surface);
            if (BouncePigment.TransmitsLight(finish))
                continue;
            var pigment = BouncePigment.FromFinish(finish);
            geometry.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, source.Mesh.SurfaceGetArrays(surface));
            geometry.SurfaceSetMaterial(geometry.GetSurfaceCount() - 1, pigment);
        }
        if (geometry.GetSurfaceCount() > 0)
            stage.AddChild(new MeshInstance3D { Mesh = geometry, Transform = StationTransform(source) });
    }

    private static Transform3D StationTransform(Node3D node)
    {
        var transform = Transform3D.Identity;
        for (var part = node; part != null; part = part.GetParentNode3D())
            transform = part.Transform * transform;
        return transform;
    }
}
