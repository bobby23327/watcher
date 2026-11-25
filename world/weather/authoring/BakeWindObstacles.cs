using Godot;
using System;
using System.Linq;

public partial class BakeWindObstacles : ResourceBake
{
    private Node3D _coast;
    private WindSurveyDefinition _survey;
    private string _output;

    protected override void Bake()
    {
        var args = OS.GetCmdlineUserArgs();
        if (args.Length > 2) throw new ArgumentException("Expected optional station scene and output image paths.");
        var path = args.Length == 0 ? "res://world/watch_station.tscn" : args[0];
        var scene = GD.Load<PackedScene>(path) ?? throw new InvalidOperationException($"Cannot load wind survey station {path}.");
        var station = scene.Instantiate<WatchStation>();
        try
        {
            station.Coast.Validate(station);
            _survey = station.Coast.WindSurvey;
            _output = args.Length == 2 ? args[1] : _survey.HeightsPath;
            _coast = CollectSurveyGeometry(station);
        }
        finally
        {
            station.Free();
        }
        Root.AddChild(_coast);
        foreach (Node node in _coast.FindChildren("*", "", true, false))
            node.SetProcess(false);
        // Let Jolt register the generated bridge, vegetation and station colliders.
        PhysicsFrame += WaitForGeometry;
    }

    private Node3D CollectSurveyGeometry(WatchStation station)
    {
        var branches = station.Coast.SurveyRoots;
        if (branches.Length == 0) throw new InvalidOperationException("Wind survey requires collision geometry.");
        foreach (var a in branches)
            foreach (var b in branches)
                if (a != b && a.IsAncestorOf(b))
                    throw new InvalidOperationException($"Overlapping wind survey roots {a.Name} and {b.Name}.");
        if (branches.Distinct().Count() != branches.Length)
            throw new InvalidOperationException("Wind survey contains a duplicate root.");
        var result = new Node3D();
        foreach (var branch in branches)
        {
            var transform = branch.Transform;
            for (var parent = branch.GetParent(); parent != station; parent = parent.GetParent())
                if (parent is Node3D spatial) transform = spatial.Transform * transform;
            branch.Owner = null;
            branch.Reparent(result, false);
            branch.Transform = transform;
        }
        return result;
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
            var saved = ResourceSaver.Save(image, _output, ResourceSaver.SaverFlags.Compress);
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

    private Image Measure(PhysicsDirectSpaceState3D space)
    {
        int side = _survey.GridSide;
        float cell = _survey.CellMeters;
        var heights = new Half[side * side];
        using var sphere = new SphereShape3D { Radius = _survey.SweepRadius };
        using var cast = new PhysicsShapeQueryParameters3D { Shape = sphere, Motion = Vector3.Down * (_survey.ElevationRange.Y - _survey.ElevationRange.X) };
        for (int z = 0; z < side; z++)
        for (int x = 0; x < side; x++)
        {
            var center = new Vector3((x + 0.5f - side * 0.5f) * cell, _survey.ElevationRange.Y, (z + 0.5f - side * 0.5f) * cell);
            cast.Transform = new Transform3D(Basis.Identity, center);
            float safe = space.CastMotion(cast)[0];
            heights[z * side + x] = safe < 1f ? (Half)(_survey.ElevationRange.Y + cast.Motion.Y * safe) : (Half)0;
        }
        return Image.CreateFromData(side, side, false, Image.Format.Rh,
            System.Runtime.InteropServices.MemoryMarshal.AsBytes(heights.AsSpan()).ToArray());
    }
}
