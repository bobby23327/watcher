using Godot;
using System;
using System.Collections.Concurrent;
using System.Linq;

internal sealed class ViewportGpuTimestamps(RenderingDevice device, string beginName, string endName)
{
    internal readonly record struct Stamp(ulong frame, ulong cpu, ulong begin, ulong end);

    private const int MaximumPendingFrames = 4;
    private readonly ConcurrentQueue<Stamp> _samples = new();
    private ulong _lastFrame = ulong.MaxValue;

    internal ViewportGpuTimestamps(RenderingDevice device, Rid viewport)
        : this(device, $"vp_begin_{viewport.Id}", $"vp_end_{viewport.Id}") { }

    internal void Poll() => RenderingServer.CallOnRenderThread(Callable.From(ReadAvailable));

    private void ReadAvailable()
    {
        ulong frame = device.GetCapturedTimestampsFrame();
        if (frame == _lastFrame) return;
        _lastFrame = frame;
        ulong begin = 0, cpu = 0;
        uint count = device.GetCapturedTimestampsCount();
        for (uint i = 0; i < count; i++)
        {
            string name = device.GetCapturedTimestampName(i);
            if (name == beginName)
            {
                begin = device.GetCapturedTimestampGpuTime(i);
                cpu = device.GetCapturedTimestampCpuTime(i);
            }
            if (name != endName || begin == 0) continue;
            _samples.Enqueue(new(frame, cpu, begin, device.GetCapturedTimestampGpuTime(i)));
            return;
        }
    }

    internal Stamp[] Read(int expected)
    {
        var samples = _samples.ToArray();
        if (samples.Length < expected - MaximumPendingFrames || samples.Any(s => s.end <= s.begin))
            throw new InvalidOperationException($"Invalid viewport GPU timestamp capture, observed {samples.Length} of {expected} frames.");
        return samples;
    }

    internal static double UnitsPerMillisecond(Stamp[] samples)
    {
        // RenderingDevice drivers expose microseconds or nanoseconds against the CPU's microsecond clock.
        double ratio = (double)(samples[^1].begin - samples[0].begin) / (samples[^1].cpu - samples[0].cpu);
        double unitsPerCpuMicrosecond = ratio > 100 ? 1000 : 1;
        if (!double.IsFinite(ratio) || Math.Abs(ratio / unitsPerCpuMicrosecond - 1d) > 0.20)
            throw new InvalidOperationException($"Unexpected GPU-to-CPU timestamp clock ratio {ratio}.");
        return unitsPerCpuMicrosecond * 1000;
    }

    internal static string Describe(Stamp[] samples)
    {
        double units = UnitsPerMillisecond(samples);
        var times = samples.Select(stamp => (stamp.end - stamp.begin) / units).Order().ToArray();
        double At(double fraction) => times[(int)Math.Ceiling(times.Length * fraction) - 1];
        return FormattableString.Invariant($"{At(.5):F4}/{At(.95):F4}/{At(.99):F4}");
    }
}
