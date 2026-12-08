using Godot;
using System;
using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Linq;

internal sealed class CloudReplayTimestamps(RenderingDevice device)
{
    internal enum HistoryExpectation { Steady, CameraCut, ChangingDischarge }

    private readonly record struct Sample(ulong Frame, string Reset, ulong Cpu, ulong Begin, ulong Trace, ulong Composite, ulong Msaa);
    private readonly ConcurrentQueue<Sample> _samples = new();
    private ulong _lastFrame = ulong.MaxValue;

    internal void Begin() => _samples.Clear();

    internal void Poll() => RenderingServer.CallOnRenderThread(Callable.From(ReadAvailable));

    private void ReadAvailable()
    {
        ulong frame = device.GetCapturedTimestampsFrame();
        if (frame == _lastFrame) return;
        _lastFrame = frame;
        uint count = device.GetCapturedTimestampsCount();
        for (uint index = 0; index + 4 < count; index++)
        {
            string tag = device.GetCapturedTimestampName(index);
            if (!tag.StartsWith(CloudRenderGpu.TraceStart, StringComparison.Ordinal)) continue;
            if (device.GetCapturedTimestampName(index + 1) != CloudRenderGpu.DepthEnd
                || device.GetCapturedTimestampName(index + 2) != CloudRenderGpu.TraceEnd
                || device.GetCapturedTimestampName(index + 3) != CloudRenderGpu.CompositeEnd
                || device.GetCapturedTimestampName(index + 4) != CloudRenderGpu.MsaaEnd)
                continue;
            _samples.Enqueue(new(frame, tag[CloudRenderGpu.TraceStart.Length..], device.GetCapturedTimestampCpuTime(index),
                device.GetCapturedTimestampGpuTime(index), device.GetCapturedTimestampGpuTime(index + 2),
                device.GetCapturedTimestampGpuTime(index + 3), device.GetCapturedTimestampGpuTime(index + 4)));
        }
    }

    internal void Save(string path, int expectedCount, HistoryExpectation expectation)
    {
        var samples = _samples.ToArray();
        string reset = VerifyHistory(path, expectedCount, expectation, samples);
        double unitsPerMillisecond = UnitsPerMillisecond(samples);
        using var csv = new StreamWriter(path);
        csv.WriteLine("frame,history_reset,trace_ms,composite_ms,msaa_ms,cloud_ms");
        foreach (var sample in samples) csv.WriteLine(WriteSample(sample, unitsPerMillisecond));
        var times = samples.Select(s => (s.Msaa - s.Begin) / unitsPerMillisecond).Order().ToArray();
        var label = Path.GetFileNameWithoutExtension(path);
        GD.Print(FormattableString.Invariant($"{label} {reset} n={times.Length} cloud GPU p50={Percentile(times, 0.50):F3} ms p95={Percentile(times, 0.95):F3} ms p99={Percentile(times, 0.99):F3} ms"));
    }

    private static string VerifyHistory(string path, int expectedCount, HistoryExpectation expectation, Sample[] samples)
    {
        var observed = samples.GroupBy(sample => sample.Reset).ToArray();
        if (samples.Length == expectedCount && observed.Length == 1 && Matches(expectation, observed[0].Key))
            return observed[0].Key;
        throw new InvalidOperationException($"{Path.GetFileName(path)} expected {expectedCount} {expectation} frames, observed " +
            string.Join(", ", observed.Select(group => $"{group.Count()} × {group.Key}")) + ".");
    }

    private static bool Matches(HistoryExpectation expectation, string reset) => expectation switch
    {
        HistoryExpectation.Steady => reset == nameof(CloudRenderEffect.HistoryReset.None),
        HistoryExpectation.CameraCut => reset == nameof(CloudRenderEffect.HistoryReset.Camera),
        // The baseline discarded weather history on every discharge change.
        HistoryExpectation.ChangingDischarge => reset is "Flash" or nameof(CloudRenderEffect.HistoryReset.None),
        _ => throw new ArgumentOutOfRangeException(nameof(expectation)),
    };

    private static double UnitsPerMillisecond(Sample[] samples)
    {
        if (samples.Any(s => s.Begin >= s.Trace || s.Trace >= s.Composite || s.Composite >= s.Msaa))
            throw new InvalidOperationException("GPU timestamps must advance at every render stage.");
        double ratio = (double)(samples[^1].Begin - samples[0].Begin) / (samples[^1].Cpu - samples[0].Cpu);
        // The GPU clock is reported in different units by different drivers.
        double gpuUnitsPerCpuMicrosecond = ratio > 100 ? 1000 : 1;
        if (Math.Abs(ratio / gpuUnitsPerCpuMicrosecond - 1.0) > 0.20)
            throw new InvalidOperationException($"Ambiguous GPU/CPU timestamp clock ratio {ratio}.");
        return gpuUnitsPerCpuMicrosecond * 1000;
    }

    private static string WriteSample(Sample sample, double units) => string.Create(CultureInfo.InvariantCulture,
        $"{sample.Frame},{sample.Reset},{(sample.Trace - sample.Begin) / units:F6},{(sample.Composite - sample.Trace) / units:F6},{(sample.Msaa - sample.Composite) / units:F6},{(sample.Msaa - sample.Begin) / units:F6}");

    private static double Percentile(double[] sorted, double fraction) => sorted[(int)Math.Ceiling(sorted.Length * fraction) - 1];
}
