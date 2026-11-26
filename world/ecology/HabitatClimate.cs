using Godot;
using System;
using System.Linq;

internal sealed class HabitatClimate
{
    // Three persistent sea states integrate the tidal excursion and the directional spread of incoming swell.
    private const float DirectionSpread = 0.45f;
    private const float OffshoreProbeM = 4;
    private const float WindFetchM = 5;
    private readonly HabitatBakePlan _plan;
    private readonly HabitatGrid _grid;
    private readonly Image _obstacles;
    private readonly HabitatPaths _paths;
    private readonly float[] _wave = new float[HabitatGrid.Side * HabitatGrid.Side];
    public Image Climate { get; }
    public Image Ground { get; }
    internal CoastSurveyGrid GroundGrid { get; }

    public HabitatClimate(HabitatBakePlan plan, HabitatGeometry geometry, HabitatGrid grid)
    {
        _plan = plan;
        _grid = grid;
        _obstacles = plan.WindObstacles?.Heights;
        GroundGrid = plan.Survey?.TidalGrid ?? new CoastSurveyGrid { Size = new(HabitatGrid.Side, HabitatGrid.Side), CellMeters = 1 };
        _paths = new HabitatPaths(GroundGrid, geometry.Faces, geometry.StationRegions);
        var heading = FftSeaSpectrum.OffshoreSwellHeading(plan.PrevailingWind, 0);
        var triangles = geometry.Barriers.SelectMany(f => new[] { f.A, f.B, f.C }).ToArray();
        var barriers = new[] { new WaveBarrierSlice(triangles, Transform3D.Identity, grid.Bed) };
        for (int i = -1; i <= 1; i++)
            Integrate(barriers, heading.Rotated(i * DirectionSpread), plan.MeanTideMeters + i * plan.TideAmplitudeMeters);
        Climate = Image.CreateEmpty(HabitatGrid.Side, HabitatGrid.Side, false, Image.Format.Rgba8);
        Ground = Image.CreateEmpty(GroundGrid.Size.X, GroundGrid.Size.Y, false, Image.Format.Rgba8);
        for (int i = 0; i < _wave.Length; i++) WriteClimate(i);
        for (int y = 0; y < GroundGrid.Size.Y; y++)
        for (int x = 0; x < GroundGrid.Size.X; x++) WriteGround(x, y);
    }

    private void Integrate(WaveBarrierSlice[] barriers, Vector2 heading, float level)
    {
        var waterline = WaveBarrierSlice.WaterlineAt(barriers, _plan.OffshoreRiseMeters, level);
        var shadow = new SwellShelterField(_grid.Bed, heading, waterline, _plan.OffshoreRiseMeters);
        try
        {
            for (int i = 0; i < _wave.Length; i++)
                _wave[i] += shadow.TransmissionAt(HabitatGrid.Point(i) - heading * OffshoreProbeM) / 3;
        }
        finally { shadow.Shutdown(); }
    }

    internal float ObstacleAbove(Vector3 p) => Obstacle(SiteLayout.Horizontal(p)) - p.Y;

    private float Obstacle(Vector2 p)
    {
        if (_obstacles == null) return _grid.Height(p);
        var size = _obstacles.GetSize();
        var cell = (Vector2I)(p / _plan.WindObstacles.CellMeters + (Vector2)size / 2).Floor();
        return new Rect2I(Vector2I.Zero, size).HasPoint(cell) ? _obstacles.GetPixelv(cell).R : _grid.Height(p);
    }

    private void WriteClimate(int i)
    {
        var p = HabitatGrid.Point(i);
        float top = _grid.Height(p), horizon = 0;
        for (int step = 1; step <= 5; step++)
        {
            float reach = WindFetchM * step;
            horizon = Mathf.Max(horizon, (Obstacle(p - _plan.PrevailingWind * reach) - Mathf.Max(0, top)) / reach);
        }
        float shelter = Mathf.SmoothStep(0.035f, 0.8f, horizon);
        float liftWeight = _grid.Bed.OffshoreRiseAt(p, 1);
        float shore = Mathf.Clamp(_grid.Distance(p) / HabitatGrid.DistanceRange, -1, 1);
        Climate.SetPixel(i % HabitatGrid.Side, i / HabitatGrid.Side,
            new(_wave[i], 1 - shelter, 0.5f + 0.5f * shore, liftWeight));
    }

    private void WriteGround(int x, int y)
    {
        var p = GroundGrid.Bounds.Position + new Vector2(x + 0.5f, y + 0.5f) * GroundGrid.CellMeters;
        var barriers = _plan.Survey?.TidalBarriers;
        int i = HabitatGrid.Index(p);
        var pool = barriers != null ? barriers.GetPixel(x, y) : new Color(_grid.Ponds.Barrier[i], _grid.Ponds.PitDepth[i], 0);
        float retention = Mathf.SmoothStep(0.02f, 0.26f, pool.G) *
            (1 - Mathf.SmoothStep(_plan.MeanTideMeters + _plan.TideAmplitudeMeters, _plan.MeanTideMeters + 2, pool.R));
        float path = _paths.Wear(x, y);
        Ground.SetPixel(x, y, new(_grid.Cliff(p), retention, path, _grid.Cavity(p)));
    }

    public Color Surface(Vector2 p) => Climate.GetPixel(HabitatGrid.Index(p) % HabitatGrid.Side, HabitatGrid.Index(p) / HabitatGrid.Side);

    public Color Deposits(Vector2 p)
    {
        if (!GroundGrid.Bounds.HasPoint(p)) return new(_grid.Cliff(p), 0, 0);
        var cell = (Vector2I)((p - GroundGrid.Bounds.Position) / GroundGrid.CellMeters).Floor();
        return Ground.GetPixelv(cell);
    }
}
