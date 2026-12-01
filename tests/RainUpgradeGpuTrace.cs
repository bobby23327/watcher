using Godot;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

internal sealed class RainUpgradeGpuTrace : IDisposable
{
    private const string SequencePrefix = "rain-upgrade.frame.";
    private const string FrameBegin = "Frame Begin";
    private const string ViewportsEnd = "< Render Viewports";
    private const string ViewBegin = "vp_begin_";
    private const string ViewEnd = "vp_end_";
    private readonly record struct Stamp(string Name, ulong Cpu, ulong Gpu);
    private sealed record HardwareFrame(ulong Id, Stamp[] Stamps);
    private sealed record Decoded(int Frame, ulong Id, ulong Cpu, ulong Start, ulong End, string EndLabel, View[] Views);
    internal sealed record View(string Path, string Rid, ulong BeginTicks, ulong EndTicks);
    internal sealed record Row(int Frame, ulong RdFrame, ulong CpuUs, string BeginGpuEpochTicks, string EndLabel,
        ulong TotalTicks, double TotalMs, double RootMs, double ViewportSumMs, View[] Viewports);
    internal sealed record Result(double TicksPerMs, Row[] Frames, int[] Missing);

    private readonly SceneTree _tree;
    private readonly RenderingDevice _device;
    private readonly RainUpgradeCameraProbe _probe;
    private readonly Rid _root;
    private readonly Dictionary<string, string> _paths = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<HardwareFrame> _hardware = new();
    private readonly HashSet<string> _seenTokens = new(StringComparer.Ordinal);

    internal RainUpgradeGpuTrace(SceneTree tree, RainUpgradeCameraProbe probe)
    {
        _tree = tree;
        _probe = probe ?? throw new ArgumentNullException(nameof(probe));
        _device = RenderingServer.GetRenderingDevice() ?? throw new InvalidOperationException("GPU profiling needs a RenderingDevice.");
        _root = tree.Root.GetViewportRid();
        Register(tree.Root);
        foreach (var node in tree.Root.FindChildren("*", "SubViewport", true, false)) Register(node);
        tree.NodeAdded += Register;
    }

    private void Register(Node node)
    {
        if (node is not Viewport viewport) return;
        Rid rid = viewport.GetViewportRid();
        _paths[rid.Id.ToString(CultureInfo.InvariantCulture)] = viewport.GetPath();
        RenderingServer.ViewportSetMeasureRenderTime(rid, true);
    }

    internal void Mark(int frame) => _probe.Mark(SequencePrefix + frame.ToString(CultureInfo.InvariantCulture));

    internal void Poll() => RenderingServer.CallOnRenderThread(Callable.From(PollOnRenderThread));

    private void PollOnRenderThread()
    {
        ulong frame = _device.GetCapturedTimestampsFrame();
        uint count = _device.GetCapturedTimestampsCount();
        var stamps = new List<Stamp>();
        bool selected = false;
        for (uint i = 0; i < count; i++)
        {
            string name = _device.GetCapturedTimestampName(i);
            bool sequence = name.StartsWith(SequencePrefix, StringComparison.Ordinal);
            if (sequence) selected |= _seenTokens.Add(name);
            if (sequence || i == count - 1 || name == FrameBegin || name == ViewportsEnd ||
                name.StartsWith(ViewBegin, StringComparison.Ordinal) || name.StartsWith(ViewEnd, StringComparison.Ordinal))
                stamps.Add(new(name, _device.GetCapturedTimestampCpuTime(i), _device.GetCapturedTimestampGpuTime(i)));
        }
        if (selected) _hardware.Enqueue(new(frame, stamps.ToArray()));
    }

