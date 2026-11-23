using Godot;
using System;

public partial class BakeBeaconBounce : SceneTree
{
    private const string Folder = "res://world/lighting/bounce/";
    private const float ProbeBias = 0.9f, SurfaceNormalBias = 1.15f;

    public override void _Initialize() => Callable.From(BakeAndExit).CallDeferred();

    private void BakeAndExit()
    {
        try
        {
            Bake();
            Quit();
        }
        catch (Exception failure)
        {
            GD.PushError(failure.ToString());
            Quit(1);
        }
    }

    private void Bake()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new NotSupportedException("VoxelGI baking requires a Forward+ graphics device.");
        var geometry = new Node3D();
        var layout = GD.Load<PackedScene>(Folder + "bounce_volumes.tscn").Instantiate<Node3D>();
        Root.AddChild(geometry);
        Root.AddChild(layout);
        BounceSurfaces.Populate(geometry);
        foreach (VoxelGI volume in layout.GetChildren())
            BakeVolume(volume, geometry);
    }

    private static void BakeVolume(VoxelGI volume, Node3D geometry)
    {
        volume.Bake(geometry);
        var data = volume.Data ?? throw new InvalidOperationException($"No VoxelGI data for {volume.Name}.");
        var levels = data.GetLevelCounts();
        if (levels.Length == 0 || levels[^1] == 0)
            throw new InvalidOperationException($"Baking did not capture surfaces in {volume.Name}.");
        data.Bias = ProbeBias;
        data.NormalBias = SurfaceNormalBias;
        data.UseTwoBounces = false;
        var path = Folder + volume.Name + ".res";
        var result = ResourceSaver.Save(data, path, ResourceSaver.SaverFlags.Compress);
        if (result != Error.Ok)
            throw new InvalidOperationException($"Could not save {path}: {result}.");
        GD.Print($"{volume.Name}: {levels[^1]} occupied leaf cells, grid {data.GetOctreeSize()}.");
    }
}
