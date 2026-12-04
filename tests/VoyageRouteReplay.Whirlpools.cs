using Godot;
using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Watcher.Domain.Voyage;

public partial class VoyageRouteReplay
{
    private const int WhirlpoolWarmupFrames = 60;
    private const int WhirlpoolSampleFrames = 240;
    private const int WhirlpoolFirstAppearSettleFrames = 90;
    private const int WhirlpoolFirstAppearFrames = 45;

    private async Task RunWhirlpoolProbes()
    {
        Runtime.SetPlayerActive(true);
        var director = Runtime.Whirlpools ?? throw new InvalidOperationException("Voyage whirlpools must be active.");
        var sea = _game.Station.Ocean.Sea;
        var clock = _game.Station.Clock;
        director.AutoSpawnEnabled = false;
        director.ClearAll();

        Vector2 boatChart = FindWhirlpoolProbeOrigin(Runtime.Chart, sea.TideLevel, director.Config.ToSettings());
        Vector2 targetChart = boatChart + new Vector2(0f, -195f);

        await PlaceWhirlpoolProbeCamera(boatChart, clock, sea);

        // 1. First-appearance window: exercises ocean funnel + mist + debris + debug ring shaders on first draw.
        await MeasureWhirlpoolFirstAppearance(director, targetChart, sea, clock);
        director.ClearAll();
        for (int i = 0; i < 12; i++) await NextFrame();

        // 2. Comparable A1 -> B1 -> B2 -> A2 steady-state benchmark at identical wave clock, lighting, and camera.
        bool[] states = HasOption("whirlpool-pair") ? [false, true, true, false] : [true];
        for (int i = 0; i < states.Length; i++)
        {
            bool active = states[i];
            director.ClearAll();
            director.DebugRingsVisible = false;
            await PlaceWhirlpoolProbeCamera(boatChart, clock, sea);
            if (active) await PopulateWorstCaseWhirlpools(director, targetChart, clock);

            for (int w = 0; w < WhirlpoolWarmupFrames; w++) await NextFrame();
            string label = $"whirlpool-{(active ? "loaded" : "idle")}-{i + 1}";
            StartSampling();
            long started = Stopwatch.GetTimestamp();
            for (int f = 0; f < WhirlpoolSampleFrames; f++)
            {
                await NextFrame();
                RecordFrame();
            }
            PrintWhirlpoolBudgetBreakdown(label);
            PrintLeg(label, (float)Stopwatch.GetElapsedTime(started).TotalSeconds, "wall-seconds");
        }

        director.ClearAll();
        director.DebugRingsVisible = false;
        for (int i = 0; i < 6; i++) await NextFrame();
        if (sea.ActiveWhirlpoolCount != 0)
            throw new InvalidOperationException($"Expected 0 whirlpools after ClearAll, got {sea.ActiveWhirlpoolCount}.");
        Report("Whirlpool Release probe PASSED (first appearance, A1/B1/B2/A2, and post-clear convergence).");
    }

    private async Task MeasureWhirlpoolFirstAppearance(VoyageWhirlpoolDirector director, Vector2 targetChart, Ocean sea, IslandClock clock)
    {
        // Let streaming and reflection atlases finish settling at 1x before measuring pure first-draw PSO creation.
        clock.SetRateMultiplier(1.0);
        for (int w = 0; w < WhirlpoolFirstAppearSettleFrames; w++) await NextFrame();
        StartSampling();
        long started = Stopwatch.GetTimestamp();
        Vector2 localTarget = targetChart - Runtime.Origin;
        if (!director.TrySpawnAtWorld(WhirlpoolTier.ExtraLarge, localTarget, ignoreStandoff: true, out _, out string reason))
            throw new InvalidOperationException($"Failed to spawn XL for first-appearance probe: {reason}");
        director.TrySpawnClusterAtWorld(localTarget + new Vector2(185f, -35f), ignoreStandoff: true, out _, out _);
        director.DebugRingsVisible = true;
        for (int f = 0; f < WhirlpoolFirstAppearFrames; f++)
        {
            if (f == 24) director.DebugRingsVisible = false;
            await NextFrame();
            RecordFrame();
        }
        PrintWhirlpoolBudgetBreakdown("whirlpool-first-appear");
        PrintLeg("whirlpool-first-appear", (float)Stopwatch.GetElapsedTime(started).TotalSeconds, "wall-seconds");
    }

    private async Task PopulateWorstCaseWhirlpools(VoyageWhirlpoolDirector director, Vector2 targetChart, IslandClock clock)
    {
        Vector2 localTarget = targetChart - Runtime.Origin;
        if (!director.TrySpawnAtWorld(WhirlpoolTier.ExtraLarge, localTarget, ignoreStandoff: true, out _, out string reason))
            throw new InvalidOperationException($"Failed to spawn XL whirlpool: {reason}");
        director.TrySpawnClusterAtWorld(localTarget + new Vector2(185f, -35f), ignoreStandoff: true, out int clusterCount, out _);
        clock.SetRateMultiplier(16.0);
        for (int i = 0; i < 45; i++) await NextFrame();
        clock.SetRateMultiplier(1.0);
        Report($"Whirlpool worst-case populated: active={director.ActiveCount} (XL + {clusterCount} cluster).");
    }

    private async Task PlaceWhirlpoolProbeCamera(Vector2 boatChart, IslandClock clock, Ocean sea)
    {
        clock.SetRateMultiplier(1.0);
        clock.SetHour(14.5);
        sea.RestoreVoyageWaveTime(36.0);
        Vector2 local = boatChart - Runtime.Origin;
        Boat.Tie(new(local.X, _game.Station.SeaHeightAt(local), local.Y), 0f);
        _game.Player.TakeHelm(Boat.Seat, 0f, -0.10f);
        for (int i = 0; i < 12; i++) await NextFrame();
    }

    private void PrintWhirlpoolBudgetBreakdown(string label)
    {
        int over16 = 0, over22 = 0, over33 = 0;
        double over33Total = 0d;
        for (int i = 0; i < _frameMs.Count; i++)
        {
            double ms = _frameMs[i];
            if (ms > 16.67d) over16++;
            if (ms > 22.22d) over22++;
            if (ms > 33.33d) { over33++; over33Total += ms; }
        }
        int n = Math.Max(1, _frameMs.Count);
        Report($"{label} breakdown: >16.67ms={over16}/{n} ({100d * over16 / n:F1}%), " +
            $">22.22ms={over22}/{n} ({100d * over22 / n:F1}%), " +
            $">33.33ms={over33}/{n} ({100d * over33 / n:F1}%, total={over33Total:F2} ms).");
    }

    private static Vector2 FindWhirlpoolProbeOrigin(VoyageChart chart, float tide, WhirlpoolSettings settings)
    {
        var placement = new WhirlpoolPlacement(chart, p => chart.DepthAt(p) + tide);
        Vector2 far = new(-7500f, -7500f);
        for (int gx = -4; gx <= 4; gx++)
        for (int gz = -4; gz <= 4; gz++)
        {
            Vector2 boat = new(gx * 700f + 350f, gz * 700f + 350f);
            Vector2 target = boat + new Vector2(0f, -195f);
            if (placement.IsClear(target, 145f, 38f, in settings, ReadOnlySpan<WhirlpoolSlot>.Empty, far, far, false, out _)
                && placement.IsClear(boat, 40f, 16f, in settings, ReadOnlySpan<WhirlpoolSlot>.Empty, far, far, false, out _))
                return boat;
        }
        throw new InvalidOperationException("No clear deep water site found for whirlpool Release probe.");
    }
}
