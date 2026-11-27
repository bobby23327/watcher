using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Watcher.Domain.Coast;

public partial class BakeCoastalBed : ResourceBake
{
    private const string DefaultDefinition = "res://world/weather/authoring/island_bake.tres";
    private const float OffshoreBlendM = 14.0f;
    private const float MinimumArea = 0.000001f;
    private const int OffshoreShoulderPower = 5;
    private const float ShoreBlendM = 10f;
    private const float ShoreSmoothingSigmaM = 5f;
    private const int KernelHalfWidth = 15;
    private CoastBakeDefinition _plan;
    private CoastSurveyGrid _grid;
    private float[] _depths;
    private bool[] _rock;

    protected override void Bake()
    {
        string[] arguments = OS.GetCmdlineUserArgs();
        if (arguments.Length > 1) throw new ArgumentException("Pass a single coast bake definition path.");
        _plan = GD.Load<CoastBakeDefinition>(arguments.Length == 1 ? arguments[0] : DefaultDefinition)
            ?? throw new ArgumentException("Missing coast bake definition.");
        ArgumentNullException.ThrowIfNull(_plan.Terrain);
        SurveyGrid(_plan.Grid);
        SaveSurvey();
        SurveyGrid(_plan.TidalGrid);
        SaveTidalSurvey();
        if (_plan.SedimentShelf != null || _plan.RockWaterlineMeshes.Length > 0) BakeRockWaterlines.Save(_plan);
        GD.Print($"Baked {_plan.Grid.Size} soundings and {_plan.TidalGrid.Size} tidal elevations and barriers.");
        Quit();
    }

    private void SurveyGrid(CoastSurveyGrid grid)
    {
        ArgumentNullException.ThrowIfNull(grid);
        _grid = grid;
        _grid.Validate();
        _depths = new float[checked(_grid.Size.X * _grid.Size.Y)];
        _rock = new bool[_depths.Length];
        Array.Fill(_depths, float.PositiveInfinity);
        if (_plan.SedimentShelf != null) SurveyRockVolumes();
        else SurveyIsland();
    }

    private void SaveSurvey()
    {
        float[] distance = BakeShoreDistance();
        using var image = MakeImage(distance);
        using var shore = Image.CreateEmpty(_grid.Size.X, _grid.Size.Y, false, Image.Format.Rh);
        for (int i = 0; i < distance.Length; i++)
            shore.SetPixel(i % _grid.Size.X, i / _grid.Size.X, new Color(distance[i], 0, 0));
        SaveImage(image, _plan.SoundingsPath);
        SaveImage(shore, _plan.ShoreDistancePath);
    }

    private void SaveTidalSurvey()
    {
        int width = _grid.Size.X, height = _grid.Size.Y;
        var terrain = new float[checked(width * height)];
        using var elevations = Image.CreateEmpty(width, height, false, Image.Format.Rh);
        for (int i = 0; i < terrain.Length; i++)
        {
            terrain[i] = (float)(Half)(-_depths[i]);
            bool edge = i < width || i >= terrain.Length - width || i % width == 0 || i % width == width - 1;
            if (edge && terrain[i] >= 0)
                throw new InvalidOperationException($"Tidal grid boundary at {World(i % width, i / width)} crosses dry land.");
            elevations.SetPixel(i % width, i / width, new Color(terrain[i], 0, 0));
        }
        var flood = CoastalFlood.Bake(width, height, terrain);
        using var image = Image.CreateEmpty(width, height, false, Image.Format.Rgh);
        for (int i = 0; i < terrain.Length; i++)
            image.SetPixel(i % width, i / width, new Color(flood.Barrier[i], flood.PitDepth[i], 0));
        SaveImage(elevations, _plan.TidalTerrainPath);
        SaveImage(image, _plan.TidalBarriersPath);
    }

    private static void SaveImage(Image image, string path)
    {
        var error = ResourceSaver.Save(image, path, ResourceSaver.SaverFlags.Compress);
        if (error != Error.Ok) throw new InvalidOperationException($"Could not save {path} ({error}).");
    }

    private void SurveyRockVolumes()
    {
        var shelf = _plan.SedimentShelf.GetFaces();
        if (shelf.Length == 0) throw new InvalidOperationException("The sediment shelf contains no faces.");
        for (int i = 0; i < shelf.Length; i += 3)
            RasterizeTriangle(shelf[i], shelf[i + 1], shelf[i + 2], (cell, y, _) => RecordDepth(cell, -y, false));
        var columns = new BedrockColumns(_depths.Length);
        foreach (var face in BakeRockWaterlines.ReadFaces(_plan))
            RasterizeTriangle(face.A, face.B, face.C, columns.Record);
        columns.Resolve(_depths, _rock);
    }

    private void SurveyIsland()
    {
        var island = _plan.Terrain.Instantiate<Node3D>();
        try
        {
            foreach (var path in _plan.SedimentSurfaces) RasterizeCollider(island, path, false);
            foreach (var path in _plan.RockSurfaces) RasterizeCollider(island, path, true);
        }
        finally
        {
            island.Free();
        }
    }

