using Godot;
using System;
using System.Threading.Tasks;
using static StationTidalSounding;

public partial class FormerWatchTidePoolTest : AsyncSceneTest
{
    private const float LowTideArrivalHour = 9;
    private const float FloodTide = 0.9f, EbbTide = -1.2f;
    private const float ExpectedDrainMetersPerSecond = 0.01f;
    private const double PlaybackRate = 8, FrameStepSeconds = 0.125;
    private const int RecedingSeconds = 10, FurtherDrainSeconds = 20;
    private static readonly Vector2 SouthBayPool = new(-15.375f, 30.625f);
    private static readonly StationTidalSounding SouthBaySounding = new(-0.6064f, -0.3486f, 0.2578f);

    protected override Task RunTest()
    {
        var station = FormerWatchStation.Create();
        try
        {
            station.InitialPreset = WeatherPreset.SeaBreeze;
            station.Coast.WeatherSystem.GetNode<IslandClock>("Clock").ArrivalHour = LowTideArrivalHour;
            Root.AddChild(station);
            var sea = station.Ocean.Sea;
            SouthBaySounding.Check(sea.Survey, SouthBayPool, "Former South Bay tide pool");
            CheckDryArrival(sea);
            FloodThenEbb(sea);
            CheckDrain(station.Clock, sea);
        }
        finally { station.Free(); }
        GD.Print("Former South Bay tide pool passed dry first-frame, flooding, retention and drainage checks.");
        Quit();
        return Task.CompletedTask;
    }

    private static void CheckDryArrival(Ocean sea)
    {
        if (sea.WaveEnvelope >= SouthBaySounding.Sill)
            throw new InvalidOperationException($"Former South Bay pool requires a low-tide arrival, got reach {sea.WaveEnvelope:F4} m.");
        CheckIsolatedWater(sea, SouthBaySounding.Bed, "First-frame dry pool floor");
    }

    private static void FloodThenEbb(Ocean sea)
    {
        sea.SetTideLevel(FloodTide);
        var water = ReadPool(sea);
        if (sea.WaveEnvelope <= SouthBaySounding.Sill || water.Isolated || water.Height <= SouthBaySounding.Sill)
            throw new InvalidOperationException($"Former South Bay pool did not connect to the flood tide, got {water}.");
        sea.SetTideLevel(EbbTide);
        CheckIsolatedWater(sea, SouthBaySounding.Sill, "Retained surface immediately after ebb");
    }

    private static void CheckDrain(IslandClock clock, Ocean sea)
    {
        if (clock.SetRateMultiplier(PlaybackRate) != Error.Ok)
            throw new InvalidOperationException("The former station refused accelerated tide playback.");
        AdvanceSea(sea, RecedingSeconds);
        CheckIsolatedWater(sea, SouthBaySounding.Sill - ExpectedDrainMetersPerSecond * RecedingSeconds,
            "Receding surface after ten simulated seconds");
        AdvanceSea(sea, FurtherDrainSeconds);
        CheckIsolatedWater(sea, SouthBaySounding.Bed, "Drained pool floor");
    }

    private static void AdvanceSea(Ocean sea, int simulationSeconds)
    {
        for (double elapsed = 0; elapsed < simulationSeconds; elapsed += PlaybackRate * FrameStepSeconds)
            sea._Process(FrameStepSeconds);
    }

    private static void CheckIsolatedWater(Ocean sea, float expectedHeight, string measurement)
    {
        var water = ReadPool(sea);
        var drift = sea.SampleDrift(SouthBayPool);
        if (!water.Isolated || drift.Velocity != Vector2.Zero)
            throw new InvalidOperationException($"{measurement} must be isolated from shore drift, got {water} and {drift.Velocity}.");
        RequireHeight(drift.Height, expectedHeight, measurement);
        RequireHeight(sea.SampleHeight(SouthBayPool), expectedHeight, $"Surface query at {measurement}");
    }

    private static ShoreWaterPoint ReadPool(IShoreWaterField sea)
    {
        _ = sea.ShoreQueryVersion;
        return sea.ResolveShorePoint(SouthBayPool);
    }
}
