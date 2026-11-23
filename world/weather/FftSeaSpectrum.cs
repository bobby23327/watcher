using Godot;
using System;
using System.Collections.Generic;

public sealed class FftSeaSpectrum
{
    public enum Band { OffshoreSwell, LocalWindSea }
    public const int Resolution = 64;
    public const float Gravity = 9.81f;
    public const float PeakEnhancement = 3.3f;
    public const float LowFrequencyWidth = 0.09f;
    public const float HighFrequencyWidth = 0.14f;
    private static readonly Vector2 OffshoreTail = new(1.30f, 2.05f);
    private static readonly Vector2 LocalWindTail = new(1.85f, 3.0f);
    public const int LayerRows = Resolution + 1;
    public const int LayerSamples = Resolution * LayerRows;
    public const int LayersPerTile = 3;
    private readonly FftSeaTransform _plan;
    private readonly float _centralDifferencePerMeter;
    private readonly Vector2 _wavenumberCutoff;
    private readonly List<Vector4> _stormSeeds = new();
    private readonly float _commonPower;
    internal IReadOnlyList<Vector4> SeedsModes => _seeds;
    private readonly List<Vector4> _seeds = new();
    internal IReadOnlyList<Vector3> PropagationModes => _propagation;
    private readonly List<Vector3> _propagation = new();
    internal IReadOnlyList<int> PositiveModes => _positive;
    private readonly List<int> _positive = new();
    private readonly List<int> _negative = new();

    // The shorter, oblique system brings a different group velocity into the same transform.
    private readonly record struct SeaSystem(float PrimaryBearing, float CrossingBearing, float CrossingLengthRatio,
        float CrossingShare, float PrimarySpreadPower, float CrossingSpreadPower);
    private static readonly SeaSystem FairSwell = new(-0.62f, 0.08f, 0.76f, 0.21f, 22.0f, 14.0f);
    private static readonly SeaSystem SquallSwell = new(-0.37f, 0.34f, 0.78f, 0.27f, 24.0f, 16.0f);
    private static readonly SeaSystem FairWindSea = new(0.0f, 0.48f, 0.88f, 0.19f, 6.0f, 5.0f);
    private static readonly SeaSystem SquallWindSea = new(0.0f, 0.32f, 0.86f, 0.10f, 12.0f, 8.0f);

    public FftSeaSpectrum(FftSeaTransform plan, float domainM, float peakLength, Vector2 wind, int randomSeed,
        float? stormPeakLength = null, Band band = Band.OffshoreSwell)
    {
        ArgumentNullException.ThrowIfNull(plan);
        float stormPeak = stormPeakLength ?? peakLength;
        if (!(float.IsFinite(domainM) && domainM > peakLength && peakLength > 0.0f && domainM > stormPeak && stormPeak > 0.0f))
            throw new InvalidOperationException("The spectral peak must fit inside its periodic domain.");
        if (!wind.IsNormalized())
            throw new InvalidOperationException("Directional spectra require a unit wind vector.");
        _plan = plan;
        _centralDifferencePerMeter = Resolution / (2.0f * domainM);
        _wavenumberCutoff = band == Band.OffshoreSwell ? OffshoreTail : LocalWindTail;
        var systems = band switch
        {
            Band.OffshoreSwell => (FairSwell, SquallSwell),
            Band.LocalWindSea => (FairWindSea, SquallWindSea),
            _ => throw new ArgumentOutOfRangeException(nameof(band)),
        };
        BuildModes(domainM, new Vector2(peakLength, stormPeak), wind, randomSeed, systems);
        NormalizeVariance(_seeds);
        NormalizeVariance(_stormSeeds);
        _commonPower = SharedPower();
    }

