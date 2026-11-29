using Godot;
using System;

internal sealed partial class OffshoreSwellHistory
{
    private const float TransitionSeconds = 24f;
    private readonly FftSeaSpectrum _basis;
    private readonly Vector4[] _startSeeds;
    private readonly Vector4[] _targetSeeds;
    private OffshoreSwellState _targetState;

    private readonly record struct Envelope(float RmsMeters, Vector2 Heading, float PeakLengthMeters);
    private Envelope _start;
    private Envelope _target;
    private double _elapsed;
    private double _unitSumVariance;
    private float _headingTurn;
    private bool _hasTransition;

    internal OffshoreSwellHistory(FftSeaSpectrum basis, OffshoreSwellState initial)
    {
        ArgumentNullException.ThrowIfNull(basis);
        _basis = basis;
        _startSeeds = new Vector4[basis.ModeCount];
        _targetSeeds = new Vector4[basis.ModeCount];
        Reset(initial);
    }

    internal void Reset(OffshoreSwellState target)
    {
        target.Validate();
        if (target != _targetState)
        {
            Span<Vector4> seeds = stackalloc Vector4[_targetSeeds.Length];
            _basis.WriteOffshoreSeeds(target, seeds);
            StoreTarget(target, seeds);
        }
        _hasTransition = false;
        _hillResume = null;
    }

    internal void SetTarget(OffshoreSwellState target)
    {
        if (target == _targetState) return;
        Span<Vector4> seeds = stackalloc Vector4[_targetSeeds.Length];
        _basis.WriteOffshoreSeeds(target, seeds);
        float blend = BlendAt(0);
        var current = new Envelope(BlendedRms(blend), BlendedHeading(blend), BlendedPeakLength(blend));
        WriteBlend(blend, _startSeeds);
        StoreTarget(target, seeds);
        _start = current;
        _headingTurn = _start.Heading.AngleTo(_target.Heading);
        _unitSumVariance = _start.RmsMeters > 0 && _target.RmsMeters > 0
            ? UnitSumVariance(_startSeeds, _targetSeeds) : 0;
        _elapsed = 0;
        _hasTransition = true;
        if (_hillResume is { } hill) _hillResume = new(hill.RmsMeters, target.RmsMeters, 0);
    }

    private void StoreTarget(OffshoreSwellState state, ReadOnlySpan<Vector4> seeds)
    {
        var reference = state.Primary.SignificantHeightMeters > 0 || state.Secondary.SignificantHeightMeters == 0
            ? state.Primary : state.Secondary;
        _target = new(state.RmsMeters, reference.Heading, reference.PeakLengthMeters);
        seeds.CopyTo(_targetSeeds);
        _targetState = state;
    }

    internal void Advance(float elapsed)
    {
        if (!float.IsFinite(elapsed) || elapsed < 0)
            throw new ArgumentOutOfRangeException(nameof(elapsed));
        if (_hasTransition) _elapsed += elapsed;
        AdvanceHillResume(elapsed);
    }

    internal float RmsAt(float offsetSeconds) => BlendedRms(BlendAt(offsetSeconds));
    internal Vector2 HeadingAt(float offsetSeconds) => BlendedHeading(BlendAt(offsetSeconds));
    internal float PeakLengthAt(float offsetSeconds) => BlendedPeakLength(BlendAt(offsetSeconds));

    private float BlendAt(float offsetSeconds)
    {
        if (!float.IsFinite(offsetSeconds))
            throw new ArgumentOutOfRangeException(nameof(offsetSeconds));
        if (!_hasTransition) return 1;
        return BlendFraction(_elapsed + offsetSeconds);
    }

    private static float BlendFraction(double elapsed)
    {
        double fraction = Math.Clamp(elapsed / TransitionSeconds, 0, 1);
        return (float)(fraction * fraction * (3 - 2 * fraction));
    }

    private float BlendedRms(double blend) => (float)((1 - blend) * _start.RmsMeters + blend * _target.RmsMeters);

    private Vector2 BlendedHeading(float blend) => blend switch
    {
        0 => _start.Heading,
        1 => _target.Heading,
        _ => _start.Heading.Rotated(_headingTurn * blend).Normalized(),
    };

    private float BlendedPeakLength(double blend) =>
        (float)((1 - blend) * _start.PeakLengthMeters + blend * _target.PeakLengthMeters);

    internal void WriteSeeds(float offsetSeconds, Span<Vector4> target)
    {
        if (target.Length != _targetSeeds.Length)
            throw new ArgumentException("Seed storage must cover every offshore mode.", nameof(target));
        WriteBlend(BlendAt(offsetSeconds), target);
    }

    private void WriteBlend(float blend, Span<Vector4> target)
    {
        if (blend == 1 || blend > 0 && _start.RmsMeters == 0)
            _targetSeeds.AsSpan().CopyTo(target);
        else if (blend == 0 || _target.RmsMeters == 0)
            _startSeeds.AsSpan().CopyTo(target);
        else
            BlendUnitSeeds((1.0 - blend) * _start.RmsMeters, (double)blend * _target.RmsMeters, target);
    }

    private void BlendUnitSeeds(double startAmplitude, double targetAmplitude, Span<Vector4> target)
    {
        double sum = startAmplitude + targetAmplitude;
        double a = startAmplitude / sum;
        double b = targetAmplitude / sum;
        // For unit seeds, ||aA + bB||² = (a-b)² + ab ||A+B||². This avoids subtracting nearly equal powers.
        double variance = (a - b) * (a - b) + a * b * _unitSumVariance;
        if (!(variance > 0))
            throw new InvalidOperationException("The swell spectra cancel at this blend.");
        double normalization = 1 / Math.Sqrt(variance);
        float startGain = (float)(a * normalization);
        float targetGain = (float)(b * normalization);
        for (int mode = 0; mode < target.Length; mode++)
            target[mode] = _startSeeds[mode] * startGain + _targetSeeds[mode] * targetGain;
    }

    private static double UnitSumVariance(ReadOnlySpan<Vector4> start, ReadOnlySpan<Vector4> target)
    {
        double power = 0;
        for (int mode = 0; mode < start.Length; mode++)
            power += (start[mode] + target[mode]).LengthSquared();
        const double samples = FftSeaSpectrum.Resolution * FftSeaSpectrum.Resolution;
        return 2 * power / (samples * samples);
    }
}
