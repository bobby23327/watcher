using Godot;
using System;

public partial class BakeBeaconBounce : SceneTree
{
    private const string Folder = "res://world/lighting/bounce/";
    private const string Cliffs = "ColumnarCliffs";
    private const string Summit = "SummitShoulder";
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
        var selection = OS.GetCmdlineUserArgs();
        if (selection.Length > 1) throw new ArgumentException("Pass at most one VoxelGI node name.");
        if (selection.Length == 0 || selection[0] == Summit) BakeSummit();
        if (selection.Length == 1 && selection[0] == Summit) return;
        var geometry = new Node3D();
        var layout = GD.Load<PackedScene>(Folder + "bounce_volumes.tscn").Instantiate<Node3D>();
        Root.AddChild(geometry);
        Root.AddChild(layout);
        BounceSurfaces.Populate(geometry);
        if (selection.Length == 1)
            BakeVolume(layout.GetNode<VoxelGI>(selection[0]), geometry);
        else
            foreach (VoxelGI volume in layout.GetChildren()) BakeVolume(volume, geometry);
    }

    private void BakeSummit()
    {
        var geometry = new Node3D();
        var volume = GD.Load<PackedScene>(Folder + "summit_volume.tscn").Instantiate<VoxelGI>();
        Root.AddChild(geometry);
        Root.AddChild(volume);
        var island = GD.Load<PackedScene>("res://world/island/window_station/window_island.tscn").Instantiate<WindowStationIsland>();
        Root.AddChild(island);
        var bounds = new Aabb(volume.Position - volume.Size / 2f, volume.Size);
        BounceSurfaces.PopulateSummit(geometry, island, bounds);
        island.Free();
        BakeVolume(volume, geometry);
        geometry.Free();
        volume.Free();
    }

    private static void BakeVolume(VoxelGI volume, Node3D geometry)
    {
        volume.Bake(geometry);
        var data = volume.Data ?? throw new InvalidOperationException($"No VoxelGI data for {volume.Name}.");
        var levels = data.GetLevelCounts();
        if (levels.Length == 0 || levels[^1] == 0)
            throw new InvalidOperationException($"Baking did not capture surfaces in {volume.Name}.");
        if (volume.Name == Cliffs || volume.Name == Summit) LimitOutdoorOcclusion(data, levels);
        data.Bias = ProbeBias;
        data.NormalBias = SurfaceNormalBias;
        data.UseTwoBounces = false;
        var path = Folder + volume.Name + ".res";
        var result = ResourceSaver.Save(data, path, ResourceSaver.SaverFlags.Compress);
        if (result != Error.Ok)
            throw new InvalidOperationException($"Could not save {path}: {result}.");
        long bytes = data.GetDataCells().LongLength + data.GetOctreeCells().LongLength;
        long sdf = RenderingServer.VoxelGIGetDistanceField(data.GetRid()).LongLength;
        GD.Print($"{volume.Name}: {levels[^1]} occupied leaf cells, grid {data.GetOctreeSize()}, " +
            $"cell and octree buffers {bytes} bytes, signed-distance field {sdf} bytes.");
    }

    private static void LimitOutdoorOcclusion(VoxelGIData data, int[] levelCounts)
    {
        // Godot 4.7 packs position, RGBA, emission and normal in four 32-bit words per cell.
        const int CellBytes = 16, AlphaByte = 7;
        const float ContactWidthMeters = 0.55f, OpenSkyWidthMeters = 4.25f;
        var cells = data.GetDataCells();
        var toCell = data.GetToCellXform();
        float leafWidth = 1f / toCell.Basis.X.Length();
        int offset = 0;
        for (int level = 0; level < levelCounts.Length; level++)
        {
            int end = checked(offset + levelCounts[level] * CellBytes);
            float width = leafWidth * (1 << (levelCounts.Length - 1 - level));
            // Wide cones repeatedly count distant columns against the sky. Keep contact coverage and the independent lighting/SDF data.
            float coverage = 1f - Mathf.SmoothStep(ContactWidthMeters, OpenSkyWidthMeters, width);
            for (int alpha = offset + AlphaByte; alpha < end; alpha += CellBytes)
                cells[alpha] = (byte)Mathf.RoundToInt(cells[alpha] * coverage);
            offset = end;
        }
        if (offset != cells.Length) throw new InvalidOperationException("Unexpected Godot voxel cell layout.");
        var distanceField = RenderingServer.VoxelGIGetDistanceField(data.GetRid());
        data.Allocate(toCell, data.GetBounds(), data.GetOctreeSize(), data.GetOctreeCells(), cells, distanceField, levelCounts);
    }
}