    private void BuildModes(float domainM, Vector2 peaks, Vector2 wind, int randomSeed, (SeaSystem Fair, SeaSystem Squall) systems)
    {
        using var rng = new RandomNumberGenerator();
        rng.Seed = (ulong)randomSeed;
        for (int row = 0; row < Resolution >> 1; row++)
        {
            for (int column = 0; column < Resolution; column++)
            {
                if (column == Resolution >> 1 || row == 0 && (column == 0 || column > Resolution >> 1))
                    continue;
                var signedColumn = column < Resolution >> 1 ? column : column - Resolution;
                var k = new Vector2(signedColumn, row) * (Mathf.Tau / domainM);
                AddMode(k, peaks, wind, new Vector2I(column, row), rng, systems);
            }
        }
    }

    public Vector4[] Snapshot(float seconds, float storm = 0.0f)
    {
        if (!float.IsFinite(seconds))
            throw new ArgumentOutOfRangeException(nameof(seconds));
        float gain = InterpolationGain(storm);
        var frequencies = new Vector4[Resolution * Resolution];
        for (int mode = 0; mode < _seeds.Count; mode++)
        {
            var travel = _propagation[mode];
            var seedPair = SeedAt(mode, storm, gain);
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

    private float InterpolationGain(float storm)
    {
        if (!float.IsFinite(storm) || storm < 0.0f || storm > 1.0f)
            throw new ArgumentOutOfRangeException(nameof(storm));
        // Shared phases preserve trajectories; covariance keeps the requested variance through a heading change.
        return 1.0f / Mathf.Sqrt(1.0f - 2.0f * storm * (1.0f - storm) * (1.0f - _commonPower));
    }

    private Vector4 SeedAt(int mode, float storm, float gain) =>
        storm == 0.0f ? _seeds[mode] : _seeds[mode].Lerp(_stormSeeds[mode], storm) * gain;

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

    private void AddMode(Vector2 k, Vector2 peaks, Vector2 wind, Vector2I cell, RandomNumberGenerator rng,
        (SeaSystem Fair, SeaSystem Squall) systems)
    {
        var waveNumber = k.Length();
        var direction = k / waveNumber;
        var fair = TravellingWeights(waveNumber * peaks.X / Mathf.Tau, direction, wind, systems.Fair);
        var squall = TravellingWeights(waveNumber * peaks.Y / Mathf.Tau, direction, wind, systems.Squall);
        if (fair == Vector4.Zero && squall == Vector4.Zero)
            return;
        var phaseSeed = new Vector4(rng.Randfn(), rng.Randfn(), rng.Randfn(), rng.Randfn());
        _seeds.Add(phaseSeed * fair);
        _stormSeeds.Add(phaseSeed * squall);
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
        var tail = 1.0f - Mathf.SmoothStep(_wavenumberCutoff.X, _wavenumberCutoff.Y, kRatio);
        return Mathf.Exp(-1.25f / (kRatio * kRatio)) * peak * tail / Mathf.Pow(kRatio, 4.0f);
    }

    private Vector4 TravellingWeights(float kRatio, Vector2 direction, Vector2 wind, SeaSystem system)
    {
        float primary = RadialPower(kRatio) * (1.0f - system.CrossingShare);
        float ratio = system.CrossingLengthRatio;
        float crossing = RadialPower(kRatio * ratio) * system.CrossingShare * ratio * ratio;
        float along = direction.Dot(wind.Rotated(system.PrimaryBearing));
        float across = direction.Dot(wind.Rotated(system.CrossingBearing));
        float forward = Mathf.Sqrt(primary * AngularPower(along, system.PrimarySpreadPower)
            + crossing * AngularPower(across, system.CrossingSpreadPower));
        float reverse = Mathf.Sqrt(primary * AngularPower(-along, system.PrimarySpreadPower)
            + crossing * AngularPower(-across, system.CrossingSpreadPower));
        return new Vector4(forward, forward, reverse, reverse);
    }

    private static float AngularPower(float cosine, float spread) => Mathf.Pow(Mathf.Max(0.0f, cosine), spread);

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
