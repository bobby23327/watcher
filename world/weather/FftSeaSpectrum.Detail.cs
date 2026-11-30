using Godot;
using System;
using System.Collections.Generic;

public sealed partial class FftSeaSpectrum
{
    private const float DetailLowEdge = 0.54f;
    private readonly DetailSeaBandSettings? _detail;
    private readonly record struct DetailRadial(float Omega, float Measure);
    private readonly record struct DetailMode(int RadialIndex, Vector4 Phase);
    private List<DetailMode> _detailModes;
    private DetailRadial[] _detailRadii;
    private DetailWaveGroups _groups;

    private static DetailSeaBandSettings? ChooseDetailSettings(Band band, DetailSeaBandSettings? settings)
    {
        if (band is Band.WindChop or Band.WindRipple)
        {
            var value = settings ?? (band == Band.WindChop ? DetailSeaBandSettings.Chop : DetailSeaBandSettings.Ripple);
            value.Validate();
            return value;
        }
        if (settings.HasValue) throw new ArgumentException("Fetch and wave-packet settings require a detail band.", nameof(settings));
        return null;
    }

    private void BuildDetailModes(float domain, float peakLength, Vector2 wind, int seed)
    {
        var settings = _detail.Value;
        _groups = new(domain, peakLength, wind, seed, settings, LoopFrequency);
        BuildDetailLayout(Mathf.Tau / domain, peakLength, seed, settings);
        if (_detailModes.Count == 0)
            throw new ArgumentOutOfRangeException(nameof(peakLength), peakLength,
                $"No positive-energy Fourier cell on the {Resolution}×{Resolution} grid at {domain} m domain and {settings.DepthMeters} m depth " +
                $"fits the open wavenumber band ({DetailLowEdge}, {settings.ShortWaveCutoffRatio}) × peak wavenumber.");
        FillDetailDirection(wind, AirConditions.FairSpeed, false, _seeds);
        FillDetailDirection(wind, AirConditions.GaleSpeed, true, _stormSeeds);
    }

    private void BuildDetailLayout(float step, float peakLength, int seed, DetailSeaBandSettings settings)
    {
        _detailModes = new();
        var radii = new List<DetailRadial>();
        var indices = new Dictionary<DetailRadial, int>();
        using var rng = new RandomNumberGenerator { Seed = unchecked((ulong)seed) };
        foreach (var cell in TravellingCells())
        {
            if (Math.Max(Math.Abs(cell.X), Math.Abs(cell.Y)) > _groups.MaxCarrierCell) continue;
            var k = (Vector2)cell * step;
            float magnitude = k.Length();
            float measure = DetailCellMeasure(magnitude, step, peakLength, settings, out float omega);
            if (measure <= 0f) continue;
            // Sharing only identical radial inputs keeps the original floating-point spectrum.
            var radial = new DetailRadial(omega, measure);
            if (!indices.TryGetValue(radial, out int index))
            {
                index = radii.Count;
                indices.Add(radial, index);
                radii.Add(radial);
            }
            _detailModes.Add(new(index, GaussianPhase(rng)));
            AddPropagation(k / magnitude, magnitude, cell, omega);
            _groups.AddMode(cell, k);
        }
        _detailRadii = radii.ToArray();
    }

    private static float DetailCellMeasure(float k, float step, float peakLength, DetailSeaBandSettings settings, out float omega)
    {
        float kh = k * settings.DepthMeters;
        float tanh = MathF.Tanh(kh);
        omega = MathF.Sqrt(Gravity * k * tanh);
        float groupSpeed = 0.5f * Gravity * (tanh + kh * (1f - tanh * tanh)) / omega;
        float relativeK = k * peakLength / Mathf.Tau;
        float band = Mathf.SmoothStep(DetailLowEdge, 0.84f, relativeK)
            * (1f - Mathf.SmoothStep(0.76f * settings.ShortWaveCutoffRatio, settings.ShortWaveCutoffRatio, relativeK));
        float nondimensional = omega * MathF.Sqrt(settings.DepthMeters / Gravity);
        float tma = nondimensional < 1f ? 0.5f * nondimensional * nondimensional
            : 1f - 0.5f * MathF.Pow(MathF.Max(0f, 2f - nondimensional), 2f);
        // Convert energy per angular frequency and angle to this Cartesian Fourier cell.
        return band * tma * groupSpeed / k * (step * step);
    }

