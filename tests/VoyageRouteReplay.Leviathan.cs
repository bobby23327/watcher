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
    private const int LeviathanTriadSize = 3;
    private const int LeviathanRecoveryTimeoutSeconds = 20;
    private const double LeviathanSecondBreachWarmupSeconds = 1.5d;
    private const double LeviathanLoadingClockRate = 1d;

    private async Task RunLeviathanProbes()
    {
        Runtime.SetPlayerActive(true);
        var director = Runtime.Leviathans ?? throw new InvalidOperationException("Voyage leviathan director must be active.");
        var sea = _game.Station.Ocean.Sea;
        var clock = _game.Station.Clock;
        IsolateLeviathanProbe(director);

        Vector2 boatChart = FindWhirlpoolProbeOrigin(Runtime.Chart, sea.TideLevel, WhirlpoolSettings.Default);
        Vector2 targetChart = boatChart + new Vector2(0f, -125f);
        await PlaceWhirlpoolProbeCamera(boatChart, clock, sea);

        await MeasureLeviathanFirstAppearance(director, targetChart, clock);
        director.ClearAll();
        for (int i = 0; i < 12; i++) await NextFrame();

        bool[] states = HasOption("leviathan-pair") ? [false, true, true, false] : [true];
        for (int i = 0; i < states.Length; i++)
            await MeasureLeviathanRound(director, boatChart, targetChart, states[i], i + 1);
        await ClearLeviathanProbe(director, sea);
        Report("Leviathan Release probe PASSED (first appearance, A1/B1/B2/A2 worst-case 3-beast + 3-ring, and post-clear convergence).");
    }

    private void IsolateLeviathanProbe(VoyageLeviathanDirector director)
    {
        director.AutoSpawnEnabled = false;
        director.BypassLighthouse = true;
        director.ClearAll();
        if (Runtime.RogueWaves is { } rogueWaves)
        {
            rogueWaves.AutoSpawnEnabled = false;
            rogueWaves.ClearAll();
        }
        if (Runtime.Whirlpools is { } whirlpools)
        {
            whirlpools.AutoSpawnEnabled = false;
            whirlpools.ClearAll();
        }
    }

    private async Task MeasureLeviathanRound(VoyageLeviathanDirector director, Vector2 boatChart, Vector2 targetChart,
        bool active, int round)
    {
        var sea = _game.Station.Ocean.Sea;
        var clock = _game.Station.Clock;
        director.ClearAll();
        await PlaceWhirlpoolProbeCamera(boatChart, clock, sea);
        if (active) await PopulateWorstCaseLeviathans(director, targetChart, clock, sea);
        for (int w = 0; w < LeviathanWarmupFrames; w++) await NextFrame();
        string label = $"leviathan-{(active ? "loaded" : "idle")}-{round}";
        if (active) RequireLoadedLeviathanRound(director, sea, label);

        StartSampling();
        long started = Stopwatch.GetTimestamp();
        for (int f = 0; f < LeviathanSampleFrames; f++)
        {
            await NextFrame();
            RecordFrame();
        }
        PrintWhirlpoolBudgetBreakdown(label);
        PrintLeg(label, (float)Stopwatch.GetElapsedTime(started).TotalSeconds, "wall-seconds");
    }

    private async Task ClearLeviathanProbe(VoyageLeviathanDirector director, Ocean sea)
    {
        director.ClearAll();
        for (int i = 0; i < 6; i++) await NextFrame();
        if (director.ActiveBeastCount != 0 || sea.ActiveRingWaveCount != 0)
            throw new InvalidOperationException($"Expected 0 beasts and 0 rings after ClearAll, got beasts={director.ActiveBeastCount}, rings={sea.ActiveRingWaveCount}.");
        if (Runtime.LeviathanVisuals is { } visuals && (visuals.ActiveVisibleBeasts != 0 || visuals.ActiveSplashInstances != 0))
            throw new InvalidOperationException($"Expected 0 visible visuals after ClearAll, got beasts={visuals.ActiveVisibleBeasts}, splash={visuals.ActiveSplashInstances}.");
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

    private async Task PopulateWorstCaseLeviathans(VoyageLeviathanDirector director, Vector2 targetChart, IslandClock clock, Ocean sea)
    {
        if (clock.SetRateMultiplier(LeviathanLoadingClockRate) != Error.Ok)
            throw new InvalidOperationException("Cannot set the leviathan loading clock to real time.");
        director.Reset(BudgetReplaySeed);
        // Let the reseeded director observe the world before the first forced breach.
        await ToSignal(_tree, SceneTree.SignalName.PhysicsFrame);
        await ToSignal(_tree, SceneTree.SignalName.PhysicsFrame);
        SpawnLeviathanTriad(director, targetChart);
        await WaitForPublishedLeviathanRings(director, sea);
        SpawnLeviathanTriad(director, targetChart);
        int warmupTicks = (int)Math.Ceiling(LeviathanSecondBreachWarmupSeconds * Engine.PhysicsTicksPerSecond);
        for (int tick = 0; tick < warmupTicks; tick++) await ToSignal(_tree, SceneTree.SignalName.PhysicsFrame);
    }

    private async Task WaitForPublishedLeviathanRings(VoyageLeviathanDirector director, Ocean sea)
    {
        int timeoutTicks = LeviathanRecoveryTimeoutSeconds * Engine.PhysicsTicksPerSecond;
        for (int tick = 0; tick < timeoutTicks; tick++)
        {
            await ToSignal(_tree, SceneTree.SignalName.PhysicsFrame);
            if (sea.ActiveRingWaveCount == LeviathanTriadSize && AllBeastsPatrolling(director)) return;
        }
        throw new TimeoutException($"Three leviathans did not publish their rings and resume patrol within {LeviathanRecoveryTimeoutSeconds} simulation seconds " +
            $"(beasts={director.ActiveBeastCount}, rings={sea.ActiveRingWaveCount}, patrolling={AllBeastsPatrolling(director)}).");
    }

    private void RequireLoadedLeviathanRound(VoyageLeviathanDirector director, Ocean sea, string label)
    {
        int beasts = director.ActiveBeastCount;
        int rings = sea.ActiveRingWaveCount;
        if (beasts != LeviathanTriadSize || rings != LeviathanTriadSize)
            throw new InvalidOperationException($"{label}: expected 3 beasts and 3 published rings, got beasts={beasts}, rings={rings}.");
        Report($"{label} populated: beasts={beasts}, rings={rings}, seed={BudgetReplaySeed}.");
    }

    private static bool AllBeastsPatrolling(VoyageLeviathanDirector director)
    {
        var views = director.Views;
        if (views.Length != LeviathanTriadSize) return false;
        for (int i = 0; i < views.Length; i++)
            if (views[i].Action != LeviathanActionKind.PatrolSubmerged) return false;
        return true;
    }

    private void SpawnLeviathanTriad(VoyageLeviathanDirector director, Vector2 targetChart)
    {
        Vector2 local = targetChart - Runtime.Origin;
        ulong port = SpawnLeviathan(director, local + new Vector2(-42f, 0f), Vector2.Right, local);
        ulong starboard = SpawnLeviathan(director, local + new Vector2(42f, -22f), Vector2.Left, local);
        ulong forward = SpawnLeviathan(director, local + new Vector2(0f, -55f), Vector2.One.Normalized(), local);
        if (port == starboard || port == forward || starboard == forward)
            throw new InvalidOperationException($"Expected three distinct breaching leviathans, got IDs {port}, {starboard}, {forward}.");
    }

    private static ulong SpawnLeviathan(VoyageLeviathanDirector director, Vector2 spawn, Vector2 heading, Vector2 target)
    {
        if (!director.TrySpawnActionAtWorld(LeviathanActionKind.BreachSlam, spawn, heading, target,
                ignoreClearance: true, out ulong id, out string reason))
            throw new InvalidOperationException($"Cannot force a leviathan breach at {spawn}: {reason}.");
        return id;
    }
}