    internal Result Complete(int expected)
    {
        RenderingServer.ForceSync();
        var rows = _hardware.Select(Decode).OrderBy(x => x.Frame).ToArray();
        if (rows.Length == 0 || rows.Any(row => row.Frame < 0 || row.Frame >= expected))
            throw new InvalidOperationException("No valid hardware frame indices were available for this replay.");
        var calibration = rows.Select(row => new ViewportGpuTimestamps.Stamp(row.Id, row.Cpu, row.Start, row.End)).ToArray();
        double units = ViewportGpuTimestamps.UnitsPerMillisecond(calibration);
        var missing = Enumerable.Range(0, expected).Except(rows.Select(row => row.Frame)).ToArray();
        return new(units, rows.Select(row => Normalize(row, units)).ToArray(), missing);
    }

    private Decoded Decode(HardwareFrame frame)
    {
        var token = Single(frame, stamp => stamp.Name.StartsWith(SequencePrefix, StringComparison.Ordinal), "index token");
        int index = int.Parse(token.Name.AsSpan(SequencePrefix.Length), CultureInfo.InvariantCulture);
        var start = Single(frame, stamp => stamp.Name == FrameBegin, FrameBegin);
        var viewportsEnd = Single(frame, stamp => stamp.Name == ViewportsEnd, ViewportsEnd);
        var end = frame.Stamps[^1];
        if (token.Gpu < start.Gpu || token.Gpu > viewportsEnd.Gpu || start.Gpu >= viewportsEnd.Gpu || viewportsEnd.Gpu > end.Gpu)
            throw new InvalidOperationException($"The hardware frame markers are out of order in replay frame {index}.");
        return new(index, frame.Id, start.Cpu, start.Gpu, end.Gpu, end.Name, ReadViews(frame, start, viewportsEnd));
    }

    private View[] ReadViews(HardwareFrame frame, Stamp start, Stamp end)
    {
        var begins = frame.Stamps.Where(stamp => stamp.Name.StartsWith(ViewBegin, StringComparison.Ordinal)).ToArray();
        int ends = frame.Stamps.Count(stamp => stamp.Name.StartsWith(ViewEnd, StringComparison.Ordinal));
        if (begins.Length != ends || begins.Select(stamp => stamp.Name).Distinct().Count() != begins.Length)
            throw new InvalidOperationException($"Viewport queries are not balanced on RD frame {frame.Id}.");
        var views = new View[begins.Length];
        for (int i = 0; i < begins.Length; i++)
        {
            var begin = begins[i];
            string rid = begin.Name[ViewBegin.Length..];
            var finish = Single(frame, stamp => stamp.Name == ViewEnd + rid, ViewEnd + rid);
            if (begin.Gpu < start.Gpu || finish.Gpu <= begin.Gpu || finish.Gpu > end.Gpu || !_paths.TryGetValue(rid, out string path))
                throw new InvalidOperationException($"Invalid hardware viewport interval for RID {rid} on RD frame {frame.Id}.");
            views[i] = new(path, rid, begin.Gpu - start.Gpu, finish.Gpu - start.Gpu);
        }
        return views;
    }

    private Row Normalize(Decoded row, double units)
    {
        string rootRid = _root.Id.ToString(CultureInfo.InvariantCulture);
        var root = row.Views.SingleOrDefault(view => view.Rid == rootRid)
            ?? throw new InvalidOperationException($"RD frame {row.Id} is missing the root viewport.");
        ulong totalTicks = row.End - row.Start;
        double rootMs = (root.EndTicks - root.BeginTicks) / units;
        double sumMs = row.Views.Sum(view => (view.EndTicks - view.BeginTicks) / units);
        return new(row.Frame, row.Id, row.Cpu, row.Start.ToString(CultureInfo.InvariantCulture), row.EndLabel,
            totalTicks, totalTicks / units, rootMs, sumMs, row.Views);
    }

    private static Stamp Single(HardwareFrame frame, Func<Stamp, bool> predicate, string name)
    {
        var matches = frame.Stamps.Where(predicate).ToArray();
        if (matches.Length != 1)
            throw new InvalidOperationException($"Expected one '{name}' on RD frame {frame.Id}, got {matches.Length}. " +
                $"Markers: {string.Join(", ", frame.Stamps.Select(x => x.Name))}.");
        return matches[0];
    }

    public void Dispose() => _tree.NodeAdded -= Register;
}
