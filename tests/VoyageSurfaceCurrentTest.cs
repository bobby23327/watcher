using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

public sealed partial class VoyageSurfaceCurrentTest : AsyncSceneTest
{
    private const float RequiredMigrationMeters = 1000f;
    private const float MaximumLandingShare = 0.8f;
    private static readonly Vector2[] Winds = [new(10, 0), new(-10, 0), new(0, 10), new(0, -10)];

    protected override async Task RunTest()
    {
        var chart = VoyageChart.Load();
        var drift = new FlotsamDrift(chart);
        VerifyTides();
        VerifyDrift(chart, drift);
        await VerifyStormSupply(chart, drift);
        Quit();
    }

    private static void VerifyTides()
    {
        using var clock = new IslandClock();
        int high = 0, low = 0;
        const double sampleHours = 0.125d;
        for (double hour = 0d; hour < IslandClock.HoursPerDay; hour += sampleHours)
        {
            float before = TideAt(clock, hour - sampleHours);
            float center = TideAt(clock, hour);
            float after = TideAt(clock, hour + sampleHours);
            if (center > before && center > after) high++;
            if (center < before && center < after) low++;
        }
        Require(high == 2 && low == 2, $"Expected two high and two low tides, got {high} high and {low} low.");
        GD.Print($"Tides per game day: high={high}, low={low}.");
    }

    private static float TideAt(IslandClock clock, double hour)
    {
        double wrapped = Mathf.PosMod(hour, IslandClock.HoursPerDay);
        clock.RestoreVoyageClock(wrapped, wrapped * IslandClock.DaySeconds / IslandClock.HoursPerDay);
        return Ocean.ClockTide(clock, 1f);
    }

    private static void VerifyDrift(VoyageChart chart, FlotsamDrift drift)
    {
        var north = drift.Currents.StormSources[0].GetCenter();
        var flood = drift.Currents.Sample(north, Ocean.SemidiurnalTidePhase(0.5d));
        var ebb = drift.Currents.Sample(north, Ocean.SemidiurnalTidePhase(6.5d));
        Require(flood.Dot(ebb) < 0f, "The northern current must reverse through the tide cycle.");
        var landed = new int[chart.Coasts.Count];
        float best = 0f;
        int stranded = 0;
        for (int hour = 0; hour < 12; hour += 3)
        foreach (var wind in Winds)
        foreach (var source in drift.Currents.StormSources)
        {
            var start = new FlotsamDriftSource(source.GetCenter(), wind, hour);
            var track = RunDay(drift, start);
            var after = track.At(IslandClock.DaySeconds);
            best = Mathf.Max(best, start.ChartXZ.DistanceTo(after.ChartXZ));
            if (after.State != FlotsamDriftState.Stranded) continue;
            landed[after.Coast]++;
            stranded++;
        }
        GD.Print($"24-hour net migration maximum={best:F1}m; landed={stranded}; by coast={string.Join(',', landed)}.");
        Require(best >= RequiredMigrationMeters, "No representative route reached a kilometre of net migration.");
        Require(stranded > 0 && landed.Max() < stranded * MaximumLandingShare, "The storm sources funnel into one coast.");
    }

    private async Task VerifyStormSupply(VoyageChart chart, FlotsamDrift drift)
    {
        var field = new StormDriftField(chart);
        Vector2 nearNorth = drift.Currents.StormSources[0].GetCenter();
        const double release = 34d;
        field.ObserveStorm(false, true, Vector2.One, 12d, 0f, 11UL, nearNorth, nearNorth);
        Require(field.Capture() == null, "Weather preview must not arm wind drift.");
        field.ObserveStorm(true, true, new(6f, -3f), 22d, 0f, 11UL, nearNorth, nearNorth);
        Require(field.Capture().Sources.Length == 0, "The storm released cargo before its formal phase ended.");
        field.ObserveStorm(true, false, Vector2.Zero, release, 0f, 11UL, nearNorth, nearNorth);
        var saved = field.Capture();
        Require(saved.Sources.Length == 8 && !field.HasIndexedItems, "Release must exclude the nearby source and defer track construction.");
        Require(saved.Sources.All(item => item.ReleasedAt == release && item.WindX == 6f && item.WindZ == -3f),
            "The batch must use one release time and the storm's final wind.");

        field.Restore(JsonSerializer.Deserialize<OffshoreDriftState>(JsonSerializer.Serialize(saved)));
        Require(!field.HasIndexedItems, "Restoring sources should defer rebuilding their trajectories.");
        double now = release + IslandClock.DaySeconds;
        for (int frame = 0; frame < 110; frame++)
        {
            field.Step(now);
            await ToSignal(this, SignalName.ProcessFrame);
        }
        VerifyCoastalRecovery(chart, field, now);
    }

    private static void VerifyCoastalRecovery(VoyageChart chart, StormDriftField field, double now)
    {
        var landed = new List<StormDriftField.Item>();
        foreach (var coast in chart.Coasts)
        {
            field.GatherStranded(now, coast.Center, 240f, landed, StormDriftField.Capacity);
            if (landed.Count == 0) continue;
            ulong id = landed[0].Source.Id;
            MeasureLocalDispatch(field, now, coast.Center);
            Require(field.Collect(id) && !field.Collect(id), "A stranded cargo item must be recoverable exactly once.");
            Require(field.Capture().Sources.All(item => item.Id != id), "A collected cargo item must stay out of the save.");
            GD.Print($"Storm supply: far release, frame-budgeted rebuild, and coastal recovery at {coast.Id} passed.");
            return;
        }
        throw new InvalidOperationException("The restored storm batch did not reach any charted shoreline.");
    }

    private static void MeasureLocalDispatch(StormDriftField field, double now, Vector2 center)
    {
        var afloat = new List<FlotsamVisualItem>(FlotsamVisuals.Capacity);
        var landed = new List<StormDriftField.Item>(StormDriftField.Capacity);
        long[] samples = new long[1024];
        for (int i = 0; i < samples.Length; i++)
        {
            long start = Stopwatch.GetTimestamp();
            afloat.Clear();
            field.Step(now);
            field.GatherAfloat(now, center, afloat, FlotsamVisuals.Capacity);
            field.GatherStranded(now, center, 38f, landed, 4);
            samples[i] = Stopwatch.GetTimestamp() - start;
        }
        Array.Sort(samples);
        double p95 = samples[(int)Math.Ceiling(samples.Length * 0.95d) - 1] * 1000d / Stopwatch.Frequency;
        GD.Print($"Storm drift CPU lookup P95={p95:F4}ms (headless, {samples.Length} samples, no rendering).");
    }

    private static FlotsamDrift.Track RunDay(FlotsamDrift drift, FlotsamDriftSource start)
    {
        var track = new FlotsamDrift.Track(start);
        while (!track.Complete && track.LastStep * FlotsamDrift.StepSeconds < IslandClock.DaySeconds) track.Advance(drift);
        return track;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
