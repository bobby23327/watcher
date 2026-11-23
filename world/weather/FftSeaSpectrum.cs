using Godot;
using System;
using System.Collections.Generic;

public sealed class FftSeaSpectrum
{
    public const int Resolution = 64;
    public const float Gravity = 9.81f;
    public const float PeakEnhancement = 3.3f;
    public const float CrossSeaShare = 0.25f;
    public const float LowFrequencyWidth = 0.09f;
    public const float HighFrequencyWidth = 0.14f;
    public static readonly Vector2 BandCutoff = new Vector2(1.85f, 3.0f);
    public const float CrossSeaAngle = 0.67f;
    public const float OutgoingDirectionPower = 8.0f;
    public const float CrossDirectionPower = 5.0f;
    public const int LayerRows = Resolution + 1;
    public const int LayerSamples = Resolution * LayerRows;
    public const int LayersPerTile = 3;
    private readonly FftSeaTransform _plan;
    private readonly float _centralDifferencePerMeter;
    private readonly List<Vector4> _stormSeeds = new();
    private readonly float _stormPeakLength;
    private readonly float _commonPower;
    internal IReadOnlyList<Vector4> SeedsModes => _seeds;
    private List<Vector4> _seeds = new();
    internal IReadOnlyList<Vector3> PropagationModes => _propagation;
    private List<Vector3> _propagation = new();
    internal IReadOnlyList<int> PositiveModes => _positive;
    private List<int> _positive = new();
    private List<int> _negative = new();

    public FftSeaSpectrum(FftSeaTransform plan, float domainM, float peakLength, Vector2 wind, int randomSeed, float? stormPeakLength = null)
    {
        ArgumentNullException.ThrowIfNull(plan);
        _stormPeakLength = stormPeakLength ?? peakLength;
        if (!(domainM > peakLength && peakLength > 0.0f && domainM > _stormPeakLength && _stormPeakLength > 0.0f))
            throw new InvalidOperationException("The spectral peak must fit inside its periodic domain.");
        if (!wind.IsNormalized())
            throw new InvalidOperationException("Directional spectra require a unit wind vector.");
        _plan = plan;
        _centralDifferencePerMeter = Resolution / (2.0f * domainM);
        BuildModes(domainM, peakLength, wind, randomSeed);
        NormalizeVariance(_seeds);
        if (_stormSeeds.Count != 0)
        {
            NormalizeVariance(_stormSeeds);
            _commonPower = SharedPower();
        }
    }

    private void BuildModes(float domainM, float peakLength, Vector2 wind, int randomSeed)
    {
        var rng = new RandomNumberGenerator();
        rng.Seed = (ulong)randomSeed;
        for (int row = 0; row < Resolution >> 1; row++)
        {
            for (int column = 0; column < Resolution; column++)
            {
                if (column == Resolution >> 1 || row == 0 && (column == 0 || column > Resolution >> 1))
                    continue;
                var signedColumn = column < Resolution >> 1 ? column : column - Resolution;
                var k = new Vector2(signedColumn, row) * (Mathf.Tau / domainM);
                AddMode(k, peakLength, wind, new Vector2I(column, row), rng);
            }
        }
    }

    public Vector4[] Snapshot(float seconds, float storm = 0.0f)
    {
        if (!float.IsFinite(storm) || storm < 0.0f || storm > 1.0f)
            throw new ArgumentOutOfRangeException(nameof(storm));
        bool evolving = storm > 0.0f && _stormSeeds.Count > 0;
        // Shared phases keep crests moving through a weather change; covariance preserves their prescribed RMS energy.
        float gain = evolving ? 1.0f / Mathf.Sqrt(1.0f - 2.0f * storm * (1.0f - storm) * (1.0f - _commonPower)) : 1.0f;
        var frequencies = new Vector4[Resolution * Resolution];
        for (int mode = 0; mode < _seeds.Count; mode++)
        {
            var travel = _propagation[mode];
            var seedPair = evolving ? _seeds[mode].Lerp(_stormSeeds[mode], storm) * gain : _seeds[mode];
            var phase = travel.Z * seconds;
            var c = Mathf.Cos(phase);
            var s = Mathf.Sin(phase);
            var realH = (seedPair.X + seedPair.Z) * c + (seedPair.Y + seedPair.W) * s;
            var imagH = (seedPair.Y - seedPair.W) * c + (seedPair.Z - seedPair.X) * s;
            // IFFT(H + iDx) yields two real fields together, while the second complex lane carries Dz.
            frequencies[_positive[mode]] = new Vector4(realH * (1.0f - travel.X), imagH * (1.0f - travel.X), -travel.Y * imagH, travel.Y * realH);
            frequencies[_negative[mode]] = new Vector4(realH * (1.0f + travel.X), -imagH * (1.0f + travel.X), -travel.Y * imagH, -travel.Y * realH);
        }
        return AtlasSamples(_plan.InversePair(frequencies));
    }

