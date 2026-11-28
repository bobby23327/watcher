using Godot;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Runtime.Intrinsics;

public sealed partial class FftSeaSpectrum
{
    private void ApplyDetailGroups(SnapshotBuffer buffer, float time, float storm, IReadOnlyList<Vector4> seeds)
    {
        _groups.Deform(buffer.Frequencies, buffer.Spatial, time);
        if (_detail.Value.AdvectedNoiseFraction > 0f)
        {
            float gain = InterpolationGain(storm, _commonPower);
            var moment = Vector2.Zero;
            float variance = 0f;
            for (int i = 0; i < ModeCount; i++)
            {
                var a = seeds == null ? BlendSeed(_seeds[i], _stormSeeds[i], storm, gain) : seeds[i];
                float forward = a.X * a.X + a.Y * a.Y, reverse = a.Z * a.Z + a.W * a.W;
                var d = _propagation[i];
                moment += new Vector2(d.X, d.Y) * (forward - reverse);
                variance += forward + reverse;
            }
            if (variance > 0f) _groups.AddNoise(buffer.Frequencies, time, moment / variance, MathF.Sqrt(2f * variance));
        }
        ClearStationaryBins(buffer.Frequencies);
    }

    private static void ClearStationaryBins(Vector4[] field)
    {
        field[0] = default;
        // Shifted harmonics may reach a self-conjugate grid edge; exclude its unknown travelling sign.
        for (int i = 0; i < Resolution; i++)
        {
            field[i * Resolution + Resolution / 2] = default;
            field[Resolution / 2 * Resolution + i] = default;
        }
    }

    private sealed class DetailWaveGroups
    {
        private const int TotalOrder = 3;
        private const float LongWarpShare = 0.8f, ShortWarpShare = 0.6f;
        private const float WarpBearing = 0.41f;
        private static readonly Vector128<int> SwapComplex = Vector128.Create(1, 0, 3, 2);
        private readonly struct Tap(int from, int fromMirror, int to, int toMirror, float weight)
        {
            internal readonly int From = from, FromMirror = fromMirror, To = to, ToMirror = toMirror;
            internal readonly float Weight = weight;
        }
        private sealed record Sideband(int LongOrder, int ShortOrder, Vector2I Offset)
        {
            internal readonly List<Tap> Taps = new();
        }
        private readonly Sideband[] _sidebands;
        private readonly DetailSeaBandSettings _settings;
        private readonly Vector2 _longMeters, _shortMeters;
        private readonly Vector2I _envelopeCell;
        private readonly float _longRate, _shortRate, _envelopeRate, _offset, _shortOffset, _envelopeNormalization;
        private readonly AdvectedNoise _noise;
        internal int MaxCarrierCell => Resolution / 2 - 1;

        internal DetailWaveGroups(float domain, float peakLength, Vector2 wind, int seed,
            DetailSeaBandSettings settings, Func<float, float> loopFrequency)
        {
            _settings = settings;
            if (domain / peakLength > MaxCarrierCell)
                throw new ArgumentOutOfRangeException(nameof(peakLength), peakLength,
                    $"No Fourier cell represents this axial peak on the {Resolution}×{Resolution} grid at {domain} m domain. " +
                    $"The grid supports up to {MaxCarrierCell} carrier cycles per axis, so the peak must be at least {domain / MaxCarrierCell} m.");
            using var rng = new RandomNumberGenerator { Seed = unchecked((ulong)seed) };
            _offset = rng.RandfRange(-Mathf.Pi, Mathf.Pi);
            var longCell = new Vector2I(rng.Randf() < 0.5f ? -1 : 1, 1);
            var shortCell = new Vector2I(-longCell.X, 3);
            _envelopeCell = new Vector2I(-longCell.X, 1);
            _sidebands = settings.PhaseWarpFraction > 0f ? MakeSidebands(longCell, shortCell) : Array.Empty<Sideband>();
            float distance = settings.PhaseWarpFraction * peakLength;
            // The two periodic shifts share the original mean square travel (0.8² + 0.6² = 1).
            _longMeters = wind.Rotated(WarpBearing) * (LongWarpShare * distance);
            _shortMeters = wind.Rotated(-WarpBearing) * (ShortWarpShare * distance);
            float groupSpeed = 0.5f * MathF.Sqrt(Gravity * peakLength / Mathf.Tau);
            float longRate = 0.63f * groupSpeed * Mathf.Tau / domain;
            _longRate = loopFrequency(longRate);
            // Give the imposed drifts deep-water dispersion: higher |q| has lower speed in metres/s.
            _shortRate = loopFrequency(longRate * MathF.Sqrt(shortCell.Length() / longCell.Length()));
            _envelopeRate = loopFrequency(groupSpeed * Mathf.Tau / domain);
            _envelopeNormalization = 1f / MathF.Sqrt(1f + 0.5f * settings.GroupContrast * settings.GroupContrast);
            _noise = new(domain, peakLength, wind, rng, loopFrequency);
            _shortOffset = rng.RandfRange(-Mathf.Pi, Mathf.Pi);
        }

        private static Sideband[] MakeSidebands(Vector2I longCell, Vector2I shortCell)
        {
            var bands = new List<Sideband>();
            for (int n = -TotalOrder; n <= TotalOrder; n++)
            {
                int remaining = TotalOrder - Math.Abs(n);
                for (int m = -remaining; m <= remaining; m++)
                    bands.Add(new(n, m, longCell * n + shortCell * m));
            }
            return bands.ToArray();
        }

