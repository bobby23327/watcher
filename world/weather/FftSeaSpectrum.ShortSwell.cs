using Godot;
using System;

public sealed partial class FftSeaSpectrum
{
    // The small residual swell can cross a high long wave without the sharp horizontal squeeze of locally driven chop.
    private const float BackgroundOrbitRatio = 0.30f;
    private readonly record struct ShortSwellSource(Vector2 Bearing, float PeakRatio);
    private static readonly ShortSwellSource[] ShortSwellSources =
    [
        new(Vector2.FromAngle(0.21f), 1.12f), new(Vector2.FromAngle(1.83f), 0.83f),
        new(Vector2.FromAngle(-2.85f), 0.97f), new(Vector2.FromAngle(-1.14f), 0.73f)
    ];
    private Vector4[] _shortSwellSeeds;

    internal void PrepareBackgroundShortSwell(float domain, float peak, int seed)
    {
        if (!_detail.HasValue) throw new InvalidOperationException("Local short swell requires an existing detail FFT band.");
        _shortSwellSeeds = new Vector4[ModeCount];
        using var rng = new RandomNumberGenerator { Seed = unchecked((ulong)seed) ^ 0xa5bb1327UL };
        float bearingOffset = rng.RandfRange(-0.35f, 0.35f);
        for (int mode = 0; mode < ModeCount; mode++)
        {
            int index = _positive[mode];
            int x = index % Resolution;
            var cell = new Vector2(x > Resolution / 2 ? x - Resolution : x, index / Resolution);
            float relativeK = cell.Length() * peak / domain;
            var direction = cell.Normalized().Rotated(-bearingOffset);
            var power = Vector2.Zero;
            foreach (var source in ShortSwellSources)
            {
                float cosine = source.Bearing.Dot(direction);
                float radial = RadialPower(relativeK * source.PeakRatio, LocalWindTail);
                power += radial * new Vector2(AngularPower(cosine, 6f), AngularPower(-cosine, 6f));
            }
            float forward = Mathf.Sqrt(power.X), reverse = Mathf.Sqrt(power.Y);
            _shortSwellSeeds[mode] = GaussianPhase(rng) * new Vector4(forward, forward, reverse, reverse);
        }
        NormalizeVariance(_shortSwellSeeds);
    }

    private void AddBackgroundShortSwell(Vector4[] field, double clock, float fraction, float orbitGain)
    {
        if (fraction < 1f)
        {
            // Independent incident and wind systems add in variance. Their complex phases keep propagating during a wind turn.
            float windFraction = Mathf.Sqrt(1f - fraction * fraction);
            for (int i = 0; i < field.Length; i++) field[i] *= windFraction;
        }
        for (int i = 0; i < _shortSwellSeeds.Length; i++)
        {
            FrequencyPair(i, clock, orbitGain * BackgroundOrbitRatio, _shortSwellSeeds[i] * fraction, out var positive, out var negative);
            field[_positive[i]] += positive;
            field[_negative[i]] += negative;
        }
    }
}
