using Godot;
using System;
using System.Diagnostics;
using Stage = Godot.CompositorEffect.EffectCallbackTypeEnum;

internal sealed partial class VoyageReplayAudit
{
    private sealed class RenderTrace : IDisposable
    {
        private static readonly Stage[] Stages = [Stage.PreOpaque, Stage.PostOpaque, Stage.PostSky,
            Stage.PreTransparent, Stage.PostTransparent];
        private const ulong LongRenderGapUsec = 20_000;
        private const string NativeEndMarker = "Voyage: end of PostTransparent";
        private readonly long[] _stamps = new long[Stages.Length + 1];
        private readonly Span[] _intervals = new Span[Stages.Length + 2];
        private readonly Camera3D _eye;
        private readonly Compositor _original, _traced;

        internal RenderTrace(Camera3D eye, Func<string, Span> add)
        {
            _eye = eye;
            _original = eye.Compositor ?? throw new InvalidOperationException("The replay camera needs its gameplay compositor.");
            var effects = new Godot.Collections.Array<CompositorEffect>();
            for (int i = 0; i < Stages.Length; i++)
            {
                int index = i;
                _intervals[i] = add($"draw_until_{Stages[i]}");
                effects.Add(new RenderStamp { EffectCallbackType = Stages[i],
                    Observe = () => _stamps[index] = Stopwatch.GetTimestamp() });
            }
            foreach (var effect in _original.CompositorEffects) effects.Add(effect);
            _intervals[Stages.Length] = add("draw_PostTransparent_effects");
            effects.Add(new RenderStamp { EffectCallbackType = Stage.PostTransparent,
                Observe = ObserveEndOfTransparency });
            _intervals[^1] = add("draw_until_FramePostDraw");
            _traced = new Compositor { CompositorEffects = effects };
            _eye.Compositor = _traced;
        }

        private void ObserveEndOfTransparency()
        {
            _stamps[^1] = Stopwatch.GetTimestamp();
            var device = RenderingServer.GetRenderingDevice();
            ReportNativeGaps(device);
            device.CaptureTimestamp(NativeEndMarker);
        }

        private static void ReportNativeGaps(RenderingDevice device)
        {
            uint count = device.GetCapturedTimestampsCount();
            for (uint i = 1; i < count; i++)
            {
                ulong before = device.GetCapturedTimestampCpuTime(i - 1);
                ulong after = device.GetCapturedTimestampCpuTime(i);
                if (after < before || after - before < LongRenderGapUsec) continue;
                GD.Print($"Native render CPU gap {after - before} us ({before} to {after}, {i}/{count}): " +
                    $"{device.GetCapturedTimestampName(i - 1)} -> {device.GetCapturedTimestampName(i)}.");
            }
        }

        internal void Reset() => Array.Clear(_stamps);

        internal void Record(long start, long end)
        {
            long previous = start;
            foreach (long stamp in _stamps)
            {
                if (stamp < previous || stamp > end) return;
                previous = stamp;
            }
            for (int i = 0; i < _stamps.Length; i++)
            {
                _intervals[i].Record(_stamps[i] - start);
                start = _stamps[i];
            }
            _intervals[^1].Record(end - start);
        }

        public void Dispose()
        {
            _eye.Compositor = _original;
            _traced.Dispose();
        }
    }

    private partial class RenderStamp : CompositorEffect
    {
        internal Action Observe;
        public override void _RenderCallback(int stage, RenderData data) => Observe();
    }
}
