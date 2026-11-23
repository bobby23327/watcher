using Godot;
using System;

public partial class BakeCoastalBed : ResourceBake
{
    private const string IslandScene = "res://world/island/island.tscn";
    private const float OffshoreBlendM = 14.0f;
    private const float MinimumArea = 0.000001f;
    private readonly float[] _depths = new float[CoastalBathymetry.Side * CoastalBathymetry.Side];
    private readonly bool[] _rock = new bool[CoastalBathymetry.Side * CoastalBathymetry.Side];

    protected override void Bake()
    {
        Array.Fill(_depths, float.PositiveInfinity);
        SurveyIsland();
        using var image = MakeImage();
        var result = ResourceSaver.Save(image, CoastalBathymetry.ResourcePath, ResourceSaver.SaverFlags.Compress);
        if (result != Error.Ok)
            throw new InvalidOperationException($"Bathymetry save failed ({result}).");
        GD.Print($"Baked {CoastalBathymetry.Side} × {CoastalBathymetry.Side} coastal soundings from terrain collisions.");
        Quit();
    }

    private void SurveyIsland()
    {
        var scene = GD.Load<PackedScene>(IslandScene) ?? throw new InvalidOperationException("No island for the coastal survey.");
        var island = scene.Instantiate<Node3D>();
        try
        {
            RasterizeCollider(island, "Littoral/ContinentalShelf/WalkableBed/Bathymetry", false);
            RasterizeCollider(island, "Littoral/BasaltTalus/BoulderBody/RockFaces", true);
            RasterizeCollider(island, "CliffCollision/CliffFacesAndCaps", true);
            RasterizeCollider(island, "Satellite/RockCollision/JointedCliffs", true);
        }
        finally
        {
            island.Free();
        }
    }

    private void RasterizeCollider(Node3D island, string path, bool hardBed)
    {
        var collider = island.GetNode<CollisionShape3D>(path);
        if (collider.Shape is not ConcavePolygonShape3D mesh)
            throw new InvalidOperationException($"Missing triangular seabed collider at {path}.");
        var vertices = mesh.GetFaces();
        if (vertices.Length == 0 || vertices.Length % 3 != 0)
            throw new InvalidOperationException($"Invalid bathymetry triangles at {path}.");
        var transform = Transform3D.Identity;
        for (Node3D node = collider; node != island; node = node.GetParentNode3D())
            transform = node.Transform * transform;
        for (int i = 0; i < vertices.Length; i += 3)
            RasterizeTriangle(transform * vertices[i], transform * vertices[i + 1], transform * vertices[i + 2], hardBed);
    }
    private void RasterizeTriangle(Vector3 a, Vector3 b, Vector3 c, bool hardBed)
    {
        var origin = new Vector2(a.X, a.Z);
        var ab = new Vector2(b.X - a.X, b.Z - a.Z);
        var ac = new Vector2(c.X - a.X, c.Z - a.Z);
        float area = ab.Cross(ac);
        if (Mathf.Abs(area) < MinimumArea)
            return;
        var low = (Vector2I)Grid(origin.Min(origin + ab).Min(origin + ac)).Ceil();
        var high = (Vector2I)Grid(origin.Max(origin + ab).Max(origin + ac)).Floor();
        low = low.Max(Vector2I.Zero);
        high = high.Min(Vector2I.One * (CoastalBathymetry.Side - 1));
        for (int z = low.Y; z <= high.Y; z++)
        for (int x = low.X; x <= high.X; x++)
        {
            var delta = World(x, z) - origin;
            float u = delta.Cross(ac) / area, v = ab.Cross(delta) / area;
            if (u >= 0 && v >= 0 && u + v <= 1)
                RecordDepth(z * CoastalBathymetry.Side + x, -(a.Y + u * (b.Y - a.Y) + v * (c.Y - a.Y)), hardBed);
        }
    }

    private void RecordDepth(int index, float depth, bool hardBed)
    {
        if (depth >= _depths[index])
            return;
        _depths[index] = depth;
        _rock[index] = hardBed;
    }

    private Image MakeImage()
    {
        var image = Image.CreateEmpty(CoastalBathymetry.Side, CoastalBathymetry.Side, false, Image.Format.Rgh);
        for (int z = 0; z < CoastalBathymetry.Side; z++)
        for (int x = 0; x < CoastalBathymetry.Side; x++)
        {
            int index = z * CoastalBathymetry.Side + x;
            if (!float.IsFinite(_depths[index]))
                throw new InvalidOperationException($"No surveyed bed at {World(x, z)}.");
            var point = World(x, z).Abs();
            float edge = CoastalBathymetry.HalfExtentM - CoastalBathymetry.CellM * 0.5f - Mathf.Max(point.X, point.Y);
            float surveyed = Mathf.SmoothStep(0, OffshoreBlendM, edge);
            float normalized = Mathf.Clamp(Mathf.InverseLerp(CoastalBathymetry.MinDepthM, CoastalBathymetry.OffshoreDepthM, _depths[index]), 0, 1);
            image.SetPixel(x, z, new Color(Mathf.Lerp(1, normalized, surveyed), _rock[index] ? surveyed : 0, 0));
        }
        return image;
    }

    private static Vector2 Grid(Vector2 point) => point / CoastalBathymetry.CellM + Vector2.One * ((CoastalBathymetry.Side - 1) * 0.5f);

    private static Vector2 World(int x, int z) =>
        (new Vector2(x, z) - Vector2.One * ((CoastalBathymetry.Side - 1) * 0.5f)) * CoastalBathymetry.CellM;
}