    private Vector4[] AtlasSamples(Vector4[] spatial)
    {
        var samples = new Vector4[LayersPerTile * LayerSamples];
        for (int row = 0; row < Resolution; row++)
        {
            for (int column = 0; column < Resolution; column++)
                WriteSurfaceSample(spatial, samples, column, row);
        }
        // A duplicate row lets hardware filtering wrap within a cascade at both signs of world Z.
        for (int layer = 0; layer < LayersPerTile; layer++)
            Array.Copy(samples, layer * LayerSamples, samples, layer * LayerSamples + Resolution * Resolution, Resolution);
        return samples;
    }

    private void WriteSurfaceSample(Vector4[] spatial, Vector4[] samples, int x, int z)
    {
        const int wrap = Resolution - 1;
        int index = z * Resolution + x;
        var across = spatial[z * Resolution + ((x + 1) & wrap)] - spatial[z * Resolution + ((x - 1) & wrap)];
        var along = spatial[((z + 1) & wrap) * Resolution + x] - spatial[((z - 1) & wrap) * Resolution + x];
        samples[index] = AtlasAxes(spatial[index]);
        samples[LayerSamples + index] = AtlasAxes(across) * _centralDifferencePerMeter;
        samples[2 * LayerSamples + index] = AtlasAxes(along) * _centralDifferencePerMeter;
    }

    private static Vector4 AtlasAxes(Vector4 value) => new(value.Y, value.X, value.Z, 0.0f);

    private void AddMode(Vector2 k, float peakLength, Vector2 wind, Vector2I cell, RandomNumberGenerator rng)
    {
        var waveNumber = k.Length();
        var power = RadialPower(waveNumber * peakLength / Mathf.Tau);
        float stormPower = _stormPeakLength == peakLength ? power : RadialPower(waveNumber * _stormPeakLength / Mathf.Tau);
        if (Mathf.Max(power, stormPower) <= 0.0f)
            return;
        var direction = k / waveNumber;
        var forward = Mathf.Sqrt(DirectionalWeight(direction, wind));
        var reverse = Mathf.Sqrt(DirectionalWeight(-direction, wind));
        if (forward + reverse <= 0.0f)
            return;
        var phaseSeed = new Vector4(rng.Randfn() * forward, rng.Randfn() * forward, rng.Randfn() * reverse, rng.Randfn() * reverse);
        _seeds.Add(phaseSeed * Mathf.Sqrt(power));
        if (_stormPeakLength != peakLength)
            _stormSeeds.Add(phaseSeed * Mathf.Sqrt(stormPower));
        _propagation.Add(new Vector3(direction.X, direction.Y, Mathf.Sqrt(Gravity * waveNumber)));
        _positive.Add(cell.Y * Resolution + cell.X);
        _negative.Add(Mathf.PosMod(-cell.Y, Resolution) * Resolution + Mathf.PosMod(-cell.X, Resolution));
    }

    private float RadialPower(float kRatio)
    {
        var frequencyRatio = Mathf.Sqrt(kRatio);
        var width = frequencyRatio < 1.0f ? LowFrequencyWidth : HighFrequencyWidth;
        var peakDistance = (frequencyRatio - 1.0f) / width;
        var peak = Mathf.Pow(PeakEnhancement, Mathf.Exp(-0.5f * peakDistance * peakDistance));
        var tail = 1.0f - Mathf.SmoothStep(BandCutoff.X, BandCutoff.Y, kRatio);
        return Mathf.Exp(-1.25f / (kRatio * kRatio)) * peak * tail / Mathf.Pow(kRatio, 4.0f);
    }

    private float DirectionalWeight(Vector2 direction, Vector2 wind)
    {
        var incident = Mathf.Pow(Mathf.Max(0.0f, direction.Dot(wind)), OutgoingDirectionPower);
        var crossing = Mathf.Pow(Mathf.Max(0.0f, direction.Dot(wind.Rotated(CrossSeaAngle))), CrossDirectionPower);
        return Mathf.Lerp(incident, crossing, CrossSeaShare);
    }

    private float SharedPower()
    {
        float crossPower = 0.0f;
        for (int i = 0; i < _seeds.Count; i++)
            crossPower += 2.0f * _seeds[i].Dot(_stormSeeds[i]);
        float samples = Resolution * Resolution;
        return Mathf.Clamp(crossPower / (samples * samples), 0.0f, 1.0f);
    }

    private static void NormalizeVariance(List<Vector4> seeds)
    {
        var totalPower = 0.0f;
        foreach (var pair in seeds)
        {
            totalPower += 2.0f * pair.LengthSquared();
        }
        if (!(float.IsFinite(totalPower) && totalPower > 0.0f))
            throw new InvalidOperationException("The directional spectrum must contain energy.");
        // Parseval fixes the time-averaged spatial variance of each cascade at one square metre before weather gain.
        var scale = Resolution * Resolution / Mathf.Sqrt(totalPower);
        for (int index = 0; index < seeds.Count; index++)
        {
            seeds[index] *= scale;
        }
    }
}
