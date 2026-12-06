using Godot;
using System;
using System.Threading.Tasks;

public partial class OceanGridWindingTest : AsyncSceneTest
{
    private const int StepsPerUnit = 100;
    private const float AreaFloor = 0.009f;
    private const float LimiterReadbackToleranceMeters = 0.003f;
    private const float TileOrbitToleranceMeters = 0.008f;
    private const float NegativeControlOrbitGain = 3f;
    private static readonly Vector2 Offshore = new(-868f, -864f);
    private const int TileColumns = 44;
    private const int TileRows = (OceanTileLayout.TileCount + TileColumns - 1) / TileColumns;
    private const int TileSide = OceanTileLayout.TileCells + 1;
    private const int TileVertices = TileSide * TileSide;
    private enum OrbitProbe { Limited, Unrestricted, Swell, Wind, Detail }
    private Ocean _sea;
    private ShaderMaterial _water, _probe;
    private SubViewport _field;
    private ImageTexture _instances;
    private readonly Vector2[] _vertices = new Vector2[OceanTileLayout.TileCount * TileVertices];
    private readonly OceanTileLayout.Cell[] _sources = new OceanTileLayout.Cell[OceanTileLayout.TileCount * TileVertices];
    private float _lowestGpuArea = 1f, _lowestCpuArea = 1f, _largestLimiterDelta;
    private float _largestTileOrbitDelta;
    private long _gpuTriangles, _cpuTriangles;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new NotSupportedException("The grid winding comparison needs Forward+.");
        SetUp();
        PublishWave(Offshore, 31.371f, Vector2.Right);
        await CheckNegativeControl();
        for (int step = 0; step <= 2 * StepsPerUnit; step++)
        {
            await CheckWinding((float)step / StepsPerUnit, step % StepsPerUnit == 0);
            if (step % 50 == 0) GD.Print($"Checked through {(float)step / StepsPerUnit:F2}×, minimum GPU area ratio {_lowestGpuArea:F5}.");
        }
        PublishWave(Offshore + new Vector2(28f, -43f), 36.371f, Vector2.Right);
        await CheckWinding(2f, true);
        PublishWave(new Vector2(93f, -103f), 41.75f, Vector2.Zero);
        foreach (float steepness in new[] { 0f, 1f, 2f }) await CheckWinding(steepness, true);
        GD.Print($"Grid winding: {_gpuTriangles:N0} GPU triangles, minimum area ratio {_lowestGpuArea:F5}; "
            + $"{_cpuTriangles:N0} CPU triangles, minimum {_lowestCpuArea:F5}; limiter parity {_largestLimiterDelta:F6} m, "
            + $"tile orbit parity {_largestTileOrbitDelta:F6} m.");
        _field.Free();
        _sea.Free();
        Quit();
    }

    private void SetUp()
    {
        _sea = OceanWaterline.Ocean.Instantiate<Ocean>();
        Root.AddChild(_sea);
        _sea.SetProcess(false);
        _sea.Hide();
        _sea.EnableVoyage();
        _sea.ConfigureVoyageSoundings(static _ => 250f);
        _water = (ShaderMaterial)_sea.MaterialOverride;
        var shader = GD.Load<Shader>("res://tests/ocean_grid_winding.gdshader");
        _field = FoamTransport.CreateField(new(TileColumns * TileSide, TileRows * TileSide), shader, out _probe);
        Root.AddChild(_field);
        _probe.SetShaderParameter("tile_side", TileSide);
        _probe.SetShaderParameter("ocean_tile_blend", _water.GetShaderParameter("ocean_tile_blend"));
    }

    private void PublishWave(Vector2 center, float clock, Vector2 weather)
    {
        _sea.SetSeaState(weather);
        _sea.SetAirVelocity(new(0f, weather.X > 0f ? 18f : 7f));
        _sea.RestoreVoyageWaveTime(clock - 2f);
        _sea.SetHillStrengthPreview(1f);
        _sea.CenterVoyageGridAt(center);
        for (int step = 0; step < 40; step++) _sea._Process(0.05);
        PublishTiles();
    }

    private void PublishTiles()
    {
        var entries = new float[TileColumns * TileRows * 4];
        for (int tile = 0; tile < OceanTileLayout.TileCount; tile++)
        {
            var data = _sea.Multimesh.GetInstanceCustomData(tile);
            int offset = tile * 4;
            entries[offset] = data.R;
            entries[offset + 1] = data.G;
            entries[offset + 2] = data.B;
            entries[offset + 3] = data.A;
            CacheTileSources(tile, new((int)data.R, (int)data.G), (int)data.A - 1);
        }
        var bytes = new byte[entries.Length * sizeof(float)];
        Buffer.BlockCopy(entries, 0, bytes, 0, bytes.Length);
        using var image = Image.CreateFromData(TileColumns, TileRows, false, Image.Format.Rgbaf, bytes);
        if (_instances == null) _instances = ImageTexture.CreateFromImage(image);
        else _instances.Update(image);
        _probe.SetShaderParameter("tile_instances", _instances);
    }

    private void CacheTileSources(int tile, Vector2I origin, int level)
    {
        var first = new OceanTileLayout.Cell(origin, level);
        for (int z = 0; z < TileSide; z++)
        for (int x = 0; x < TileSide; x++)
            _sources[tile * TileVertices + z * TileSide + x] = first.At(new(x, z));
    }

    private async Task CheckNegativeControl()
    {
        SetProbeSteepness(2f);
        using var raw = await Sample(OrbitProbe.Unrestricted, NegativeControlOrbitGain);
        ReadGpuVertices(raw);
        var (minimum, invalid) = MeasureTriangles(0f);
        if (invalid == 0) throw new InvalidOperationException($"The unrestricted stress grid did not fold, minimum area ratio {minimum:F5}.");
        GD.Print($"Unrestricted storm stress grid: {invalid} folded triangles, minimum area ratio {minimum:F5}.");
    }

    private async Task CheckWinding(float steepness, bool compareCpu)
    {
        SetProbeSteepness(steepness);
        using var image = await Sample(OrbitProbe.Limited);
        ReadGpuVertices(image);
        _lowestGpuArea = Mathf.Min(_lowestGpuArea, RequireWinding(steepness, "GPU"));
        _gpuTriangles += OceanTileLayout.TriangleCount;
        if (!compareCpu) return;
        using var swell = await Sample(OrbitProbe.Swell);
        using var wind = await Sample(OrbitProbe.Wind);
        using var detail = await Sample(OrbitProbe.Detail);
        CompareLimiter(swell, wind, detail);
        ReadCpuVertices();
        _lowestCpuArea = Mathf.Min(_lowestCpuArea, RequireWinding(steepness, "CPU"));
        _cpuTriangles += OceanTileLayout.TriangleCount;
    }

    private void SetProbeSteepness(float steepness)
    {
        var config = (OceanHillConfig)_sea.HillConfig.Duplicate();
        config.WaveSteepness = steepness;
        _sea.ApplyHillConfig(config);
        foreach (string name in OceanWaterline.MaterialInputs)
            _probe.SetShaderParameter(name, _water.GetShaderParameter(name));
    }

    private async Task<Image> Sample(OrbitProbe mode, float orbitGain = 1f)
    {
        _probe.SetShaderParameter("orbit_probe", (int)mode);
        _probe.SetShaderParameter("orbit_gain", orbitGain);
        _field.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        return _field.GetTexture().GetImage();
    }

    private void ReadGpuVertices(Image image)
    {
        for (int index = 0; index < _vertices.Length; index++)
        {
            Color orbit = ReadOrbit(image, index);
            _vertices[index] = OceanTileLayout.Position(_sources[index].Index) + new Vector2(orbit.R, orbit.G);
        }
    }

    private static Color ReadOrbit(Image image, int index)
    {
        int tile = index / TileVertices, vertex = index % TileVertices;
        return image.GetPixel(tile % TileColumns * TileSide + vertex % TileSide, tile / TileColumns * TileSide + vertex / TileSide);
    }

    private static Vector3 ReadBand(Color sample) => new(sample.R, 0f, sample.G);

    private void CompareLimiter(Image swell, Image wind, Image detail)
    {
        for (int index = 0; index < _sources.Length; index++)
        {
            var vertex = _sources[index];
            var source = OceanTileLayout.Position(vertex.Index);
            if (_sea.SurfaceTiles.MorphWeight(source, vertex.Level) > 0f) continue;
            var sample = ReadOrbit(swell, index);
            var wave = new BandedWaveDisplacement(ReadBand(sample), ReadBand(ReadOrbit(wind, index)), ReadBand(ReadOrbit(detail, index)));
            float pitch = Mathf.Max(OceanTileLayout.BasePitch, 0.5f * OceanTileLayout.Pitch(vertex.Level));
            var expected = source + OceanSurfaceGrid.LimitUniformOrbit(wave, pitch, sample.B);
            float delta = expected.DistanceTo(_vertices[index]);
            if (!float.IsFinite(delta) || delta > LimiterReadbackToleranceMeters)
                throw new InvalidOperationException($"The CPU and GPU orbit limits differ by {delta:F6} m at {vertex}.");
            _largestLimiterDelta = Mathf.Max(_largestLimiterDelta, delta);
        }
    }

    private void ReadCpuVertices()
    {
        for (int index = 0; index < _vertices.Length; index++)
        {
            var vertex = _sea.TileVertex(_sources[index]);
            var cpu = new Vector2(vertex.X, vertex.Z);
            _largestTileOrbitDelta = Mathf.Max(_largestTileOrbitDelta, cpu.DistanceTo(_vertices[index]));
            _vertices[index] = cpu;
        }
        if (!float.IsFinite(_largestTileOrbitDelta) || _largestTileOrbitDelta > TileOrbitToleranceMeters)
            throw new InvalidOperationException($"CPU and GPU tile travel differ by {_largestTileOrbitDelta:F6} m.");
    }

    private float RequireWinding(float steepness, string backend)
    {
        var (minimum, invalid) = MeasureTriangles(AreaFloor);
        if (invalid != 0)
            throw new InvalidOperationException($"{backend} grid at {steepness:F2}× violated the area margin ({invalid} triangles, minimum {minimum:F6}).");
        return minimum;
    }

    private (float Minimum, int Invalid) MeasureTriangles(float floor)
    {
        float minimum = float.PositiveInfinity;
        int invalid = 0;
        for (int tile = 0; tile < OceanTileLayout.TileCount; tile++)
        for (int z = 0; z < TileSide - 1; z++)
        for (int x = 0; x < TileSide - 1; x++)
        {
            int i = tile * TileVertices + z * TileSide + x;
            Vector2 a = _vertices[i], b = _vertices[i + 1], c = _vertices[i + TileSide], d = _vertices[i + TileSide + 1];
            float pitch = OceanTileLayout.Pitch(_sources[i].Level);
            float first = (b - a).Cross(c - a) / (pitch * pitch);
            float second = (c - d).Cross(b - d) / (pitch * pitch);
            minimum = Mathf.Min(minimum, Mathf.Min(first, second));
            if (!(first > floor)) invalid++;
            if (!(second > floor)) invalid++;
        }
        return (minimum, invalid);
    }
}
