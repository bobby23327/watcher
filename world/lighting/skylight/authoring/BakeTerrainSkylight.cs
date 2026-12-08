using Godot;
using System;
using System.Threading.Tasks;

public partial class BakeTerrainSkylight : SceneTree
{
    public override void _Initialize() => Callable.From(Run).CallDeferred();

    private async void Run()
    {
        try
        {
            var args = OS.GetCmdlineUserArgs();
            if (args.Length is < 1 or > 2)
                throw new ArgumentException("Pass -- <terrain scene path> [<visibility output path>].");
            await Bake(args);
            Quit();
        }
        catch (Exception failure)
        {
            GD.PushError(failure.ToString());
            Quit(1);
        }
    }

    private async Task Bake(string[] args)
    {
        string path = args[0];
        var packed = ResourceLoader.Load<PackedScene>(path)
            ?? throw new ArgumentException($"Cannot load terrain scene {path}.");
        var scene = packed.Instantiate<Node3D>();
        var setup = scene.GetNode<TerrainSkylight>("TerrainSkylight");
        string destination = args.Length == 2 ? args[1] : setup.Data?.ResourcePath;
        if (string.IsNullOrWhiteSpace(destination) || !destination.StartsWith("res://", StringComparison.Ordinal) ||
            !destination.EndsWith(".res", StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Set a res:// output .res path on the first bake.");
        setup.Baking = true;
        Root.AddChild(scene);
        foreach (var mesh in setup.Resolve(setup.OccluderRoots)) AddOccluder(mesh);
        await ToSignal(this, SignalName.PhysicsFrame);
        await ToSignal(this, SignalName.PhysicsFrame);
        using var visibility = new SkylightVisibility(Root.World3D.DirectSpaceState);
        var data = SkylightAtlas.Bake(setup, visibility);
        var result = ResourceSaver.Save(data, destination, ResourceSaver.SaverFlags.Compress);
        if (result != Error.Ok) throw new InvalidOperationException($"Could not save {destination}: {result}.");
        GD.Print($"Saved {destination} ({data.VisibilityAtlas.GetSize()}, {data.Charts.Count} charts).");
        scene.Free();
    }

    private static void AddOccluder(MeshInstance3D mesh)
    {
        var shape = mesh.Mesh?.CreateTrimeshShape()
            ?? throw new InvalidOperationException($"Skylight occluder {mesh.GetPath()} needs triangle geometry.");
        shape.BackfaceCollision = true;
        var body = new StaticBody3D { CollisionLayer = SkylightVisibility.OccluderLayer, CollisionMask = 0 };
        body.AddChild(new CollisionShape3D { Shape = shape });
        mesh.AddChild(body);
    }
}
