using Godot;
using System;
using System.Collections.Generic;

public partial class BakeCoastalBed : ResourceBake
{
    private const string IslandScene = "res://world/island/island.tscn";
    private const float OffshoreBlendM = 14.0f;
    private const float MinimumArea = 0.000001f;
    private const int OffshoreShoulderPower = 5;
    private const float ShoreBlendM = 10f;
    private const float ShoreSmoothingSigmaM = 5f;
    private const int KernelHalfWidth = 15;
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
        var riseWeights = BakeRiseWeights();
        var image = Image.CreateEmpty(CoastalBathymetry.Side, CoastalBathymetry.Side, false, Image.Format.Rgbah);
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
            // Waves use a clamped depth. Dry-land reflections need the full elevation of the same surface.
            image.SetPixel(x, z, new Color(Mathf.Lerp(1, normalized, surveyed), _rock[index] ? surveyed : 0, riseWeights[index], -_depths[index]));
        }
        return image;
    }

    private List<Vector2> ShorelineCrossings()
    {
        var crossings = new List<Vector2>();
        for (int z = 0; z < CoastalBathymetry.Side; z++)
        for (int x = 0; x < CoastalBathymetry.Side; x++)
        {
            int index = z * CoastalBathymetry.Side + x;
            var point = World(x, z);
            if (x + 1 < CoastalBathymetry.Side) AddCrossing(crossings, point, Vector2.Right, _depths[index], _depths[index + 1]);
            if (z + 1 < CoastalBathymetry.Side) AddCrossing(crossings, point, Vector2.Down, _depths[index], _depths[index + CoastalBathymetry.Side]);
        }
        if (crossings.Count == 0) throw new InvalidOperationException("The coastal survey contains no shoreline.");
        return crossings;
    }

    private static void AddCrossing(List<Vector2> crossings, Vector2 point, Vector2 axis, float from, float to)
    {
        if ((from > 0) == (to > 0)) return;
        crossings.Add(point + axis * (CoastalBathymetry.CellM * from / (from - to)));
    }

    private float[] BakeRiseWeights()
    {
        var crossings = ShorelineCrossings();
        var distance = new float[_depths.Length];
        for (int i = 0; i < distance.Length; i++)
        {
            var point = World(i % CoastalBathymetry.Side, i / CoastalBathymetry.Side);
            float nearestSquared = float.PositiveInfinity;
            foreach (var crossing in crossings)
                nearestSquared = Mathf.Min(nearestSquared, point.DistanceSquaredTo(crossing));
            distance[i] = Mathf.Sqrt(nearestSquared) * Mathf.Sign(_depths[i]);
        }
        // Round the ridge where two headlands are equally close, keeping the measured waterline pinned.
        var rounded = BlurDistance(BlurDistance(distance, true), false);
        for (int i = 0; i < distance.Length; i++)
        {
            float d = Mathf.Lerp(distance[i], rounded[i], Mathf.SmoothStep(0, ShoreBlendM, distance[i]));
            float t = Mathf.Clamp(d / CoastalBathymetry.OffshoreRiseReachM, 0, 1);
            rounded[i] = 1f - Mathf.Pow(1f - t * t, OffshoreShoulderPower);
        }
        return rounded;
    }

    private static float[] BlurDistance(float[] source, bool horizontal)
    {
        const int side = CoastalBathymetry.Side;
        var kernel = new float[2 * KernelHalfWidth + 1];
        float sum = 0;
        for (int k = -KernelHalfWidth; k <= KernelHalfWidth; k++)
        {
            float offset = k * CoastalBathymetry.CellM / ShoreSmoothingSigmaM;
            kernel[k + KernelHalfWidth] = Mathf.Exp(-0.5f * offset * offset);
            sum += kernel[k + KernelHalfWidth];
        }
        var result = new float[source.Length];
        for (int z = 0; z < side; z++)
        for (int x = 0; x < side; x++)
        {
            float total = 0;
            for (int k = -KernelHalfWidth; k <= KernelHalfWidth; k++)
            {
                int sample = horizontal ? z * side + Mathf.Clamp(x + k, 0, side - 1) : Mathf.Clamp(z + k, 0, side - 1) * side + x;
                total += source[sample] * kernel[k + KernelHalfWidth];
            }
            result[z * side + x] = total / sum;
        }
        return result;
    }

    private static Vector2 Grid(Vector2 point) => point / CoastalBathymetry.CellM + Vector2.One * ((CoastalBathymetry.Side - 1) * 0.5f);

    private static Vector2 World(int x, int z) =>
        (new Vector2(x, z) - Vector2.One * ((CoastalBathymetry.Side - 1) * 0.5f)) * CoastalBathymetry.CellM;
}
