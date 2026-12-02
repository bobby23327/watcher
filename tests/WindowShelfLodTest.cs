using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

public partial class WindowShelfLodTest : AsyncSceneTest
{
    private const string LittoralScene = "res://world/island/window_station/littoral.tscn";
    private const int TriangleCorners = 3;
    private const float NormalToleranceSquared = 1e-7f;
    private const float MaximumCoarseTriangleShare = 0.6f;

    private readonly record struct Sample(Vector3 Normal, Color Sediment);
    private readonly record struct Counts(int Sections, int WithLods, int Near, int Far)
    {
        public static Counts operator +(Counts a, Counts b) =>
            new(a.Sections + b.Sections, a.WithLods + b.WithLods, a.Near + b.Near, a.Far + b.Far);
    }

    protected override Task RunTest()
    {
        var littoral = GD.Load<PackedScene>(LittoralScene).Instantiate<Node3D>();
        Root.AddChild(littoral);
        try { CheckShelf(littoral.GetNode<WindowShelf>("ContinentalShelf")); }
        finally { littoral.Free(); }
        Quit();
        return Task.CompletedTask;
    }

    private static void CheckShelf(WindowShelf shelf)
    {
        var shape = shelf.GetNode<CollisionShape3D>("WalkableBed/Bathymetry").Shape;
        if (shape is not ConcavePolygonShape3D { BackfaceCollision: false } bed ||
            !bed.GetFaces().AsSpan().SequenceEqual(shelf.SurveyMesh.GetFaces()))
            throw new InvalidOperationException("The WATCH shelf collision differs from its surveyed triangles.");
        using var survey = shelf.SurveyMesh.SurfaceGetArrays(0);
        var samples = Samples(survey);
        Counts counts = default;
        foreach (MeshInstance3D section in shelf.FindChildren("*", "MeshInstance3D", true, false))
        {
            if (!WindowShelf.IsRenderSection(section)) continue;
            if (section.MaterialOverride != shelf.MaterialOverride)
                throw new InvalidOperationException($"{section.Name} lost the shared sediment material.");
            using var data = section.Mesh.SurfaceGetArrays(0);
            CheckSamples(section.Name, samples, Samples(data));
            counts += CheckLods(section, data[(int)Mesh.ArrayType.Index].AsInt32Array());
        }
        if (counts.WithLods == 0 || counts.Far >= counts.Near * MaximumCoarseTriangleShare)
            throw new InvalidOperationException($"The WATCH shelf retained too many distant triangles: {counts}.");
        GD.Print($"WATCH shelf: {counts.Sections} sections, {counts.WithLods} with LOD, {counts.Near} to {counts.Far} render triangles. " +
            $"Collision retains {bed.GetFaces().Length / TriangleCorners} surveyed triangles.");
    }

    private static Dictionary<Vector3, Sample> Samples(Godot.Collections.Array data)
    {
        var positions = data[(int)Mesh.ArrayType.Vertex].AsVector3Array();
        var normals = data[(int)Mesh.ArrayType.Normal].AsVector3Array();
        var colors = data[(int)Mesh.ArrayType.Color].AsColorArray();
        var samples = new Dictionary<Vector3, Sample>(positions.Length);
        for (int i = 0; i < positions.Length; i++) samples.Add(positions[i], new(normals[i], colors[i]));
        return samples;
    }

    private static void CheckSamples(StringName section, Dictionary<Vector3, Sample> survey, Dictionary<Vector3, Sample> render)
    {
        foreach (var (position, sample) in render)
            if (!survey.TryGetValue(position, out var expected) || sample.Sediment != expected.Sediment ||
                sample.Normal.DistanceSquaredTo(expected.Normal) > NormalToleranceSquared)
                throw new InvalidOperationException($"{section} changed the surveyed render sample at {position}.");
    }

    private static Counts CheckLods(MeshInstance3D section, int[] baseIndices)
    {
        var boundary = Boundary(baseIndices);
        using var importer = ImporterMesh.FromMesh(section.Mesh);
        int previous = baseIndices.Length;
        float previousError = 0f;
        int levels = importer.GetSurfaceLodCount(0);
        for (int i = 0; i < levels; i++)
        {
            var indices = importer.GetSurfaceLodIndices(0, i);
            float error = importer.GetSurfaceLodSize(0, i);
            if (indices.Length >= previous || error <= previousError || !boundary.SetEquals(Boundary(indices)))
                throw new InvalidOperationException($"Shelf section {section.Name} LOD {i + 1} changed a boundary or failed to reduce faces.");
            previous = indices.Length;
            previousError = error;
        }
        return new(1, levels > 0 ? 1 : 0, baseIndices.Length / TriangleCorners, previous / TriangleCorners);
    }

    private static HashSet<(int, int)> Boundary(int[] indices)
    {
        var incidences = new Dictionary<(int, int), int>();
        for (int i = 0; i < indices.Length; i += TriangleCorners)
            for (int corner = 0; corner < TriangleCorners; corner++)
            {
                int a = indices[i + corner], b = indices[i + (corner + 1) % TriangleCorners];
                var edge = (Math.Min(a, b), Math.Max(a, b));
                incidences[edge] = incidences.GetValueOrDefault(edge) + 1;
            }
        var boundary = new HashSet<(int, int)>();
        foreach (var (edge, count) in incidences)
        {
            if (count == 1) boundary.Add(edge);
            if (count > 2) throw new InvalidOperationException($"Non-manifold WATCH shelf edge {edge}.");
        }
        return boundary;
    }
}