    private readonly record struct DetailLinearPower(float Gain, float Spread)
    {
        internal Vector2 At(float cosine)
        {
            if (Spread == 0f) return new Vector2(Gain, Gain);
            return new Vector2(MathF.Pow(0.5f * (1f + cosine), Spread), MathF.Pow(0.5f * (1f - cosine), Spread)) * Gain;
        }
    }

    private readonly record struct FetchLobe(double Wind, double Fetch, Vector2 Heading, float Spread, float Share, float Gamma)
    {
        private readonly float _peakOmega = 22f * MathF.Cbrt(Gravity * Gravity / ((float)Wind * (float)Fetch));
        private readonly float _alpha = 0.076f * MathF.Pow(Gravity * (float)Fetch / ((float)Wind * (float)Wind), -0.22f);
        private readonly double _precisePeakOmega = 22d * Math.Cbrt(Gravity * Gravity / (Wind * Fetch));
        private readonly double _logScale = Math.Log(Share * 0.076d * Gravity * Gravity) - 0.22d * Math.Log(Gravity * Fetch / (Wind * Wind));

        internal float CosineTo(Vector2 direction) => Mathf.Clamp(Heading.Dot(direction), -1f, 1f);

        internal DetailLinearPower LinearPower(DetailRadial radial)
        {
            if (Share == 0f) return default;
            float ratio = radial.Omega / _peakOmega;
            float width = ratio < 1f ? 0.07f : 0.09f;
            float separation = (ratio - 1f) / width;
            float peak = MathF.Pow(Gamma, MathF.Exp(-0.5f * separation * separation));
            float tail = MathF.Exp(-1.25f / MathF.Pow(ratio, 4f)) / MathF.Pow(radial.Omega, 5f);
            float spread = Spread * MathF.Pow(ratio, ratio < 1f ? (float)BelowPeakSpreadExponent : (float)AbovePeakSpreadExponent);
            float gain = Share * _alpha * Gravity * Gravity * peak * tail * radial.Measure * (float)MitsuyasuNormalizer(spread);
            return new(gain, spread);
        }

        internal RadialLogPower LogPower(DetailRadial radial)
        {
            if (Share == 0f) return new(double.NegativeInfinity, 0d);
            double ratio = radial.Omega / _precisePeakOmega;
            double spread = Spread * Math.Pow(ratio, ratio < 1d ? BelowPeakSpreadExponent : AbovePeakSpreadExponent);
            double separation = (ratio - 1d) / (ratio < 1d ? 0.07d : 0.09d);
            double logPeak = Math.Log(Gamma) * Math.Exp(-0.5d * separation * separation);
            double logTail = -1.25d / Math.Pow(ratio, 4d) - 5d * Math.Log(radial.Omega);
            return new(_logScale + logPeak + logTail + Math.Log(radial.Measure * MitsuyasuNormalizer(spread)), spread);
        }
    }

    private void FillDetailDirection(Vector2 wind, float speed, bool squall, List<Vector4> target)
    {
        if (!(float.IsFinite(speed) && speed > 0f)) throw new ArgumentOutOfRangeException(nameof(speed));
        var settings = _detail.Value;
        float spread = settings.DirectionalSpread * (squall ? 1.25f : 1f);
        var primary = new FetchLobe(speed, settings.FetchMeters, wind, spread, 1f - settings.CrossingFraction, settings.PeakEnhancement);
        var crossing = new FetchLobe((double)settings.CrossingWindSpeedRatio * speed, (double)settings.CrossingFetchRatio * settings.FetchMeters,
            wind.Rotated(Mathf.DegToRad(settings.CrossingAngleDegrees)), spread * 0.64f, settings.CrossingFraction, settings.PeakEnhancement);
        // A peak far beyond the band makes even its strongest represented tail tiny. Preserve directional ratios before float underflow.
        const float minLinearPeak = 1e-20f;
        float largest = FillLinearDetailSeeds(primary, crossing, target);
        if (!(float.IsFinite(largest) && largest >= minLinearPeak)) FillRelativeDetailSeeds(primary, crossing, target);
        NormalizeVariance(target);
    }

