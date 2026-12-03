using Godot;
using System;
using System.Threading.Tasks;

public partial class LunarCycleTest : AsyncSceneTest
{
    private const float TideAmplitude = 0.9f;
    private const double AfternoonHighTide = 15d;
    private const double PlaybackSecondsPerMonth = LunarCycle.SynodicMonthDays * IslandClock.DaySeconds;

    protected override Task RunTest()
    {
        var standalone = new IslandClock();
        Root.AddChild(standalone);
        CheckSolarArc(standalone);
        CheckLegacyCycle(standalone);
        CheckSynodicCycle(standalone);
        CheckPlayback(standalone);
        standalone.Free();
        CheckStation();
        GD.Print("Continuous lighthouse daylight and persistent lunar tide passed.");
        Quit();
        return Task.CompletedTask;
    }

    private static void CheckSolarArc(IslandClock clock)
    {
        float AltitudeAt(double hour)
        {
            clock.SetHour(hour);
            return Mathf.RadToDeg(Mathf.Asin(clock.SunDirection().Y));
        }

        Require(AltitudeAt(6.95) < 0 && AltitudeAt(7.05) > 0 && clock.SunDirection().X > 0,
            "The sun must rise on the eastern coast near 07:00.");
        float morning = AltitudeAt(9);
        clock.PreviewDaylightAt(new TimeOnly(12, 0));
        var preview = clock.Daylight.SunDirection;
        clock.ClearDaylightPreview();
        float noon = AltitudeAt(12);
        Require(Mathf.IsEqualApprox(noon, 35f) && clock.SunDirection().IsEqualApprox(preview),
            "Solar noon and its preview must share the 35-degree daytime arc.");
        Require(morning is > 18 and < 20 && Mathf.IsEqualApprox(morning, AltitudeAt(15)),
            "Midmorning and midafternoon must pass through the lower shoulders of the daytime arc.");
        Require(AltitudeAt(16.95) > 0 && AltitudeAt(17.05) < 0 && clock.SunDirection().X < 0,
            "The sun must set on the western coast near 17:00.");
    }

    private static void CheckLegacyCycle(IslandClock clock)
    {
        clock.RestoreVoyageClock(AfternoonHighTide, PlaybackSecondsPerMonth * 0.25d);
        LunarObservation moon = clock.SampleMoon();
        Require(!moon.IsSynodic && moon.Direction == -clock.SunDirection() && moon.Brightness == 1f,
            "Default stations must retain the locked full moon.");
        Require(Mathf.IsEqualApprox(Ocean.ClockTide(clock, TideAmplitude), TideAmplitude),
            "The fixed legacy tide must retain its amplitude.");
    }

    private static void CheckSynodicCycle(IslandClock clock)
    {
        clock.MoonMode = LunarCycleMode.Synodic;
        CheckPhase(clock, 0d, 1f, 1f, 1.2f);
        CheckPhase(clock, 0.25d, 0.5f, 1f / Mathf.Pi, -0.6f);
        CheckPhase(clock, 0.5d, 0f, 0f, 1.2f);
        CheckPhase(clock, 0.75d, 0.5f, 1f / Mathf.Pi, -0.6f);
        CheckPhase(clock, 1d, 1f, 1f, 1.2f);
    }

    private static void CheckPhase(IslandClock clock, double monthFraction, float phase, float brightness, float tide)
    {
        clock.RestoreVoyageClock(AfternoonHighTide, PlaybackSecondsPerMonth * monthFraction);
        LunarObservation moon = clock.SampleMoon();
        Require(moon.IsSynodic && moon.Direction.IsNormalized(), "A synodic moon needs a unit lunar direction.");
        Require(Mathf.IsEqualApprox(moon.IlluminatedFraction, phase) && Mathf.IsEqualApprox(moon.Brightness, brightness),
            $"Unexpected phase or integrated illumination at {monthFraction:F2} months.");
        Require(Mathf.IsEqualApprox(Ocean.ClockTide(clock, TideAmplitude), tide),
            $"Unexpected spring or neap height at {monthFraction:F2} months.");
    }

    private static void CheckPlayback(IslandClock clock)
    {
        const double FrameSeconds = 1d / 60d;
        clock.RestoreVoyageClock(23.999d, PlaybackSecondsPerMonth * 0.2d);
        LunarObservation before = clock.SampleMoon();
        double date = clock.PlaybackSeconds;
        clock.SetRateMultiplier(0);
        clock._Process(FrameSeconds);
        Require(clock.SampleMoon() == before && clock.PlaybackSeconds == date, "Paused playback must hold the lunar date.");
        clock.SetRateMultiplier(IslandClock.MaxRate);
        clock._Process(FrameSeconds);
        Require(clock.Hour < 1d && clock.PlaybackSeconds > date, "The lunar date stopped at the solar midnight wrap.");
        Require(clock.SampleMoon().Direction.DistanceTo(before.Direction) < 0.01f,
            "Midnight caused a discontinuity in the lunar orbit.");
    }

    private void CheckStation()
    {
        var scene = GD.Load<PackedScene>("res://world/watch_station.tscn");
        var station = scene.Instantiate<WatchStation>();
        Root.AddChild(station);
        var clock = station.Clock;
        var beam = station.RequireFixture<LighthouseBeacon>(station.Coast.BeaconFixture).BeamScattering;
        clock.SetRateMultiplier(0);
        clock.SetHour(7.002d);
        int minute = clock.MinuteOfDay;
        float daylight = beam.GetShaderParameter("daylight").AsSingle();
        clock.SetHour(7.009d);
        Require(clock.MinuteOfDay == minute && beam.GetShaderParameter("daylight").AsSingle() > daylight,
            "While paused, a solar seek within the same minute must still update the beam.");
        CheckStationReentry(station);
        station.Free();
    }

    private void CheckStationReentry(WatchStation station)
    {
        var clock = station.Clock;
        clock.MoonMode = LunarCycleMode.Synodic;
        clock.RestoreVoyageClock(AfternoonHighTide, PlaybackSecondsPerMonth * 0.25d);
        var before = clock.SampleMoon();
        var sea = station.Ocean.Sea;
        sea.ResumeClockTide();
        Require(Mathf.IsEqualApprox(sea.TideLevel, -0.6f), "The loaded lunar date did not reach the sea.");
        Root.RemoveChild(station);
        Root.AddChild(station);
        Require(clock.SampleMoon() == before && Mathf.IsEqualApprox(sea.TideLevel, -0.6f),
            "Station re-entry changed the sampled Moon or tide.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
