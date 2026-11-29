using System;

namespace Watcher.Domain.Acoustics;

public readonly record struct AcousticPoint(double X, double Y, double Z)
{
    internal bool IsFinite => double.IsFinite(X) && double.IsFinite(Y) && double.IsFinite(Z);

    internal double DistanceTo(AcousticPoint other) =>
        double.Hypot(double.Hypot(X - other.X, Z - other.Z), Y - other.Y);
}

public readonly record struct AcousticArrival(AcousticPoint Source, int Sequence, double Distance);

public sealed class AcousticWavefronts
{
    public const int SoundSpeed = 343;

    private readonly record struct Wave(AcousticPoint Source, int Sequence, double Started, double? Distance = null);

    private readonly Wave[] _waves;
    private readonly double _audibleRange;
    private int? _lastSequence;
    private double _lastCollected = double.NegativeInfinity;

    public int PendingCount { get; private set; }

    public AcousticWavefronts(int capacity, double audibleRange)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        if (!double.IsFinite(audibleRange) || audibleRange <= 0)
            throw new ArgumentOutOfRangeException(nameof(audibleRange));
        _waves = new Wave[capacity];
        _audibleRange = audibleRange;
    }

    // The producer assigns increasing IDs. Rejected additions do not consume an ID.
    public bool TryAdd(AcousticPoint source, int sequence, double started)
    {
        if (!source.IsFinite) throw new ArgumentOutOfRangeException(nameof(source));
        if (!double.IsFinite(started)) throw new ArgumentOutOfRangeException(nameof(started));
        if (sequence <= _lastSequence || PendingCount == _waves.Length) return false;

        _waves[PendingCount++] = new(source, sequence, started);
        _lastSequence = sequence;
        return true;
    }

    public int Collect(double now, AcousticPoint? listener, Span<AcousticArrival> arrivals)
    {
        if (!double.IsFinite(now) || now < _lastCollected) throw new ArgumentOutOfRangeException(nameof(now));
        if (listener is { IsFinite: false }) throw new ArgumentOutOfRangeException(nameof(listener));

        // Compact in place and retain the distance of an arrival deferred by the output buffer.
        _lastCollected = now;
        int delivered = 0;
        int kept = 0;
        for (int i = 0; i < PendingCount; i++)
        {
            Wave wave = _waves[i];
            if (wave.Distance is null && !Advance(ref wave, now, listener)) continue;
            if (wave.Distance is { } distance && delivered < arrivals.Length)
                arrivals[delivered++] = new(wave.Source, wave.Sequence, distance);
            else
                _waves[kept++] = wave;
        }
        PendingCount = kept;
        return delivered;
    }

    private bool Advance(ref Wave wave, double now, AcousticPoint? listener)
    {
        if (now < wave.Started) return true;
        double radius = (now - wave.Started) * SoundSpeed;
        if (listener is { } point)
        {
            double distance = wave.Source.DistanceTo(point);
            if (distance <= _audibleRange && distance <= radius)
            {
                wave = wave with { Distance = distance };
                return true;
            }
        }
        return radius < _audibleRange;
    }

    public void Clear()
    {
        PendingCount = 0;
        _lastSequence = null;
        _lastCollected = double.NegativeInfinity;
    }
}