    private void RasterizeCollider(Node3D island, NodePath path, bool hardBed)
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
            RasterizeTriangle(transform * vertices[i], transform * vertices[i + 1], transform * vertices[i + 2],
                (cell, y, _) => RecordDepth(cell, -y, hardBed));
    }

    private void RasterizeTriangle(Vector3 a, Vector3 b, Vector3 c, Action<int, float, int> record)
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
        high = high.Min(_grid.Size - Vector2I.One);
        for (int z = low.Y; z <= high.Y; z++)
        for (int x = low.X; x <= high.X; x++)
        {
            var delta = World(x, z) - origin;
            float u = delta.Cross(ac) / area, v = ab.Cross(delta) / area;
            if (u >= 0 && v >= 0 && u + v <= 1)
                record(z * _grid.Size.X + x, a.Y + u * (b.Y - a.Y) + v * (c.Y - a.Y), Math.Sign(area));
        }
    }

    private void RecordDepth(int index, float depth, bool hardBed)
    {
        if (depth >= _depths[index])
            return;
        _depths[index] = depth;
        _rock[index] = hardBed;
    }

    private Image MakeImage(float[] distance)
    {
        var riseWeights = BakeRiseWeights(distance);
        var image = Image.CreateEmpty(_grid.Size.X, _grid.Size.Y, false, Image.Format.Rgbah);
        for (int z = 0; z < _grid.Size.Y; z++)
        for (int x = 0; x < _grid.Size.X; x++)
        {
            int index = z * _grid.Size.X + x;
            if (!float.IsFinite(_depths[index]))
                throw new InvalidOperationException($"No surveyed bed at {World(x, z)}.");
            var margins = new Vector2I(x, z).Min(_grid.Size - new Vector2I(x, z) - Vector2I.One);
            float edge = Mathf.Min(margins.X, margins.Y) * _grid.CellMeters;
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
        for (int z = 0; z < _grid.Size.Y; z++)
        for (int x = 0; x < _grid.Size.X; x++)
        {
            int index = z * _grid.Size.X + x;
            var point = World(x, z);
            if (x + 1 < _grid.Size.X) AddCrossing(crossings, point, Vector2.Right, _depths[index], _depths[index + 1]);
            if (z + 1 < _grid.Size.Y) AddCrossing(crossings, point, Vector2.Down, _depths[index], _depths[index + _grid.Size.X]);
        }
        if (crossings.Count == 0) throw new InvalidOperationException("The coastal survey contains no shoreline.");
        return crossings;
    }

    private void AddCrossing(List<Vector2> crossings, Vector2 point, Vector2 axis, float from, float to)
    {
        if ((from > 0) == (to > 0)) return;
        crossings.Add(point + axis * (_grid.CellMeters * from / (from - to)));
    }

    private float[] BakeShoreDistance()
    {
        var crossings = ShorelineCrossings();
        var distance = new float[_depths.Length];
        var size = _grid.Size;
        var halfIntervals = (Vector2)(size - Vector2I.One) * 0.5f;
        var center = _grid.CenterMeters;
        float cellMeters = _grid.CellMeters;
        Parallel.For(0, size.Y, z => BakeDistanceRow(z, size.X, halfIntervals, center, cellMeters, crossings, _depths, distance));
        return distance;
    }

    private static void BakeDistanceRow(int z, int width, Vector2 halfIntervals, Vector2 center, float cellMeters,
        List<Vector2> crossings, float[] depths, float[] distance)
    {
        int row = z * width;
        for (int x = 0; x < width; x++)
        {
            var point = (new Vector2(x, z) - halfIntervals) * cellMeters + center;
            float nearestSquared = float.PositiveInfinity;
            foreach (var crossing in crossings)
                nearestSquared = Mathf.Min(nearestSquared, point.DistanceSquaredTo(crossing));
            distance[row + x] = Mathf.Sqrt(nearestSquared) * Mathf.Sign(depths[row + x]);
        }
    }

    private float[] BakeRiseWeights(float[] distance)
    {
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

    private float[] BlurDistance(float[] source, bool horizontal)
    {
        var kernel = new float[2 * KernelHalfWidth + 1];
        float sum = 0;
        for (int k = -KernelHalfWidth; k <= KernelHalfWidth; k++)
        {
            float offset = k * _grid.CellMeters / ShoreSmoothingSigmaM;
            kernel[k + KernelHalfWidth] = Mathf.Exp(-0.5f * offset * offset);
            sum += kernel[k + KernelHalfWidth];
        }
        var result = new float[source.Length];
        var size = _grid.Size;
        Parallel.For(0, size.Y, z => BlurRow(z, size, source, result, kernel, sum, horizontal));
        return result;
    }

    private static void BlurRow(int z, Vector2I size, float[] source, float[] result, float[] kernel, float sum, bool horizontal)
    {
        int row = z * size.X;
        for (int x = 0; x < size.X; x++)
        {
            float total = 0;
            for (int k = -KernelHalfWidth; k <= KernelHalfWidth; k++)
            {
                int sample = horizontal
                    ? row + Mathf.Clamp(x + k, 0, size.X - 1)
                    : Mathf.Clamp(z + k, 0, size.Y - 1) * size.X + x;
                total += source[sample] * kernel[k + KernelHalfWidth];
            }
            result[row + x] = total / sum;
        }
    }

    private Vector2 Grid(Vector2 point) => (point - _grid.CenterMeters) / _grid.CellMeters + (Vector2)(_grid.Size - Vector2I.One) * 0.5f;

    private Vector2 World(int x, int z) =>
        (new Vector2(x, z) - (Vector2)(_grid.Size - Vector2I.One) * 0.5f) * _grid.CellMeters + _grid.CenterMeters;
}
