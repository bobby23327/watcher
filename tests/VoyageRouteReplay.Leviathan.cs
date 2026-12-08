using Godot;
using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Watcher.Domain.Voyage;

public partial class VoyageRouteReplay
{
    private const int LeviathanWarmupFrames = 60;
    private const int LeviathanSampleFrames = 240;
    private const int LeviathanFirstAppearSettleFrames = 90;
    private const int LeviathanFirstAppearFrames = 60;

    private async Task RunLeviathanProbes()
    {
        Runtime.SetPlayerActive(true);
        var director = Runtime.Leviathans ?? throw new InvalidOperationException("Voyage leviathan director must be active.");
        var visuals = Runtime.LeviathanVisuals;
        var sea = _game.Station.Ocean.Sea;
        var clock = _game.Station.Clock;

        director.AutoSpawnEnabled = false;
        director.BypassLighthouse = true;
        director.ClearAll();
        if (Runtime.RogueWaves != null) { Runtime.RogueWaves.AutoSpawnEnabled = false; Runtime.RogueWaves.ClearAll(); }
        if (Runtime.Whirlpools != null) { Runtime.Whirlpools.AutoSpawnEnabled = false; Runtime.Whirlpools.ClearAll(); }

        Vector2 boatChart = FindWhirlpoolProbeOrigin(Runtime.Chart, sea.TideLevel, WhirlpoolSettings.Default);
        Vector2 targetChart = boatChart + new Vector2(0f, -125f);
        await PlaceWhirlpoolProbeCamera(boatChart, clock, sea);

        // 1. First-appearance window: exercises leviathan mesh + skin shader + splash MultiMesh + 360° RingWave first draw.
        await MeasureLeviathanFirstAppearance(director, targetChart, clock);
        director.ClearAll();
        for (int i = 0; i < 12; i++) await NextFrame();

        // 2. Comparable A1 -> B1 -> B2 -> A2 steady-state benchmark (idle vs worst-case 3 breaching leviathans + 3 ring waves).
        bool[] states = HasOption("leviathan-pair") ? [false, true, true, false] : [true];
        for (int i = 0; i < states.Length; i++)
        {
            bool active = states[i];
            director.ClearAll();
            await PlaceWhirlpoolProbeCamera(boatChart, clock, sea);
            if (active) await PopulateWorstCaseLeviathans(director, targetChart, clock);

            for (int w = 0; w < LeviathanWarmupFrames; w++) await NextFrame();
            string label = $"leviathan-{(active ? "loaded" : "idle")}-{i + 1}";
            StartSampling();
            long started = Stopwatch.GetTimestamp();
            for (int f = 0; f < LeviathanSampleFrames; f++)
            {
                await NextFrame();
                RecordFrame();
                if (active && f % 90 == 0 && director.ActiveBeastCount < 3)
                    SpawnLeviathanTriad(director, targetChart);
            }
            PrintWhirlpoolBudgetBreakdown(label);
            PrintLeg(label, (float)Stopwatch.GetElapsedTime(started).TotalSeconds, "wall-seconds");
        }

        director.ClearAll();
        for (int i = 0; i < 6; i++) await NextFrame();
        if (director.ActiveBeastCount != 0 || sea.ActiveRingWaveCount != 0)
            throw new InvalidOperationException($"Expected 0 beasts and 0 rings after ClearAll, got beasts={director.ActiveBeastCount}, rings={sea.ActiveRingWaveCount}.");
        if (visuals != null && (visuals.ActiveVisibleBeasts != 0 || visuals.ActiveSplashInstances != 0))
            throw new InvalidOperationException($"Expected 0 visible visuals after ClearAll, got beasts={visuals.ActiveVisibleBeasts}, splash={visuals.ActiveSplashInstances}.");
        Report("Leviathan Release probe PASSED (first appearance, A1/B1/B2/A2 worst-case 3-beast + 3-ring, and post-clear convergence).");
    }

    private async Task MeasureLeviathanFirstAppearance(VoyageLeviathanDirector director, Vector2 targetChart, IslandClock clock)
    {
        clock.SetRateMultiplier(1.0);
        for (int w = 0; w < LeviathanFirstAppearSettleFrames; w++) await NextFrame();
        StartSampling();
        long started = Stopwatch.GetTimestamp();
        SpawnLeviathanTriad(director, targetChart);
        clock.SetRateMultiplier(4.0);
        for (int f = 0; f < LeviathanFirstAppearFrames; f++)
        {
            await NextFrame();
            RecordFrame();
        }
        clock.SetRateMultiplier(1.0);
        PrintWhirlpoolBudgetBreakdown("leviathan-first-appear");
        PrintLeg("leviathan-first-appear", (float)Stopwatch.GetElapsedTime(started).TotalSeconds, "wall-seconds");
    }

    private async Task PopulateWorstCaseLeviathans(VoyageLeviathanDirector director, Vector2 targetChart, IslandClock clock)
    {
        SpawnLeviathanTriad(director, targetChart);
        // Fast-forward the first triad through splashdown + recovery so all 3 analytical 360° ring-wave slots are live.
        clock.SetRateMultiplier(4.0);
        for (int f = 0; f < 480; f++)
        {
            await NextFrame();
            if (_game.Station.Ocean.Sea.ActiveRingWaveCount >= 3 && AllBeastsPatrolling(director)) break;
        }
        clock.SetRateMultiplier(1.0);
        SpawnLeviathanTriad(director, targetChart);
        for (int f = 0; f < 90; f++) await NextFrame();
        int beasts = director.ActiveBeastCount;
        int rings = _game.Station.Ocean.Sea.ActiveRingWaveCount;
        Report($"Leviathan worst-case populated: beasts={beasts}, rings={rings}.");
        if (beasts < 3 || rings < 3)
            throw new InvalidOperationException($"Expected worst-case 3 beasts and 3 ring waves, got beasts={beasts}, rings={rings}.");
    }

    private static bool AllBeastsPatrolling(VoyageLeviathanDirector director)
    {
        var views = director.Views;
        if (views.Length < 3) return false;
        for (int i = 0; i < views.Length; i++)
            if (views[i].Action != LeviathanActionKind.PatrolSubmerged) return false;
        return true;
    }

    private void SpawnLeviathanTriad(VoyageLeviathanDirector director, Vector2 targetChart)
    {
        Vector2 local = targetChart - Runtime.Origin;
        director.TrySpawnActionAtWorld(LeviathanActionKind.BreachSlam, local + new Vector2(-42f, 0f), Vector2.Right, local, true, out _, out _);
        director.TrySpawnActionAtWorld(LeviathanActionKind.BreachSlam, local + new Vector2(42f, -22f), Vector2.Left, local, true, out _, out _);
        director.TrySpawnActionAtWorld(LeviathanActionKind.BreachSlam, local + new Vector2(0f, -55f), new Vector2(0.7f, 0.7f).Normalized(), local, true, out _, out _);
    }
}
