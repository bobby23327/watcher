using Godot;
using System;
using System.IO;
using System.Threading.Tasks;
using static StationTidalSounding;

public partial class WatchCoastSurveyTest : AsyncSceneTest
{
    private const string ScenePath = "res://world/watch_station.tscn";
    private const float HighTide = 0.9f, LowTide = -1.2f;
    private const float SurveyDatumRise = 0;
    private const double PausedPlayback = 0;
    private const float SwimmingWaterDepth = 4.5552f;
    private const float TowerClearance = 124;
    private const float FrameToleranceMeters = 0.002f;
    private const float RelocationYaw = 0.82f;
    private static readonly Transform3D RelocatedStation = new(new Basis(Vector3.Up, RelocationYaw), new(-420, 8, 270));
    private static readonly Vector3 TowerAxis = new(-12.45f, 100, -6.65f);
    // Transform round-off at the named grotto point's cell edge can select either texel.
    private static readonly Vector2 GrottoPool = new(42.21875f, -114.09375f);
    private static readonly Vector2 GrottoRefuge = new(27, -109);
    private static readonly Vector2 SouthBeachSwimmingWater = new(-63.5f, 61.5f);
    private static readonly StationTidalSounding GrottoSounding = new(-0.8589f, -0.7056f, 0.1533f);
    private static readonly StationTidalSounding RefugeSounding = new(1.0156f, 1.0156f, 0);

    protected override async Task RunTest()
    {
        var scene = GD.Load<PackedScene>(ScenePath) ?? throw new FileNotFoundException("Missing WATCH station scene.", ScenePath);
        var station = scene.Instantiate<WatchStation>();
        try
        {
            Root.AddChild(station);
            var sea = station.Ocean.Sea;
            GrottoSounding.Check(sea.Survey, GrottoPool, "WATCH grotto pool");
            RefugeSounding.Check(sea.Survey, GrottoRefuge, "WATCH grotto refuge");
            SetEbb(station.Clock, sea);
            CheckWaterFrame(station, sea);
            CheckTower(station);
            station.Transform = RelocatedStation;
            station.ForceUpdateTransform();
            await ToSignal(this, SignalName.ProcessFrame);
            await ToSignal(this, SignalName.ProcessFrame);
            CheckWaterFrame(station, sea);
            CheckTower(station);
        }
        finally { station.Free(); }
        GD.Print("Current WATCH passed grotto, South Beach and tower survey checks before and after relocation.");
        Quit();
    }

    private static void SetEbb(IslandClock clock, Ocean sea)
    {
        if (clock.SetRateMultiplier(PausedPlayback) != Error.Ok)
            throw new InvalidOperationException("WATCH refused to pause the survey tide.");
        sea.SetOffshoreRise(SurveyDatumRise);
        sea.SetTideLevel(HighTide);
        if (sea.WaveEnvelope <= GrottoSounding.Sill)
            throw new InvalidOperationException($"WATCH flood tide did not overtop the grotto sill, reach {sea.WaveEnvelope:F4} m.");
        sea.SetTideLevel(LowTide);
        if (sea.WaveEnvelope >= GrottoSounding.Sill)
            throw new InvalidOperationException($"WATCH ebb tide did not isolate the grotto, reach {sea.WaveEnvelope:F4} m.");
    }

    private static void CheckWaterFrame(WatchStation station, Ocean sea)
    {
        var local = AtDatum(GrottoPool);
        var world = station.ToGlobal(local);
        var point = Xz(world);
        float surface = world.Y + GrottoSounding.Sill;
        var drift = sea.SampleDrift(point);
        RequireHeight(drift.Height, surface, "WATCH grotto retained surface");
        RequireHeight(sea.SampleHeight(point), surface, "WATCH grotto surface query");
        if (drift.Velocity != Vector2.Zero)
            throw new InvalidOperationException($"WATCH grotto must retain still water, got drift {drift.Velocity}.");
        var swim = Xz(station.ToGlobal(AtDatum(SouthBeachSwimmingWater)));
        RequireHeight(sea.MeanDepthAt(swim) - LowTide, SwimmingWaterDepth, "WATCH South Beach depth at mean water");
        var material = (ShaderMaterial)sea.MaterialOverride;
        CheckFrame(material.GetShaderParameter("coast_from_world").AsTransform3D(), world, local, "Ocean");
    }

    private static void CheckTower(WatchStation station)
    {
        var binding = station.Coast;
        var obstacle = binding.WindObstacle ?? throw new InvalidOperationException("Missing WATCH tower wind obstacle.");
        var world = obstacle.GlobalPosition;
        var axis = station.ToLocal(world);
        if (!axis.IsFinite() || axis.DistanceTo(TowerAxis) > FrameToleranceMeters)
            throw new InvalidOperationException($"WATCH tower axis at {axis} disagrees with the surveyed axis {TowerAxis}.");
        var survey = binding.WindSurvey;
        var image = survey.Heights;
        var cell = (Vector2I)(Xz(axis) / survey.CellMeters + (Vector2)image.GetSize() / 2).Floor();
        RequireHeight(image.GetPixelv(cell).R, TowerClearance, "WATCH wind clearance on the tower axis");
        var particles = station.Ocean.Wind.GetNode<GpuParticles3D>("GrassAndFeathers");
        var material = (ShaderMaterial)particles.ProcessMaterial;
        CheckFrame(material.GetShaderParameter("world_to_coast").AsTransform3D(), world, TowerAxis, "Wind survey");
        var wake = material.GetShaderParameter("tower_base_radius").AsVector4();
        if (!wake.IsFinite() || new Vector3(wake.X, wake.Y, wake.Z).DistanceTo(world) > FrameToleranceMeters ||
            wake.W != survey.WakeRadius)
            throw new InvalidOperationException($"WATCH wind wake {wake} disagrees with the tower position at {world}.");
    }

    private static void CheckFrame(Transform3D worldToCoast, Vector3 world, Vector3 local, string subsystem)
    {
        var measured = worldToCoast * world;
        if (!measured.IsFinite() || measured.DistanceTo(local) > FrameToleranceMeters)
            throw new InvalidOperationException($"{subsystem} mapped {world} to {measured}, expected {local}.");
    }

    private static Vector3 AtDatum(Vector2 point) => new(point.X, 0, point.Y);

    private static Vector2 Xz(Vector3 point) => new(point.X, point.Z);
}