    private float FillLinearDetailSeeds(FetchLobe primary, FetchLobe crossing, List<Vector4> target)
    {
        Span<DetailLinearPower> incidentRadii = stackalloc DetailLinearPower[_detailRadii.Length];
        Span<DetailLinearPower> crossRadii = stackalloc DetailLinearPower[_detailRadii.Length];
        for (int i = 0; i < _detailRadii.Length; i++)
        {
            incidentRadii[i] = primary.LinearPower(_detailRadii[i]);
            crossRadii[i] = crossing.LinearPower(_detailRadii[i]);
        }
        float largest = 0f;
        target.Clear();
        for (int i = 0; i < _detailModes.Count; i++)
        {
            var mode = _detailModes[i];
            var direction = new Vector2(_propagation[i].X, _propagation[i].Y);
            var power = incidentRadii[mode.RadialIndex].At(primary.CosineTo(direction))
                + crossRadii[mode.RadialIndex].At(crossing.CosineTo(direction));
            largest = MathF.Max(largest, MathF.Max(power.X, power.Y));
            float forward = MathF.Sqrt(power.X), reverse = MathF.Sqrt(power.Y);
            target.Add(mode.Phase * new Vector4(forward, forward, reverse, reverse));
        }
        return largest;
    }

    private void FillRelativeDetailSeeds(FetchLobe primary, FetchLobe crossing, List<Vector4> target)
    {
        Span<RadialLogPower> incidentRadii = stackalloc RadialLogPower[_detailRadii.Length];
        Span<RadialLogPower> crossRadii = stackalloc RadialLogPower[_detailRadii.Length];
        for (int i = 0; i < _detailRadii.Length; i++)
        {
            incidentRadii[i] = primary.LogPower(_detailRadii[i]);
            crossRadii[i] = crossing.LogPower(_detailRadii[i]);
        }
        Span<ModeLogPower> powers = stackalloc ModeLogPower[_detailModes.Count];
        double largest = double.NegativeInfinity;
        for (int i = 0; i < powers.Length; i++)
        {
            var direction = new Vector2(_propagation[i].X, _propagation[i].Y);
            int ring = _detailModes[i].RadialIndex;
            double incident = primary.CosineTo(direction), cross = crossing.CosineTo(direction);
            powers[i] = new(
                AddLogPowers(incidentRadii[ring].At(0.5d * (1d + incident)), crossRadii[ring].At(0.5d * (1d + cross))),
                AddLogPowers(incidentRadii[ring].At(0.5d * (1d - incident)), crossRadii[ring].At(0.5d * (1d - cross))));
            largest = Math.Max(largest, Math.Max(powers[i].Forward, powers[i].Reverse));
        }
        if (!double.IsFinite(largest)) throw new InvalidOperationException("The fetch spectrum has no energy within its wave band.");
        for (int i = 0; i < powers.Length; i++)
        {
            float forward = (float)Math.Exp(0.5d * (powers[i].Forward - largest));
            float reverse = (float)Math.Exp(0.5d * (powers[i].Reverse - largest));
            target[i] = _detailModes[i].Phase * new Vector4(forward, forward, reverse, reverse);
        }
    }

    private static double AddLogPowers(double first, double second)
    {
        double larger = Math.Max(first, second);
        if (double.IsNegativeInfinity(larger)) return larger;
        return larger + Math.Log(1d + Math.Exp(Math.Min(first, second) - larger));
    }
}
