using Godot;
using System;
using System.Collections.Generic;

public sealed partial class FftSeaSpectrum
{
    private static readonly Vector2 OffshoreLowBand = new(0.32f, 0.52f);
    private const double BelowPeakSpreadExponent = 5.0;
    private const double AbovePeakSpreadExponent = -2.5;
    private readonly List<OffshoreMode> _offshoreModes;
    private readonly List<float> _offshoreWaveNumbers;

    private enum SwellComponent { Primary, Secondary }
    private readonly record struct OffshoreMode(int RadialIndex, Vector4 PrimaryPhase, Vector4 SecondaryPhase);
    private readonly record struct ModeLogPower(double Forward, double Reverse);
    private readonly record struct RadialLogPower(double PeakLogPower, double Spread)
    {
        internal double At(double cosineSquaredHalf) =>
            Spread == 0 ? PeakLogPower : PeakLogPower + Spread * Math.Log(cosineSquaredHalf);
    }

    internal static FftSeaSpectrum CreateOffshore(FftSeaTransform plan, float domainM, int randomSeed, float repeatSeconds = 0f) =>
        new(plan, domainM, randomSeed, repeatSeconds);

    private FftSeaSpectrum(FftSeaTransform plan, float domainM, int randomSeed, float repeatSeconds) : this(plan, domainM, repeatSeconds)
    {
        if (domainM <= SwellSource.LengthForPeriod(SwellSource.MaximumPeriodSeconds))
            throw new ArgumentOutOfRangeException(nameof(domainM), "The offshore domain must fit the longest swell peak.");
        _offshoreModes = new();
        _offshoreWaveNumbers = new();
        BuildOffshoreModes(domainM, randomSeed);
    }

    private void BuildOffshoreModes(float domainM, int randomSeed)
    {
        float shortestPeak = SwellSource.LengthForPeriod(SwellSource.MinimumPeriodSeconds);
        float maximumWaveNumber = Mathf.Tau * OffshoreTail.Y / shortestPeak;
        float step = Mathf.Tau / domainM;
        using var rng = new RandomNumberGenerator { Seed = unchecked((ulong)randomSeed) };
        var radialIndices = new Dictionary<int, int>();
        foreach (var cell in TravellingCells())
        {
            int squaredRadius = cell.X * cell.X + cell.Y * cell.Y;
            float waveNumber = Mathf.Sqrt(squaredRadius) * step;
            if (waveNumber >= maximumWaveNumber) continue;
            int radialIndex = RegisterWaveNumber(radialIndices, squaredRadius, waveNumber);
            _offshoreModes.Add(new(radialIndex, GaussianPhase(rng), GaussianPhase(rng)));
            AddPropagation((Vector2)cell * (step / waveNumber), waveNumber, cell);
        }
    }

    private int RegisterWaveNumber(Dictionary<int, int> radialIndices, int squaredRadius, float waveNumber)
    {
        if (radialIndices.TryGetValue(squaredRadius, out int index)) return index;
        index = _offshoreWaveNumbers.Count;
        radialIndices.Add(squaredRadius, index);
        _offshoreWaveNumbers.Add(waveNumber);
        return index;
    }

    private static Vector4 GaussianPhase(RandomNumberGenerator rng) =>
        new(rng.Randfn(), rng.Randfn(), rng.Randfn(), rng.Randfn());

    internal void WriteOffshoreSeeds(OffshoreSwellState state, Span<Vector4> target)
    {
        if (_offshoreModes is null)
            throw new InvalidOperationException("Swell sources require an offshore spectral basis.");
        if (target.Length != ModeCount)
            throw new ArgumentException("Seed storage must cover every offshore mode.", nameof(target));
        state.Validate();
        if (state.RmsMeters == 0)
            target.Clear();
        else if (state.Secondary.SignificantHeightMeters == 0)
            WriteUnitSwellSource(state.Primary, SwellComponent.Primary, target);
        else if (state.Primary.SignificantHeightMeters == 0)
            WriteUnitSwellSource(state.Secondary, SwellComponent.Secondary, target);
        else
            CombineSwellSources(state, target);
    }

    private void CombineSwellSources(OffshoreSwellState state, Span<Vector4> target)
    {
        Span<Vector4> secondary = stackalloc Vector4[target.Length];
        WriteUnitSwellSource(state.Primary, SwellComponent.Primary, target);
        WriteUnitSwellSource(state.Secondary, SwellComponent.Secondary, secondary);
        float largestHeight = Math.Max(state.Primary.SignificantHeightMeters, state.Secondary.SignificantHeightMeters);
        float primaryGain = state.Primary.SignificantHeightMeters / largestHeight;
        float secondaryGain = state.Secondary.SignificantHeightMeters / largestHeight;
        for (int mode = 0; mode < target.Length; mode++)
            target[mode] = target[mode] * primaryGain + secondary[mode] * secondaryGain;
        // Finite realizations of the independent sources can share power at the same travelling mode.
        NormalizeVariance(target);
    }

