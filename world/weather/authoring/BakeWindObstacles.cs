using Godot;
using System;

public partial class BakeWindObstacles : ResourceBake
{
    private const float SurveyTop = 80;
    private const float SurveyFloor = 0;
    private const float SweepRadius = 1.15f;
    private Node3D _coast;

    protected override void Bake()
    {
        var station = GD.Load<PackedScene>("res://world/watch_station.tscn").Instantiate();
        _coast = new Node3D();
        foreach (string site in new[] { "BasaltIsland", "Harbour", "Instruments", "LighthouseSite" })
        {
            var branch = station.GetNode<Node3D>(site);
            branch.Owner = null;
            station.RemoveChild(branch);
            _coast.AddChild(branch);
        }
        station.Free();
        Root.AddChild(_coast);
        foreach (Node node in _coast.FindChildren("*", "", true, false))
            node.SetProcess(false);
        // Let Jolt register the generated bridge, vegetation and station colliders.
        PhysicsFrame += WaitForGeometry;
    }

    private void WaitForGeometry()
    {
        PhysicsFrame -= WaitForGeometry;
        PhysicsFrame += SaveSurvey;
    }

    private void SaveSurvey()
    {
        PhysicsFrame -= SaveSurvey;
        try
        {
            using var image = Measure(_coast.GetWorld3D().DirectSpaceState);
            if (image.GetPixel(WindEffects.ObstacleMapSide / 2, WindEffects.ObstacleMapSide / 2).R < 35f)
                throw new InvalidOperationException("The wind survey did not find the lighthouse roof.");
            var saved = ResourceSaver.Save(image, WindEffects.ObstacleMapPath, ResourceSaver.SaverFlags.Compress);
            if (saved != Error.Ok) throw new InvalidOperationException($"Cannot save the wind obstacle map ({saved}).");
            GD.Print($"Baked {image.GetWidth()} × {image.GetHeight()} wind clearance columns.");
            Quit();
        }
        catch (Exception failure)
        {
            GD.PushError(failure.ToString());
            Quit(1);
        }
    }

    private static Image Measure(PhysicsDirectSpaceState3D space)
    {
        const int side = WindEffects.ObstacleMapSide;
        const float cell = WindEffects.ObstacleCellMeters;
        var heights = new Half[side * side];
        using var sphere = new SphereShape3D { Radius = SweepRadius };
        using var cast = new PhysicsShapeQueryParameters3D { Shape = sphere, Motion = Vector3.Down * (SurveyTop - SurveyFloor) };
        for (int z = 0; z < side; z++)
        for (int x = 0; x < side; x++)
        {
            var center = new Vector3((x + 0.5f - side / 2) * cell, SurveyTop, (z + 0.5f - side / 2) * cell);
            cast.Transform = new Transform3D(Basis.Identity, center);
            float safe = space.CastMotion(cast)[0];
            heights[z * side + x] = (Half)(SurveyTop + cast.Motion.Y * safe);
        }
        return Image.CreateFromData(side, side, false, Image.Format.Rh,
            System.Runtime.InteropServices.MemoryMarshal.AsBytes(heights.AsSpan()).ToArray());
    }
}
