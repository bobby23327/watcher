using Godot;
using System;
using System.IO;
using System.Threading.Tasks;

public partial class OceanHillVoyageRestoreTest : AsyncSceneTest
{
    private static readonly Vector2 Site = new(4391.75f, -2807.5f);
    private static readonly Vector2 OriginShift = new(4096f, -2560f);
    private const float StartSeconds = 92.375f, LifetimeSeconds = 42f, SavedAge = 16.125f;
    private const double LongEventBirth = 1_048_576.375 + 1d / 96d;
    private const double BeforeNextFloatStep = 1d / 48d;
    private const float PositionTolerance = 0.001f;

    protected override Task RunTest()
    {
        var station = new Node3D();
        var sea = GD.Load<PackedScene>("res://world/weather/ocean.tscn").Instantiate<Ocean>();
        station.AddChild(sea);
        Root.AddChild(station);
        sea.SetProcess(false);
        sea.EnableVoyage();
        sea.SetSeaState(Vector2.Right);
        int originalSeed = sea.HillConfig.Seed;
        var edited = (OceanHillConfig)sea.HillConfig.Duplicate();
        edited.Seed ^= 0x71E9;
        sea.ApplyHillConfig(edited);
        var saved = GrowHill(sea);
        float amplitude = CheckSavedField(station, sea, saved);
        CheckExpiration(sea, saved, originalSeed);
        CheckLongClockSave(sea);
        station.Free();
        GD.Print($"Temporary chart hill restored at wave age {SavedAge} s, local contribution {amplitude:F3} m.");
        Quit();
        return Task.CompletedTask;
    }

    private static VoyageHillState GrowHill(Ocean sea)
    {
        sea.RestoreVoyageWaveTime(StartSeconds);
        int id = sea.InjectTemporaryHill(Site, OceanHillArchetype.Plateau, LifetimeSeconds);
        sea.RestoreVoyageWaveTime(StartSeconds + SavedAge * 0.5f);
        var fasterDrift = (OceanHillConfig)sea.HillConfig.Duplicate();
        fasterDrift.DriftSpeedScale = 1.4f;
        fasterDrift.BreathSpeedScale = 0.7f;
        sea.ApplyHillConfig(fasterDrift);
        sea.RestoreVoyageWaveTime(StartSeconds + SavedAge);
        var saved = sea.CaptureVoyageHills();
        Require(saved?.Settings?.Seed == sea.HillConfig.Seed && saved.Events.Length == 1,
            "An edited profile and its in-progress hill must share the voyage snapshot.");
        var hill = saved.Events[0];
        Require(hill.Id == id && hill.ChartX == Site.X && hill.ChartZ == Site.Y && hill.StartSeconds == StartSeconds,
            "The transient hill lost its original chart point, identifier or birth wave time.");
        return saved;
    }

    private static float CheckSavedField(Node3D station, Ocean sea, VoyageHillState saved)
    {
        var points = new[] { Site, Site + Vector2.Right * 24, Site + Vector2.Up * 39, Site + Vector2.Right * OceanHillSystem.DomainMeters };
        var withEvent = Array.ConvertAll(points, sea.SampleMacroHeightAndGradient);
        sea.RestoreVoyageHills(saved with { Events = Array.Empty<VoyageHillEvent>() });
        var background = Array.ConvertAll(points, sea.SampleMacroHeightAndGradient);
        float change = 0;
        for (int i = 0; i < points.Length - 1; i++) change = Mathf.Max(change, Mathf.Abs(withEvent[i].X - background[i].X));
        Require(change > 0.01f && withEvent[^1].DistanceTo(background[^1]) < PositionTolerance,
            $"Local hill amplitude or chart isolation failed (near {change}, next tile {withEvent[^1].DistanceTo(background[^1])}).");
        station.Position -= new Vector3(OriginShift.X, 0f, OriginShift.Y);
        sea.SetVoyageOrigin(OriginShift);
        sea.RestoreVoyageHills(saved);
        for (int i = 0; i < points.Length; i++)
            Require(sea.SampleMacroHeightAndGradient(points[i] - OriginShift).DistanceTo(withEvent[i]) < PositionTolerance,
                "A restored hill's height, slope or crest changed when the voyage origin moved.");
        return change;
    }

    private static void CheckExpiration(Ocean sea, VoyageHillState saved, int originalSeed)
    {
        sea.RestoreVoyageWaveTime(StartSeconds + LifetimeSeconds);
        Require(sea.CaptureVoyageHills()?.Events.Length == 0, "A completed hill remained in the voyage save.");
        sea.RestoreVoyageHills(null);
        var legacy = sea.CaptureVoyageHills();
        Require(sea.HillConfig.Seed == originalSeed && legacy?.Settings == null && (legacy?.Events.Length ?? 0) == 0,
            "An older voyage did not recover the scene's original seed and empty event set.");
        sea.RestoreVoyageWaveTime(StartSeconds + SavedAge);
        sea.RestoreVoyageHills(saved);
        Require(sea.CaptureVoyageHills() == saved, "Restoring the same voyage twice changed the edited profile or event.");
    }

    private static void CheckLongClockSave(Ocean sea)
    {
        double clock = LongEventBirth + BeforeNextFloatStep;
        sea.RestoreVoyageWaveTime(LongEventBirth);
        sea.InjectTemporaryHill(Site - OriginShift, OceanHillArchetype.Plateau, LifetimeSeconds);
        sea.RestoreVoyageWaveTime(clock);
        var hills = sea.CaptureVoyageHills() ?? throw new InvalidOperationException("The long-clock hill was not captured.");
        Require(hills.Events.Length == 1 && hills.Events[0].StartSeconds == LongEventBirth,
            "The long-clock hill rounded its saved birth time.");
        var saved = RoundTripClockAndHills(sea.VoyageWaveTime, hills);
        Require(saved.WaveSeconds == clock && saved.OceanHills == hills,
            "The save must preserve subdivisions of the wave clock and hill birth time.");
        sea.RestoreVoyageWaveTime(saved.WaveSeconds);
        sea.RestoreVoyageHills(saved.OceanHills);
        Require(sea.VoyageWaveTime == clock && sea.CaptureVoyageHills() == hills,
            "The persisted long clock or its active hill changed on restoration.");
    }

    private static VoyageEnvironmentState RoundTripClockAndHills(double clock, VoyageHillState hills)
    {
        var chart = VoyageChart.Load();
        var berth = chart.HomeBerth;
        string path = ProjectSettings.GlobalizePath($"user://hill-clock-{Guid.NewGuid():N}.json");
        var storage = new VoyageStorage(path, chart);
        var environment = new VoyageEnvironmentState(0d, (int)WeatherPreset.SeaBreeze, WaveSeconds: clock, OceanHills: hills);
        try
        {
            storage.Save(new(WatchCoastMigration.OnDock(berth), VoyageOpeningPlan.AnchorAtLaunchStart(berth), berth.Id, environment));
            return storage.Load().Snapshot.Environment;
        }
        finally { File.Delete(path); }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