    private void WriteUnitSwellSource(SwellSource source, SwellComponent component, Span<Vector4> target)
    {
        Span<RadialLogPower> radialPowers = stackalloc RadialLogPower[_offshoreWaveNumbers.Count];
        float wavelengthOverTau = source.PeakLengthMeters / Mathf.Tau;
        for (int ring = 0; ring < radialPowers.Length; ring++)
            radialPowers[ring] = SwellRadialPower(_offshoreWaveNumbers[ring] * wavelengthOverTau, source.SpreadPower);
        Span<ModeLogPower> logPowers = stackalloc ModeLogPower[target.Length];
        double largestPower = FillLogPowers(radialPowers, source.Heading, logPowers);
        if (!double.IsFinite(largestPower))
            throw new InvalidOperationException("The swell source has no energy on the offshore grid.");
        for (int mode = 0; mode < target.Length; mode++)
        {
            var power = logPowers[mode];
            // A common log offset keeps very narrow swell representable as grid directions change.
            float forward = (float)Math.Exp(0.5 * (power.Forward - largestPower));
            float reverse = (float)Math.Exp(0.5 * (power.Reverse - largestPower));
            var sample = _offshoreModes[mode];
            var phase = component == SwellComponent.Primary ? sample.PrimaryPhase : sample.SecondaryPhase;
            target[mode] = phase * new Vector4(forward, forward, reverse, reverse);
        }
        NormalizeVariance(target);
    }

    private double FillLogPowers(ReadOnlySpan<RadialLogPower> radialPowers, Vector2 heading, Span<ModeLogPower> target)
    {
        double largestPower = double.NegativeInfinity;
        for (int mode = 0; mode < target.Length; mode++)
        {
            var radial = radialPowers[_offshoreModes[mode].RadialIndex];
            var propagation = _propagation[mode];
            float cosine = Mathf.Clamp(propagation.X * heading.X + propagation.Y * heading.Y, -1f, 1f);
            double forward = radial.At(0.5 * (1.0 + cosine));
            double reverse = radial.At(0.5 * (1.0 - cosine));
            target[mode] = new(forward, reverse);
            largestPower = Math.Max(largestPower, Math.Max(forward, reverse));
        }
        return largestPower;
    }

    private static RadialLogPower SwellRadialPower(float waveNumberRatio, float peakSpread)
    {
        if (waveNumberRatio <= OffshoreLowBand.X || waveNumberRatio >= OffshoreTail.Y)
            return new(double.NegativeInfinity, 0);
        float radial = RadialPower(waveNumberRatio, OffshoreTail)
            * Mathf.SmoothStep(OffshoreLowBand.X, OffshoreLowBand.Y, waveNumberRatio);
        double ratio = Math.Sqrt(waveNumberRatio);
        double spread = peakSpread * Math.Pow(ratio, ratio < 1 ? BelowPeakSpreadExponent : AbovePeakSpreadExponent);
        return new(Math.Log(radial * MitsuyasuNormalizer(spread)), spread);
    }

    private static double MitsuyasuNormalizer(double spread)
    {
        // Gamma(s + 1) / (2 sqrt(pi) Gamma(s + 1/2)), using recurrence and the ratio's large-s expansion.
        double recurrence = 1;
        while (spread < 8)
        {
            recurrence *= (spread + 0.5) / (spread + 1);
            spread++;
        }
        double inverse = 1 / spread;
        double ratio = Math.Sqrt(spread) * (1 + inverse * (1.0 / 8 + inverse * (1.0 / 128 - inverse * (5.0 / 1024))));
        return recurrence * ratio / (2 * Math.Sqrt(Math.PI));
    }

    private bool WriteOffshoreFrequencies(Vector4[] frequencies, double seconds, float orbitGain,
        IReadOnlyList<Vector4> seeds)
    {
        ArgumentNullException.ThrowIfNull(seeds);
        bool active = false;
        for (int mode = 0; mode < seeds.Count; mode++)
        {
            var pair = seeds[mode];
            if (pair == Vector4.Zero) continue;
            WriteFrequency(frequencies, mode, seconds, orbitGain, pair);
            active = true;
        }
        return active;
    }
}