        private static Vector4 BesselWeights(float beta)
        {
            var weights = new Vector4();
            double half = 0.5 * beta, first = 1d;
            for (int n = 0; n <= TotalOrder; n++)
            {
                weights[n] = (float)(Math.Abs(beta) < 16f ? BesselSeries(n, -half * half, first) : BesselIntegral(n, beta));
                first *= half / (n + 1);
            }
            return weights;
        }

        private static double BesselSeries(int order, double squared, double term)
        {
            double sum = term;
            for (int j = 1; j <= 40; j++)
            {
                term *= squared / (j * (j + order));
                sum += term;
                if (Math.Abs(term) < 1e-16) break;
            }
            return sum;
        }

        private static double BesselIntegral(int order, float beta)
        {
            // Peak length is shorter than the tile. With 0.12 maximum warp, |β| < 0.43 × resolution.
            // Full-grid angular quadrature resolves the widest authored modes without series cancellation.
            double sum = 0d;
            for (int i = 0; i < Resolution; i++)
            {
                double angle = Math.Tau * i / Resolution;
                sum += Math.Cos(beta * Math.Sin(angle) - order * angle);
            }
            return sum / Resolution;
        }

        private static float SignedWeight(Vector4 weights, int order) =>
            order < 0 && (order & 1) != 0 ? -weights[-order] : weights[Math.Abs(order)];

        internal void AddMode(Vector2I cell, Vector2 waveVector)
        {
            if (_settings.PhaseWarpFraction == 0f) return;
            var large = BesselWeights(waveVector.Dot(_longMeters));
            var small = BesselWeights(waveVector.Dot(_shortMeters));
            int from = Index(cell), fromMirror = Index(-cell);
            foreach (var band in _sidebands)
            {
                var target = cell + band.Offset;
                // Clip the actual destination before modular indexing. An edge carrier can still radiate inward.
                if (Math.Max(Math.Abs(target.X), Math.Abs(target.Y)) > MaxCarrierCell) continue;
                float weight = SignedWeight(large, band.LongOrder) * SignedWeight(small, band.ShortOrder);
                band.Taps.Add(new(from, fromMirror, Index(target), Index(-target), weight));
            }
        }

        internal void Deform(Vector4[] spectrum, Vector4[] scratch, float time)
        {
            if (_settings.PhaseWarpFraction == 0f && _settings.GroupContrast == 0f) return;
            if (_settings.PhaseWarpFraction == 0f) spectrum.AsSpan().CopyTo(scratch);
            else Warp(spectrum, scratch, time);
            if (_settings.GroupContrast == 0f) scratch.AsSpan().CopyTo(spectrum);
            else Modulate(scratch, spectrum, time);
        }

        private void Warp(Vector4[] source, Vector4[] result, float time)
        {
            Array.Clear(result);
            var input = MemoryMarshal.Cast<Vector4, Vector128<float>>(source.AsSpan());
            var output = MemoryMarshal.Cast<Vector4, Vector128<float>>(result.AsSpan());
            float large = _offset - time * _longRate, small = _shortOffset - time * _shortRate;
            // Multiplying the two Jacobi–Anger expansions retains the mixed harmonics of one warped carrier.
            foreach (var band in _sidebands)
            {
                var phase = Vector2.FromAngle(band.LongOrder * large + band.ShortOrder * small);
                var imaginary = ImaginaryLanes(phase.Y);
                var taps = CollectionsMarshal.AsSpan(band.Taps);
                for (int i = 0; i < taps.Length; i++)
                {
                    ref readonly var tap = ref taps[i];
                    float real = phase.X * tap.Weight;
                    var imag = imaginary * tap.Weight;
                    var p = input[tap.From];
                    var n = input[tap.FromMirror];
                    output[tap.To] += p * real + Vector128.Shuffle(p, SwapComplex) * imag;
                    output[tap.ToMirror] += n * real - Vector128.Shuffle(n, SwapComplex) * imag;
                }
            }
        }

        private void Modulate(Vector4[] source, Vector4[] result, float time)
        {
            var phasor = Vector2.FromAngle(-_offset - time * _envelopeRate) * (0.5f * _settings.GroupContrast);
            var imaginary = ImaginaryLanes(phasor.Y);
            var input = MemoryMarshal.Cast<Vector4, Vector128<float>>(source.AsSpan());
            var output = MemoryMarshal.Cast<Vector4, Vector128<float>>(result.AsSpan());
            for (int z = 0; z < Resolution; z++)
            {
                int behind = ((z - _envelopeCell.Y) & (Resolution - 1)) * Resolution;
                int ahead = ((z + _envelopeCell.Y) & (Resolution - 1)) * Resolution;
                for (int x = 0; x < Resolution; x++)
                {
                    var a = input[behind + ((x - _envelopeCell.X) & (Resolution - 1))];
                    var b = input[ahead + ((x + _envelopeCell.X) & (Resolution - 1))];
                    int i = z * Resolution + x;
                    // Conjugate sidebands share the real contribution and subtract their imaginary parts.
                    var sum = input[i] + (a + b) * phasor.X + Vector128.Shuffle(a - b, SwapComplex) * imaginary;
                    output[i] = sum * _envelopeNormalization;
                }
            }
        }

        private static Vector128<float> ImaginaryLanes(float y) => Vector128.Create(-y, y, -y, y);

        internal void AddNoise(Vector4[] target, float time, Vector2 headingMoment, float spectralRms) =>
            _noise.Add(target, time, headingMoment, spectralRms * _settings.AdvectedNoiseFraction);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int Index(Vector2I cell) => (cell.Y & (Resolution - 1)) * Resolution + (cell.X & (Resolution - 1));
}
