using System;

internal sealed class DebugFrameIntervals
{
    private const int Capacity = 240;
    private const double MicrosecondsPerMillisecond = 1000d;
    private readonly double[] _samples = new double[Capacity];
    private readonly double[] _sorted = new double[Capacity];
    private ulong _previous;
    private int _next;

    internal int Count { get; private set; }

    internal void Reset()
    {
        _previous = 0;
        _next = 0;
        Count = 0;
    }

    internal void Append(ulong microseconds)
    {
        if (_previous > 0 && microseconds > _previous)
        {
            _samples[_next] = (microseconds - _previous) / MicrosecondsPerMillisecond;
            _next = (_next + 1) % Capacity;
            Count = Math.Min(Count + 1, Capacity);
        }
        _previous = microseconds;
    }

    internal (double Median, double P95, double P99) Percentiles()
    {
        if (Count == 0) throw new InvalidOperationException("Collect frame intervals before reading percentiles.");
        Array.Copy(_samples, _sorted, Count);
        Array.Sort(_sorted, 0, Count);
        return (NearestRank(0.50), NearestRank(0.95), NearestRank(0.99));
    }

    private double NearestRank(double quantile) => _sorted[(int)Math.Ceiling(Count * quantile) - 1];
}
