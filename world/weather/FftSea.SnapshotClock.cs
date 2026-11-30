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
        private double Interval => period == 0f ? 1d / SnapshotHz : period / _segments;
        internal float Period => period;
        internal float IntervalSeconds => (float)Interval;
        internal float Rate => 1f / IntervalSeconds;

        internal SnapshotTick LowerAt(double clock)
        {
            var lower = period == 0f ? new SnapshotTick(0d, (int)Math.Floor(clock * SnapshotHz)) : CycleTickAt(clock);
            var upper = Next(lower);
            // If division rounded down at a boundary, seeking still takes the right-hand velocity.
            return AbsoluteSeconds(upper) <= clock && AbsoluteSeconds(lower) < clock ? upper : lower;
        }

        private SnapshotTick CycleTickAt(double clock)
        {
            double phase = clock % period;
            int index = (int)Math.Min(Math.Floor(phase / Interval), _segments - 1);
            return new(clock - phase, index);
        }

        internal SnapshotTick Next(SnapshotTick tick) => period > 0f && tick.Index + 1 >= _segments
            ? new(tick.CycleStart + period, 0) : new(tick.CycleStart, tick.Index + 1);

        internal double PhaseSeconds(SnapshotTick tick) => period == 0f ? tick.Index / (double)SnapshotHz : tick.Index * Interval;
        internal double AbsoluteSeconds(SnapshotTick tick) => tick.CycleStart + PhaseSeconds(tick);

        internal double Elapsed(SnapshotTick earlier, SnapshotTick later) =>
            Math.Max(0d, later.CycleStart - earlier.CycleStart + (later.Index - earlier.Index) * Interval);

        internal float Blend(double clock, SnapshotTick lower) =>
            (float)Math.Clamp((clock - AbsoluteSeconds(lower)) / Interval, 0d, 1d);
    }
}
