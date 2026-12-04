using Godot;
using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

public partial class VoyageRouteReplay
{
    private const int OffshoreSamples = 360;
    private const int MaximumStormDriftWarmupFrames = 1800;
    private const float OffshoreProbeYaw = 0f;
    private readonly record struct OffshoreProbe(string Name, Vector2 ChartView, SeaPhenomenonKind? Large = null,
        bool Glow = false, bool FullFlotsam = false, bool StormDrift = false);

    private async Task RunOffshoreProbes()
    {
        Runtime.SetPlayerActive(true);
        Vector2 view = new(1870f, -1100f);
        OffshoreProbe[] probes =
        [
            new("empty", view),
            new("glow", view, Glow: true),
            new("flotsam", view, FullFlotsam: true),
            new("storm-drift", view, StormDrift: true),
            new("fog", view, SeaPhenomenonKind.Fog),
            new("ice", view, SeaPhenomenonKind.Ice),
            new("dual", view, SeaPhenomenonKind.Ice, Glow: true),
            new("whale", view, SeaPhenomenonKind.Whale),
        ];
        foreach (var probe in probes)
            if (ShouldMeasure(probe.Name)) await MeasureOffshorePair(probe);
    }

    private static bool ShouldMeasure(string name)
    {
        const string prefix = "offshore-case=";
        foreach (string option in OS.GetCmdlineUserArgs())
            if (option.StartsWith(prefix, StringComparison.Ordinal)) return option[prefix.Length..] == name;
        return name != "storm-drift" && (name != "whale" || HasOption("offshore-capture"));
    }

    private async Task MeasureOffshorePair(OffshoreProbe probe)
    {
        bool[] states = HasOption("offshore-pair") ? [false, true, true, false] : [!HasOption("without-offshore-encounters")];
        for (int i = 0; i < states.Length; i++)
        {
            bool active = states[i];
            Runtime.SetOffshoreForReplay(active || probe.StormDrift);
            _game.Station.Ocean.Sea.RestoreVoyageWaveTime(36);
            string label = $"offshore-{probe.Name}-{(active ? "on" : "off")}-{i + 1}";
            await PlaceOffshoreProbe(probe, active);
            await RecordOffshoreProbe(label, probe, active && i <= 1);
        }
    }

    private async Task PlaceOffshoreProbe(OffshoreProbe probe, bool active)
    {
        Runtime.SetOffshoreReplayItems(probe.FullFlotsam ? OffshoreFixtureItems(probe.ChartView) : []);
        Vector2 local = probe.ChartView - Runtime.Origin;
        Boat.Tie(new(local.X, _game.Station.SeaHeightAt(local), local.Y), OffshoreProbeYaw);
        _game.Player.TakeHelm(Boat.Seat, OffshoreProbeYaw, -0.09f);
        for (int i = 0; i < 12; i++) await NextFrame();
        if (probe.StormDrift) await PlaceStormDriftProbe(probe.ChartView, active);
        if (!active) return;
        if (probe.Large is { } large)
            Runtime.ForceOffshoreEncounter(large, probe.ChartView - Vector2.Down * LargeProbeDistance(large), 1f);
        if (probe.Glow)
            Runtime.ForceOffshoreEncounter(SeaPhenomenonKind.Bioluminescence, probe.ChartView - Vector2.Down * 21f, 1f);
    }

    private async Task PlaceStormDriftProbe(Vector2 view, bool active)
    {
        var clock = _game.Station.Clock;
        double now = clock.PlaybackSeconds;
        var sources = new OffshoreDriftSource[active ? StormDriftField.Capacity : 0];
        for (int i = 0; i < sources.Length; i++)
        {
            Vector2 position = view + new Vector2((i % 6 - 2.5f) * 12f, -i / 6 * 22f - 14f);
            sources[i] = new((ulong)i + 1, now, position.X, position.Y, 0f, 0f, clock.Hour);
        }
        Runtime.SetStormDriftReplay(new(false, 0f, 0f, sources));
        for (int i = 0; i < MaximumStormDriftWarmupFrames && !Runtime.StormDriftReplayReady; i++) await NextFrame();
        if (!Runtime.StormDriftReplayReady) throw new InvalidOperationException("Storm drift replay did not fill its track budget.");
    }

    private static float LargeProbeDistance(SeaPhenomenonKind kind) => kind switch
    {
        SeaPhenomenonKind.Fog => 21f,
        SeaPhenomenonKind.Ice => 32f,
        SeaPhenomenonKind.Whale => 115f,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private async Task RecordOffshoreProbe(string label, OffshoreProbe probe, bool capture)
    {
        for (int i = 0; i < ProbeWarmupFrames; i++) await NextFrame();
        if (capture && HasOption("offshore-capture")) CaptureOffshore(probe.Name);
        StartSampling();
        long started = Stopwatch.GetTimestamp();
        int samples = HasOption("offshore-short") ? ProbeSampleFrames : OffshoreSamples;
        for (int i = 0; i < samples; i++)
        {
            await NextFrame();
            RecordFrame();
        }
        PrintLeg(label, (float)Stopwatch.GetElapsedTime(started).TotalSeconds);
    }

    private static FlotsamVisualItem[] OffshoreFixtureItems(Vector2 center)
    {
        var items = new FlotsamVisualItem[12];
        for (int i = 0; i < 10; i++)
        {
            var kind = i < 5 ? FlotsamKind.Driftwood : i < 9 ? FlotsamKind.Container : FlotsamKind.Canister;
            Vector2 at = center + new Vector2(-29f + i % 5 * 14.5f, -20f - i / 5 * 21f);
            items[i] = new((ulong)i + 1, kind, at, i < 9 ? 1.4f : 0.36f, i * 0.5f, 1f, i * 0.53f);
        }
        items[10] = new(11, FlotsamKind.Kelp, center + new Vector2(-31, -42), 23, 0, 1, 0);
        items[11] = new(12, FlotsamKind.Kelp, center + new Vector2(30, -44), 29, 1, 1, 0);
        return items;
    }

    private void CaptureOffshore(string label)
    {
        string path = ProjectSettings.GlobalizePath(ReplayOutputPath($"offshore-{label}.png"));
        using var frame = Root.GetTexture().GetImage();
        if (frame.SavePng(path) != Error.Ok) throw new IOException($"Cannot save '{path}'.");
        Report($"Captured {path}.");
    }
}
