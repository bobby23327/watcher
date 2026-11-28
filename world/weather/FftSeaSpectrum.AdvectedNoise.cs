using Godot;
using System;
using System.Collections.Generic;

public sealed partial class FftSeaSpectrum
{
    private sealed class AdvectedNoise
    {
        private const int DirectionCount = 3;
        private const int OctaveCount = 3;
        private const float GoldenAngle = 2.39996323f;
        private const float OctaveFalloff = 0.48f;
        private readonly record struct Harmonic(int Positive, int Negative, int Group, float Amplitude,
            float ForwardPhase, float ReversePhase, float Rate);
        private readonly List<Harmonic> _harmonics = new();
        private readonly Vector2[] _axes = new Vector2[DirectionCount];
        private readonly float[] _normalization = new float[DirectionCount];

        internal AdvectedNoise(float domain, float peak, Vector2 wind, RandomNumberGenerator rng, Func<float, float> loop)
        {
            float speed = 0.45f * MathF.Sqrt(Gravity * peak / Mathf.Tau);
            for (int group = 0; group < DirectionCount; group++)
            {
                _axes[group] = wind.Rotated(GoldenAngle * group);
                float power = 0f;
                for (int octave = 0; octave < OctaveCount; octave++)
                for (int lobe = 0; lobe < 2; lobe++)
                {
                    var direction = _axes[group].Rotated((lobe == 0 ? -0.69f : 0.47f) + 0.11f * octave);
                    var cell = (Vector2I)(direction * (0.74f * domain / peak * (1 << octave))).Round();
                    if (cell == Vector2I.Zero || Math.Max(Math.Abs(cell.X), Math.Abs(cell.Y)) >= Resolution / 2) continue;
                    float rate = Mathf.Tau / domain * speed * ((Vector2)cell).Dot(_axes[group]);
                    float amplitude = MathF.Pow(OctaveFalloff, octave);
                    _harmonics.Add(new(Index(cell), Index(-cell), group, amplitude,
                        rng.RandfRange(-Mathf.Pi, Mathf.Pi), rng.RandfRange(-Mathf.Pi, Mathf.Pi), loop(rate)));
                    power += 2f * amplitude * amplitude;
                }
                _normalization[group] = power > 0f ? 1f / MathF.Sqrt(power) : 0f;
            }
        }

        internal void Add(Vector4[] target, float time, Vector2 moment, float spectralRms)
        {
            Span<Vector2> weights = stackalloc Vector2[DirectionCount];
            float total = 0f;
            for (int g = 0; g < DirectionCount; g++)
            {
                float projection = moment.Dot(_axes[g]);
                weights[g] = new(0.15f + MathF.Max(0f, projection), 0.15f + MathF.Max(0f, -projection));
                total += weights[g].LengthSquared();
            }
            float gain = spectralRms / MathF.Sqrt(total);
            foreach (var mode in _harmonics)
            {
                var weightsAtMode = weights[mode.Group] * (_normalization[mode.Group] * gain * mode.Amplitude);
                var value = weightsAtMode.X * Vector2.FromAngle(mode.ForwardPhase - time * mode.Rate)
                    + weightsAtMode.Y * Vector2.FromAngle(mode.ReversePhase + time * mode.Rate);
                // A translating scalar rough-water texture adds height, independently of the horizontal orbit.
                target[mode.Positive].X += value.X;
                target[mode.Positive].Y += value.Y;
                target[mode.Negative].X += value.X;
                target[mode.Negative].Y -= value.Y;
            }
        }
    }
}
