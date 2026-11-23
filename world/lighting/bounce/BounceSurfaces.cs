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
        AddArchitecture(stage, "res://world/lighthouse/lighthouse.tscn", TowerStructures);
        AddArchitecture(stage, "res://world/quarters/quarters.tscn", InteriorStructures);
    }

    private static void AddStone(Node3D stage, string name, Color pigment)
    {
        var stone = GD.Load<ArrayMesh>(IslandMeshes + name + ".res");
        var finish = new StandardMaterial3D { AlbedoColor = pigment.LinearToSrgb() };
        stage.AddChild(new MeshInstance3D { Mesh = stone, MaterialOverride = finish });
    }

    private static void AddArchitecture(Node3D stage, string scene, string[] paths)
    {
        var building = GD.Load<PackedScene>(scene).Instantiate<Node3D>();
        building.Position = Vector3.Up * TowerFoundation;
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
