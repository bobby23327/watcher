using Godot;
using System;

public partial class FftSea
{
    private readonly record struct SnapshotTick(double CycleStart, int Index)
    {
        internal bool IsAfter(SnapshotTick other) =>
            CycleStart > other.CycleStart || CycleStart == other.CycleStart && Index > other.Index;
    }

    private readonly struct SnapshotClock(float period)
    {
        // Round to near 12 Hz, but keep an integral number of interpolation segments in every cycle.
        private readonly double _segments = Math.Max(3, Math.Round((double)period * SnapshotHz));
        private double Interval => period / _segments;
        internal float Period => period;
        internal float Rate => period == 0f ? SnapshotHz : (float)(_segments / period);

        internal SnapshotTick LowerAt(float clock)
        {
            if (period == 0f) return new(0d, Mathf.FloorToInt(clock * SnapshotHz));
            double phase = (double)clock % period;
            var lower = new SnapshotTick(clock - phase, (int)Math.Floor(phase / Interval));
            var upper = Next(lower);
            // Published times are floats. Seeking an endpoint must pick its right-hand velocity at the seam, too.
            return AbsoluteSeconds(upper) == clock && AbsoluteSeconds(lower) != clock ? upper : lower;
        }

        internal SnapshotTick Next(SnapshotTick tick) => period > 0f && tick.Index + 1 >= _segments
            ? new(tick.CycleStart + period, 0) : new(tick.CycleStart, tick.Index + 1);

        internal float PhaseSeconds(SnapshotTick tick) => period == 0f
            ? tick.Index / SnapshotHz : (float)(tick.Index * Interval);

        internal float AbsoluteSeconds(SnapshotTick tick) => period == 0f
            ? tick.Index / SnapshotHz : (float)(tick.CycleStart + tick.Index * Interval);

        internal float Elapsed(SnapshotTick earlier, SnapshotTick later) => period == 0f
            ? Mathf.Max(0, later.Index - earlier.Index) / SnapshotHz
            : (float)Math.Max(0d, later.CycleStart - earlier.CycleStart + (later.Index - earlier.Index) * Interval);

        internal float Blend(float clock, SnapshotTick lower, Vector2 times)
        {
            if (period == 0f) return clock * SnapshotHz - lower.Index;
            return times.Y > times.X ? Mathf.Clamp((clock - times.X) / (times.Y - times.X), 0f, 1f) : 0f;
        }
    }
}
