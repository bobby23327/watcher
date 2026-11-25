using Godot;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;

internal sealed class ShoreStormTimingQueries
{
    private const string SamplePrefix = "shore-replay.sample.";
    private const string FullBegin = "shore-replay.native.begin", FullEnd = "shore-replay.native.end";
    private const int NoRequest = -1;
    private readonly record struct Info(string Scene, int SourceFrame, Surf.SprayResolution Mode, Rid View);
    private readonly record struct Stamp(string Name, ulong Cpu, ulong Gpu);
    private sealed record Frame(ulong Id, Stamp[] Stamps);
    private readonly record struct Result(Info Info, ulong Frame, ulong Cpu, ulong Gpu, ulong Draw, ulong Resolve);
    private readonly List<Info> _requests = [];
    private readonly ConcurrentQueue<Frame> _frames = new();
    private int _full = NoRequest, _half = NoRequest;
    private ulong? _lastCapturedFrame;

    internal void Request(string scene, int frame, Surf.SprayResolution mode, Rid view)
    {
        CheckIssued();
        int token = _requests.Count;
        _requests.Add(new(scene, frame, mode, view));
        if (mode == Surf.SprayResolution.Full) Interlocked.Exchange(ref _full, token);
        else Interlocked.Exchange(ref _half, token);
    }

    internal void CheckIssued()
    {
        if (Volatile.Read(ref _full) >= 0 || Volatile.Read(ref _half) >= 0)
            throw new InvalidOperationException("The requested spray query did not reach its camera.");
    }

    internal void BeginFull()
    {
        var rd = RenderingServer.GetRenderingDevice();
        int token = Interlocked.Exchange(ref _full, NoRequest);
        if (token >= 0) rd.CaptureTimestamp(SamplePrefix + token);
        rd.CaptureTimestamp(FullBegin);
    }

    internal void EndFull() => RenderingServer.GetRenderingDevice().CaptureTimestamp(FullEnd);

    internal void MarkHalf()
    {
        int token = Interlocked.Exchange(ref _half, NoRequest);
        if (token >= 0) RenderingServer.GetRenderingDevice().CaptureTimestamp(SamplePrefix + token);
    }

    internal void Poll() => RenderingServer.CallOnRenderThread(Callable.From(Read));

    private void Read()
    {
        var rd = RenderingServer.GetRenderingDevice();
        ulong id = rd.GetCapturedTimestampsFrame();
        if (_lastCapturedFrame == id) return;
        _lastCapturedFrame = id;
        uint count = rd.GetCapturedTimestampsCount();
        var stamps = new List<Stamp>();
        bool selected = false;
        for (uint i = 0; i < count; i++)
        {
            string name = rd.GetCapturedTimestampName(i);
            bool tag = name.StartsWith(SamplePrefix, StringComparison.Ordinal);
            selected |= tag;
            if (tag || name.StartsWith("vp_", StringComparison.Ordinal) || name == FullBegin || name == FullEnd ||
                name == ShoreSprayResolveEffect.BeginMarker || name == ShoreSprayResolveEffect.EndMarker)
                stamps.Add(new(name, rd.GetCapturedTimestampCpuTime(i), rd.GetCapturedTimestampGpuTime(i)));
        }
        if (selected) _frames.Enqueue(new(id, stamps.ToArray()));
    }

    private static ulong Elapsed(Frame frame, string begin, string end)
    {
        var starts = frame.Stamps.Where(x => x.Name == begin).ToArray();
        var stops = frame.Stamps.Where(x => x.Name == end).ToArray();
        if (starts.Length != 1 || stops.Length != 1 || stops[0].Gpu <= starts[0].Gpu)
            throw new InvalidOperationException($"Missing or ambiguous GPU interval {begin} / {end} on RD frame {frame.Id} " +
                $"({starts.Length} starts, {stops.Length} ends). Tags: {string.Join(", ", frame.Stamps.Select(x => x.Name))}.");
        return stops[0].Gpu - starts[0].Gpu;
    }

    private Result Decode(Frame frame)
    {
        var tag = frame.Stamps.Single(x => x.Name.StartsWith(SamplePrefix, StringComparison.Ordinal));
        int token = int.Parse(tag.Name.AsSpan(SamplePrefix.Length), CultureInfo.InvariantCulture);
        var info = _requests[token];
        bool full = info.Mode == Surf.SprayResolution.Full;
        ulong draw = full ? Elapsed(frame, FullBegin, FullEnd) :
            Elapsed(frame, "vp_begin_" + info.View.Id, "vp_end_" + info.View.Id);
        ulong resolve = full ? 0 : Elapsed(frame, ShoreSprayResolveEffect.BeginMarker, ShoreSprayResolveEffect.EndMarker);
        return new(info, frame.Id, tag.Cpu, tag.Gpu, draw, resolve);
    }

    internal void Report(string csvPath)
    {
        var rows = _frames.Select(Decode).OrderBy(x => x.Frame).ToArray();
        if (rows.Length < 2 || rows.Length != _requests.Count || rows.Select(x => x.Info).Distinct().Count() != _requests.Count)
            throw new InvalidOperationException($"Expected {_requests.Count} distinct spray queries, got {rows.Length}.");
        double units = UnitsPerMs(rows);
        string csv = ProjectSettings.GlobalizePath(csvPath);
        Directory.CreateDirectory(Path.GetDirectoryName(csv) ?? throw new ArgumentException("Missing CSV directory."));
        using var file = new StreamWriter(csv);
        file.WriteLine("scene,source_frame,mode,rd_frame,tag_cpu_us,tag_gpu_ticks,draw_ticks,resolve_ticks,ticks_per_ms,draw_ms,resolve_ms,total_ms");
        foreach (var row in rows)
        {
            double draw = row.Draw / units, resolve = row.Resolve / units;
            file.WriteLine(FormattableString.Invariant($"{row.Info.Scene},{row.Info.SourceFrame},{row.Info.Mode},{row.Frame},{row.Cpu},{row.Gpu},{row.Draw},{row.Resolve},{units},{draw:F6},{resolve:F6},{draw+resolve:F6}"));
        }
        foreach (var group in rows.GroupBy(x => (x.Info.Scene, x.Info.Mode)))
        {
            var sorted = group.OrderBy(x => x.Draw + x.Resolve).ToArray();
            int p95 = (int)Math.Ceiling(0.95 * sorted.Length) - 1;
            GD.Print($"{group.Key}, {sorted.Length} frames: GPU P95 {(sorted[p95].Draw + sorted[p95].Resolve) / units:F4} ms; " +
                $"max {(sorted[^1].Draw + sorted[^1].Resolve) / units:F4} ms (source {sorted[^1].Info.SourceFrame}, RD {sorted[^1].Frame}).");
        }
    }

    private static double UnitsPerMs(Result[] rows)
    {
        double cpuUs = (double)rows[^1].Cpu - rows[0].Cpu, gpuTicks = (double)rows[^1].Gpu - rows[0].Gpu;
        if (cpuUs <= 0 || gpuTicks <= 0) throw new InvalidOperationException("The CPU and GPU clocks did not advance.");
        double ratio = gpuTicks / cpuUs;
        double ticksPerUs = ratio > 100 ? 1000 : 1;
        if (Math.Abs(ratio / ticksPerUs - 1) > 0.20)
            throw new InvalidOperationException($"Ambiguous GPU timestamp units, GPU ticks / CPU us = {ratio:F2}.");
        GD.Print($"GPU timestamp calibration: {ratio:F3} ticks / CPU us. Adapter: {RenderingServer.GetVideoAdapterName()}.");
        return ticksPerUs * 1000;
    }
}
