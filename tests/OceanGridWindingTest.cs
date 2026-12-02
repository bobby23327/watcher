using Godot;
using System;
using System.Threading.Tasks;

public partial class OceanGridWindingTest : AsyncSceneTest
{
    private const int StepsPerUnit = 100;
    private const float AreaFloor = 0.009f;
    private const float LimiterReadbackToleranceMeters = 0.003f;
    private static readonly Vector2 Offshore = new(-868f, -864f);
    private Ocean _sea;
    private ShaderMaterial _water, _probe;
    private SubViewport _field;
    private Vector2[] _vertices, _sources;
    private OceanSurfaceGrid _grid;
    private Vector2 _center;
    private int _side;
    private float _lowestGpuArea = 1f, _lowestCpuArea = 1f, _largestLimiterDelta;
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
            + $"{_cpuTriangles:N0} CPU triangles, minimum {_lowestCpuArea:F5}; limiter parity {_largestLimiterDelta:F6} m.");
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
        _side = OceanSurfaceGrid.HillSubdivisions + 2;
        _vertices = new Vector2[_side * _side];
        _sources = new Vector2[_vertices.Length];
        var shader = GD.Load<Shader>("res://tests/ocean_grid_winding.gdshader");
        _field = FoamTransport.CreateField(new(_side, _side), shader, out _probe);
        Root.AddChild(_field);
        _probe.SetShaderParameter("vertex_side", (float)_side);
    }

    private void PublishWave(Vector2 center, float clock, Vector2 weather)
    {
        _sea.SetSeaState(weather);
        _sea.SetAirVelocity(new(0f, weather.X > 0f ? 18f : 7f));
        _sea.RestoreVoyageWaveTime(clock - 2f);
        _sea.SetHillStrengthPreview(1f);
        _sea.CenterVoyageGridAt(center);
        for (int step = 0; step < 40; step++) _sea._Process(0.05);
        _center = _water.GetShaderParameter("voyage_grid_center").AsVector2();
        float intervals = _water.GetShaderParameter("swell_grid_half_intervals").AsSingle();
        float removed = _water.GetShaderParameter("swell_grid_removed_intervals").AsSingle();
        _grid = new OceanSurfaceGrid(intervals, _water.GetShaderParameter("swell_grid_cell_m").AsSingle(), true, removed);
        for (int z = 0; z < _side; z++)
        for (int x = 0; x < _side; x++)
            _sources[z * _side + x] = _grid.SourcePoint(new(x - intervals, z - intervals), _center);
    }

    private async Task CheckNegativeControl()
    {
        using var raw = await Sample(2f, true);
        ReadGpuVertices(raw);
        var (minimum, invalid) = MeasureTriangles(0f);
        if (invalid == 0) throw new InvalidOperationException("The unrestricted fixture did not reproduce a folded grid.");
        GD.Print($"Unrestricted storm grid at 2×: {invalid} folded triangles, minimum area ratio {minimum:F5}.");
    }

    private async Task CheckWinding(float steepness, bool compareCpu)
    {
        using var image = await Sample(steepness, false);
        ReadGpuVertices(image);
        _lowestGpuArea = Mathf.Min(_lowestGpuArea, RequireWinding(steepness, "GPU"));
        _gpuTriangles += TrianglesPerGrid;
        if (!compareCpu) return;
        using var raw = await Sample(steepness, true);
        CompareLimiter(raw);
        ReadCpuVertices();
        _lowestCpuArea = Mathf.Min(_lowestCpuArea, RequireWinding(steepness, "CPU"));
        _cpuTriangles += TrianglesPerGrid;
    }

    private long TrianglesPerGrid => 2L * (_side - 1) * (_side - 1);

    private async Task<Image> Sample(float steepness, bool unrestricted)
    {
        var config = (OceanHillConfig)_sea.HillConfig.Duplicate();
        config.WaveSteepness = steepness;
        _sea.ApplyHillConfig(config);
        foreach (string name in OceanWaterline.MaterialInputs)
            _probe.SetShaderParameter(name, _water.GetShaderParameter(name));
        _probe.SetShaderParameter("unrestricted", unrestricted);
        _field.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        return _field.GetTexture().GetImage();
    }

    private void ReadGpuVertices(Image image)
    {
        for (int z = 0; z < _side; z++)
        for (int x = 0; x < _side; x++)
        {
            Color orbit = image.GetPixel(x, z);
            int index = z * _side + x;
            _vertices[index] = _sources[index] + new Vector2(orbit.R, orbit.G);
        }
    }

    private void CompareLimiter(Image raw)
    {
        for (int z = 0; z < _side; z++)
        for (int x = 0; x < _side; x++)
        {
            Color sample = raw.GetPixel(x, z);
            var source = _sources[z * _side + x];
            var expected = source + _grid.LimitOrbit(source - _center, new(sample.R, sample.G));
            float delta = expected.DistanceTo(_vertices[z * _side + x]);
            if (!float.IsFinite(delta) || delta > LimiterReadbackToleranceMeters)
                throw new InvalidOperationException($"The CPU and GPU orbit limits differ by {delta:F6} m at grid vertex ({x}, {z}).");
            _largestLimiterDelta = Mathf.Max(_largestLimiterDelta, delta);
        }
    }

    private void ReadCpuVertices()
    {
        for (int z = 0; z < _side; z++)
        for (int x = 0; x < _side; x++)
        {
            var vertex = _sea.GridVertex(new(x, z));
            _vertices[z * _side + x] = new Vector2(vertex.X, vertex.Z);
        }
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
        for (int z = 0; z < _side - 1; z++)
        for (int x = 0; x < _side - 1; x++)
        {
            int i = z * _side + x;
            Vector2 a = _vertices[i], b = _vertices[i + 1], c = _vertices[i + _side], d = _vertices[i + _side + 1];
            Vector2 sa = _sources[i], sb = _sources[i + 1], sc = _sources[i + _side], sd = _sources[i + _side + 1];
            float first = (b - a).Cross(c - a) / (sb - sa).Cross(sc - sa);
            float second = (c - d).Cross(b - d) / (sc - sd).Cross(sb - sd);
            minimum = Mathf.Min(minimum, Mathf.Min(first, second));
            if (!(first > floor)) invalid++;
            if (!(second > floor)) invalid++;
        }
        return (minimum, invalid);
    }
}
