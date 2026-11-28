using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

public partial class OffshoreFoamReplay
{
    private const int TimingFrames = 180;
    private sealed record HistoryProbe(string Level, ViewportGpuTimestamps Clock);
    private readonly record struct DrawTime(ulong rd_frame, double root_ms, double near_ms, double far_ms, double bands_ms,
            double contact_ms, double upper_ms, double lower_ms)
    {
        public double history_ms => near_ms + far_ms + bands_ms + contact_ms + upper_ms + lower_ms;
    }

    private async Task Measure(bool baseline, bool withBuoy)
    {
        var passes = _sea.GetNodeOrNull("OffshoreFoam")?.FindChildren("*", nameof(SubViewport), true, false).OfType<SubViewport>().ToArray() ?? [];
        Require(baseline ? passes.Length is 0 or 2 : passes.Length == (withBuoy ? 10 : 6), $"Unexpected offshore target count: {passes.Length}.");
        var root = MeasureViewport(Root);
        var history = passes.Select(view => new HistoryProbe(HistoryLevel(view), MeasureViewport(view))).ToArray();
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
            foreach (var pass in history) pass.Clock.Poll();
        }
        RenderingServer.ForceSync();
        SaveTiming(wall, root, history);
    }

    private static string HistoryLevel(SubViewport view)
    {
        string name = view.Name;
        if (name.StartsWith("NearWave", StringComparison.Ordinal)) return "near";
        if (name.StartsWith("BandFilms", StringComparison.Ordinal)) return "bands";
        if (name.StartsWith("ContactFilm", StringComparison.Ordinal)) return "contact";
        return name switch { "UpperContact" => "upper", "LowerContact" => "lower", _ => "far" };
    }

    private static ViewportGpuTimestamps MeasureViewport(Viewport view)
    {
        var rid = view.GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(rid, true);
        return new(RenderingServer.GetRenderingDevice(), rid);
    }

    private static DrawTime[] ReadDraws(ViewportGpuTimestamps.Stamp[] main, double units, HistoryProbe[] history)
    {
        double Milliseconds(ViewportGpuTimestamps.Stamp stamp) => (stamp.end - stamp.begin) / units;
        var visibleFrames = main.Select(stamp => stamp.frame).ToHashSet();
        var levels = history.SelectMany(pass => pass.Clock.Read(0).Where(s => visibleFrames.Contains(s.frame))
            .Select(s => (pass.Level, s.frame, ms: Milliseconds(s)))).ToDictionary(s => (s.Level, s.frame), s => s.ms);
        double Read(string level, ulong frame) => levels.GetValueOrDefault((level, frame));
        return main.Select(s => new DrawTime(s.frame, Milliseconds(s), Read("near", s.frame), Read("far", s.frame),
            Read("bands", s.frame), Read("contact", s.frame), Read("upper", s.frame), Read("lower", s.frame))).ToArray();
    }

    private void SaveTiming(double[] wall, ViewportGpuTimestamps root, HistoryProbe[] history)
    {
        var main = root.Read(TimingFrames);
        double units = ViewportGpuTimestamps.UnitsPerMillisecond(main);
        var samples = ReadDraws(main, units, history);
        var sums = samples.Where(s => s.history_ms > 0).Select(s => s.history_ms).ToArray();
        Require(history.Length == 0 || sums.Length >= TimingFrames / 12, "Too few offshore history GPU updates were measured.");
        var contacts = samples.Where(s => s.contact_ms > 0).ToArray();
        Require(!history.Any(p => p.Level == "contact") || (contacts.Length >= TimingFrames / 12 && contacts.All(s => s.upper_ms > 0 && s.lower_ms > 0)),
            "The live contact dispatch is missing paired top and bottom GPU timestamps.");
        var result = new
        {
            wall = Percentiles(wall), root = Percentiles(samples.Select(s => s.root_ms)), history_dispatch = Percentiles(sums),
            history_per_draw_mean_ms = samples.Average(s => s.history_ms),
            band_dispatch = Percentiles(samples.Where(s => s.bands_ms > 0).Select(s => s.bands_ms)),
            band_per_draw_mean_ms = samples.Average(s => s.bands_ms),
            contact_dispatch = Percentiles(contacts.Select(s => s.contact_ms)), contact_per_draw_mean_ms = samples.Average(s => s.contact_ms),
            contact_capture_dispatch = Percentiles(contacts.Select(s => s.upper_ms + s.lower_ms)),
            contact_capture_per_draw_mean_ms = samples.Average(s => s.upper_ms + s.lower_ms),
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
