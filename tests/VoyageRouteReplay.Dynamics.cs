using Godot;
using System;
using System.Diagnostics;
using System.Threading.Tasks;
using Watcher.Domain.Voyage;

public partial class VoyageRouteReplay
{
    private const int RogueWaveWarmupFrames = 60;
    private const int RogueWaveSampleFrames = 240;
    private const int RogueWaveFirstAppearSettleFrames = 90;
    private const int RogueWaveFirstAppearFrames = 45;

    private async Task RunRogueWaveProbes()
    {
        Runtime.SetPlayerActive(true);
        var director = Runtime.RogueWaves ?? throw new InvalidOperationException("Voyage rogue waves must be active.");
        var whirlpools = Runtime.Whirlpools;
        var sea = _game.Station.Ocean.Sea;
        var clock = _game.Station.Clock;
        director.AutoSpawnEnabled = false;
        director.ClearAll();
        if (whirlpools != null)
        {
            whirlpools.AutoSpawnEnabled = false;
            whirlpools.ClearAll();
        }

        Vector2 boatChart = FindWhirlpoolProbeOrigin(Runtime.Chart, sea.TideLevel, WhirlpoolSettings.Default);
        Vector2 targetChart = boatChart + new Vector2(0f, -135f);

        await PlaceWhirlpoolProbeCamera(boatChart, clock, sea);

        // 1. First-appearance window: exercises ocean rogue wave surface/optics + spray MultiMesh on first draw.
        await MeasureRogueWaveFirstAppearance(director, targetChart, clock);
        director.ClearAll();
        for (int i = 0; i < 12; i++) await NextFrame();

        // 2. Comparable A1 -> B1 -> B2 -> A2 steady-state benchmark at identical wave clock, lighting, and camera.
        bool[] states = HasOption("rogue-wave-pair") ? [false, true, true, false] : [true];
        for (int i = 0; i < states.Length; i++)
        {
            bool active = states[i];
            director.ClearAll();
            await PlaceWhirlpoolProbeCamera(boatChart, clock, sea);
            if (active) await PopulateWorstCaseRogueWaves(director, targetChart, clock);

            for (int w = 0; w < RogueWaveWarmupFrames; w++) await NextFrame();
            string label = $"rogue-wave-{(active ? "loaded" : "idle")}-{i + 1}";
            StartSampling();
            long started = Stopwatch.GetTimestamp();
            for (int f = 0; f < RogueWaveSampleFrames; f++)
            {
                await NextFrame();
                RecordFrame();
            }
            PrintWhirlpoolBudgetBreakdown(label);
            PrintLeg(label, (float)Stopwatch.GetElapsedTime(started).TotalSeconds, "wall-seconds");
        }

        director.ClearAll();
        for (int i = 0; i < 6; i++) await NextFrame();
        if (sea.ActiveRogueWaveCount != 0)
            throw new InvalidOperationException($"Expected 0 rogue waves after ClearAll, got {sea.ActiveRogueWaveCount}.");
        Report("RogueWave Release probe PASSED (first appearance, A1/B1/B2/A2, and post-clear convergence).");
    }

    private async Task MeasureRogueWaveFirstAppearance(VoyageRogueWaveDirector director, Vector2 targetChart, IslandClock clock)
    {
        clock.SetRateMultiplier(1.0);
        for (int w = 0; w < RogueWaveFirstAppearSettleFrames; w++) await NextFrame();
        StartSampling();
        long started = Stopwatch.GetTimestamp();
        Vector2 localTarget = targetChart - Runtime.Origin;
        if (!director.TrySpawnAtWorld(RogueWaveTier.MonsterWall, localTarget, new Vector2(-0.55f, 0.83f), ignoreClearance: true, out _, out string reason))
            throw new InvalidOperationException($"Failed to spawn MonsterWall for first-appearance probe: {reason}");
        director.TrySpawnAtWorld(RogueWaveTier.FreakWave, localTarget + new Vector2(85f, -55f), new Vector2(-0.75f, 0.66f), ignoreClearance: true, out _, out _);
        for (int f = 0; f < RogueWaveFirstAppearFrames; f++)
        {
            await NextFrame();
            RecordFrame();
        }
        PrintWhirlpoolBudgetBreakdown("rogue-wave-first-appear");
        PrintLeg("rogue-wave-first-appear", (float)Stopwatch.GetElapsedTime(started).TotalSeconds, "wall-seconds");
    }

    private async Task PopulateWorstCaseRogueWaves(VoyageRogueWaveDirector director, Vector2 targetChart, IslandClock clock)
    {
        // Spawn far enough upwind so after spin-up they sit prominently right in front of the helm camera!
        Vector2 localTarget = targetChart - Runtime.Origin;
        Vector2 dirA = new Vector2(-0.55f, 0.83f).Normalized();
        Vector2 dirB = new Vector2(0.45f, 0.89f).Normalized();
        if (!director.TrySpawnAtWorld(RogueWaveTier.MonsterWall, localTarget - dirA * 85f, dirA, ignoreClearance: true, out _, out string reason))
            throw new InvalidOperationException($"Failed to spawn MonsterWall: {reason}");
        director.TrySpawnAtWorld(RogueWaveTier.FreakWave, localTarget + new Vector2(-45f, -65f) - dirB * 85f, dirB, ignoreClearance: true, out _, out _);
        clock.SetRateMultiplier(10.0);
        for (int i = 0; i < 36; i++) await NextFrame();
        clock.SetRateMultiplier(1.0);
        Report($"RogueWave worst-case populated: active={director.ActiveCount}.");
    }
}
