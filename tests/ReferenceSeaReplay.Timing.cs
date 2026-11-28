using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

public partial class ReferenceSeaReplay
{
    private const int TimingFrames = 180;

    private async Task MeasureTime()
    {
        var clocks = new Dictionary<string, ViewportGpuTimestamps> { ["root"] = GpuClock(Root) };
        foreach (var target in _sea.FindChildren("*", nameof(SubViewport), true, false).OfType<SubViewport>())
            clocks.Add(_sea.GetPathTo(target).ToString(), GpuClock(target));
        await Advance(24);
        var wall = new double[TimingFrames];
        var seaCpu = new double[TimingFrames];
        long previous = Stopwatch.GetTimestamp();
        var started = DateTimeOffset.UtcNow;
        for (int i = 0; i < TimingFrames; i++)
        {
            long before = Stopwatch.GetTimestamp();
            _sea._Process(Step);
            seaCpu[i] = Stopwatch.GetElapsedTime(before).TotalMilliseconds;
            await Draw();
            long now = Stopwatch.GetTimestamp();
            wall[i] = Stopwatch.GetElapsedTime(previous, now).TotalMilliseconds;
            previous = now;
            foreach (var clock in clocks.Values) clock.Poll();
        }
        RenderingServer.ForceSync();
        SaveTime(started, wall, seaCpu, clocks);
    }

    private static ViewportGpuTimestamps GpuClock(Viewport viewport)
    {
        var rid = viewport.GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(rid, true);
        return new(RenderingServer.GetRenderingDevice(), rid);
    }

    private void SaveTime(DateTimeOffset start, double[] wall, double[] seaCpu, Dictionary<string, ViewportGpuTimestamps> clocks)
    {
        var root = clocks["root"].Read(TimingFrames);
        var frames = root.Select(s => s.frame).ToHashSet();
        double units = ViewportGpuTimestamps.UnitsPerMillisecond(root);
        var passes = new List<object>();
        foreach (var (path, clock) in clocks)
        {
            var stamps = clock.Read(0).Where(s => frames.Contains(s.frame)).ToArray();
            if (stamps.Length == 0) continue;
            var samples = stamps.Select(s => new { rd_frame = s.frame, gpu_ms = (s.end - s.begin) / units }).ToArray();
            passes.Add(new { path, samples, wall_period_mean_ms = samples.Sum(v => v.gpu_ms) / root.Length,
                gpu_ms = Percentiles(samples.Select(s => s.gpu_ms)) });
        }
        Write("timing", new { start_utc = start, finish_utc = DateTimeOffset.UtcNow, captured = root.Length,
            wall_ms = Percentiles(wall), sea_process_ms = Percentiles(seaCpu), wall_samples_ms = wall, sea_process_samples_ms = seaCpu,
            root_gpu_ms = Percentiles(root.Select(s => (s.end - s.begin) / units)), passes,
            video_bytes = RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.VideoMemUsed) });
    }

    private static object Percentiles(IEnumerable<double> values)
    {
        var sorted = values.Order().ToArray();
        double At(double q) => sorted[(int)Math.Ceiling(sorted.Length * q) - 1];
        return new { count = sorted.Length, p50 = At(0.50), p95 = At(0.95), p99 = At(0.99) };
    }
}
