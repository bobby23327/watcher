using Godot;
using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

public partial class OffshoreSwellReplay
{
    private readonly record struct FrameTiming(int frame, ulong engine_frames_drawn, double wall_ms, double root_gpu_ms,
        double root_render_cpu_ms, float wave_seconds, ulong physics_frames);

    private async Task MeasureTiming()
    {
        var metadata = Metadata();
        var viewport = Root.GetViewportRid();
        var probe = new ViewportGpuTimestamps(RenderingServer.GetRenderingDevice(), viewport);
        var samples = new FrameTiming[_options.Frames];
        await DrawFrame();
        var initial = State();
        var started = DateTimeOffset.UtcNow;
        long previous = Stopwatch.GetTimestamp();
        for (int i = 0; i < samples.Length; i++)
        {
            await DrawFrame();
            long now = Stopwatch.GetTimestamp();
            samples[i] = new(i, (ulong)Engine.GetFramesDrawn(), Stopwatch.GetElapsedTime(previous, now).TotalMilliseconds,
                RenderingServer.ViewportGetMeasuredRenderTimeGpu(viewport),
                RenderingServer.ViewportGetMeasuredRenderTimeCpu(viewport), Sea.VoyageWaveSeconds, Engine.GetPhysicsFrames());
            previous = now;
            probe.Poll();
        }
        var finished = DateTimeOffset.UtcNow;
        CheckView();
        RenderingServer.ForceSync();
        SaveTiming(metadata, initial, started, finished, samples, probe);
    }

    private void SaveTiming(object metadata, object initial, DateTimeOffset started, DateTimeOffset finished,
        FrameTiming[] frames, ViewportGpuTimestamps probe)
    {
        if (frames.Any(frame => !(frame.wall_ms > 0 && frame.root_gpu_ms > 0)))
            throw new InvalidOperationException("The replay did not record a valid wall and root GPU duration per draw.");
        var stamps = probe.Read(frames.Length);
        double gpuUnits = ViewportGpuTimestamps.UnitsPerMillisecond(stamps);
        var summary = new
        {
            frame_wall_ms = Percentiles(frames.Select(frame => frame.wall_ms)),
            root_gpu_timestamp_ms = Percentiles(stamps.Select(s => (s.end - s.begin) / gpuUnits)),
            root_gpu_reported_ms = Percentiles(frames.Select(frame => frame.root_gpu_ms)),
        };
        WriteJson("timing.json", new
        {
            metadata, started_utc = started, finished_utc = finished, initial, final = State(), summary, frames,
            gpu_timestamp_units_per_ms = gpuUnits, gpu_timestamps = stamps,
            render_video_bytes = RenderingServer.GetRenderingInfo(RenderingServer.RenderingInfo.VideoMemUsed),
        });
        GD.Print($"Frame timing ms {summary}.");
    }

    private static object Percentiles(System.Collections.Generic.IEnumerable<double> samples)
    {
        var sorted = samples.Order().ToArray();
        double At(double percentile) => sorted[(int)Math.Ceiling(sorted.Length * percentile) - 1];
        return new { n = sorted.Length, p50 = At(0.50), p95 = At(0.95), p99 = At(0.99) };
    }
}
