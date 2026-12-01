using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class BakeRockWaterlines : ResourceBake
{
    private const string DefaultPlan = "res://world/weather/authoring/island_bake.tres";
    internal readonly record struct Face(Vector3 A, Vector3 B, Vector3 C);

    protected override void Bake()
    {
        var args = OS.GetCmdlineUserArgs();
        if (args.Length > 1) throw new ArgumentException("Pass one coastal bake definition.");
        Save(GD.Load<CoastBakeDefinition>(args.Length == 0 ? DefaultPlan : args[0]));
        Quit();
    }

    internal static void Save(CoastBakeDefinition plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var grid = plan.TidalGrid ?? throw new ArgumentException("Rock waterlines require a tidal grid.");
        grid.Validate();
        var faces = ReadFaces(plan);
        var size = grid.Size;
        float cell = grid.CellMeters;
        var corner = grid.Bounds.Position;
        var occupancy = new RockVolumeCoverage(size, corner, cell);
        foreach (var face in faces) occupancy.Project(face.A, face.B, face.C);
        occupancy.Finish();
        int width = size.X * RockWaterlineField.Columns, height = size.Y * RockWaterlineField.Layers / RockWaterlineField.Columns;
        var pixels = new byte[checked(width * height * RockWaterlineField.Channels)];
        Parallel.For(0, RockWaterlineField.Layers, new ParallelOptions { MaxDegreeOfParallelism = 4 }, i =>
        {
            var slice = new RockSliceRaster(size, cell, corner);
            float y = RockWaterlineField.LowestM + i * RockWaterlineField.SliceStepM;
            foreach (var face in faces) Cut(slice, face, y);
            slice.Encode(pixels, i, occupancy);
        });
        using var atlas = Image.CreateFromData(width, height, false, Image.Format.Rgb8, pixels);
        var error = ResourceSaver.Save(atlas, plan.RockWaterlinePath, ResourceSaver.SaverFlags.Compress);
        if (error != Error.Ok) throw new InvalidOperationException($"Cannot save rock waterlines ({error}).");
        GD.Print($"Baked {faces.Count} visible basalt faces at {RockWaterlineField.Layers} water levels.");
    }

    internal static List<Face> ReadFaces(CoastBakeDefinition plan)
    {
        var island = plan.Terrain.Instantiate<Node3D>();
        var faces = new List<Face>();
        try
        {
            foreach (var model in RockMeshes(plan, island))
            {
                if (WindowShelf.IsRenderSection(model) || WindowRockSections.IsRenderSection(model)
                    || model.CastShadow == GeometryInstance3D.ShadowCastingSetting.ShadowsOnly) continue;
                var pose = Transform3D.Identity;
                for (Node3D node = model; node != island; node = node.GetParentNode3D()) pose = node.Transform * pose;
                var vertices = WindowShelf.SurveyGeometry(model).GetFaces();
                for (int i = 0; i < vertices.Length; i += 3)
                    faces.Add(new(pose * vertices[i], pose * vertices[i + 1], pose * vertices[i + 2]));
            }
        }
        finally { island.Free(); }
        if (faces.Count == 0) throw new ArgumentException("Select the visible basalt meshes for the rock survey.");
        return faces;
    }

    private static IEnumerable<MeshInstance3D> RockMeshes(CoastBakeDefinition plan, Node3D island) =>
        plan.SedimentShelf != null
            ? island.FindChildren("*", "MeshInstance3D", true, false).Cast<MeshInstance3D>()
            : plan.RockWaterlineMeshes.Select(island.GetNode<MeshInstance3D>);

    private static void Cut(RockSliceRaster raster, Face f, float y)
    {
        bool a = f.A.Y > y, b = f.B.Y > y, c = f.C.Y > y;
        if (a == b && b == c) return;
        var tip = a == b ? f.C : b == c ? f.A : f.B;
        var left = a == b ? f.A : b == c ? f.B : f.C;
        var right = a == b ? f.B : b == c ? f.C : f.A;
        Vector2 Cross(Vector3 vertex)
        {
            var p = tip.Lerp(vertex, (y - tip.Y) / (vertex.Y - tip.Y));
            return new(p.X, p.Z);
        }
        var start = Cross(left);
        var end = Cross(right);
        if (start != end) raster.Mark(tip.Y > y ? start : end, tip.Y > y ? end : start);
    }
}
