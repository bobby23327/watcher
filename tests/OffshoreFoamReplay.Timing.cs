using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

public partial class OffshoreFoamReplay
{
    private const int TimingFrames = 180;

    private async Task Measure(bool baseline)
    {
        var passes = _sea.GetNodeOrNull("OffshoreFoam")?.GetChildren().OfType<SubViewport>().ToArray() ?? [];
        Require(passes.Length == (baseline ? 0 : 2), "Timing-baseline requires the unmodified sea. Timing requires both history viewports.");
        var root = MeasureViewport(Root);
        var history = passes.Select(MeasureViewport).ToArray();
        await Advance(24);
        var wall = new double[TimingFrames];
        long previous = Stopwatch.GetTimestamp();
        for (int i = 0; i < wall.Length; i++)
        {
            await Advance(1);
            long now = Stopwatch.GetTimestamp();
            wall[i] = Stopwatch.GetElapsedTime(previous, now).TotalMilliseconds;
            previous = now;
            root.Poll();
            foreach (var pass in history) pass.Poll();
        }
        RenderingServer.ForceSync();
        SaveTiming(wall, root, history);
    }

    private static ViewportGpuTimestamps MeasureViewport(Viewport view)
    {
        var rid = view.GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(rid, true);
        return new(RenderingServer.GetRenderingDevice(), rid);
    }

    private void SaveTiming(double[] wall, ViewportGpuTimestamps root, ViewportGpuTimestamps[] history)
    {
        var main = root.Read(TimingFrames);
        double units = ViewportGpuTimestamps.UnitsPerMillisecond(main);
        double Milliseconds(ViewportGpuTimestamps.Stamp stamp) => (stamp.end - stamp.begin) / units;
        var visibleFrames = main.Select(stamp => stamp.frame).ToHashSet();
        var updated = history.SelectMany(pass => pass.Read(0)).Where(s => visibleFrames.Contains(s.frame)).ToDictionary(s => s.frame, Milliseconds);
        var samples = main.Select(s => new { rd_frame = s.frame, root_ms = Milliseconds(s), history_ms = updated.GetValueOrDefault(s.frame) }).ToArray();
        Require(history.Length == 0 || updated.Count >= TimingFrames / 12, "Too few offshore history GPU updates were measured.");
        var rootMs = samples.Select(s => s.root_ms);
        var result = new
        {
            wall = Percentiles(wall), root = Percentiles(rootMs), history_dispatch = Percentiles(updated.Values),
            history_per_draw_mean_ms = updated.Values.Sum() / main.Length,
            combined = Percentiles(samples.Select(s => s.root_ms + s.history_ms)), gpu_ticks_per_ms = units,
            video_bytes = RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.VideoMemUsed), wall_ms = wall, samples,
        };
        WriteJson("timing", result);
        GD.Print($"GPU root {result.root}, history {result.history_dispatch}, wall {result.wall} ms");
    }

    private static object Percentiles(IEnumerable<double> values)
    {
        var sorted = values.Order().ToArray();
        double? At(double fraction) => sorted.Length == 0 ? null : sorted[(int)Math.Ceiling(sorted.Length * fraction) - 1];
        return new { n = sorted.Length, p50 = At(0.50), p95 = At(0.95) };
    }
}
