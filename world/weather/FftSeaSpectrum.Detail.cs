using Godot;
using System;
using System.Collections.Generic;

public sealed partial class FftSeaSpectrum
{
    private const float DetailLowEdge = 0.54f;
    private readonly DetailSeaBandSettings? _detail;
    private readonly record struct DetailCell(float Omega, float Measure, Vector4 Phase);
    private List<DetailCell> _detailCells;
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
        float step = Mathf.Tau / domain;
        _detailCells = new();
        _groups = new(domain, peakLength, wind, seed, settings, LoopFrequency);
        using var rng = new RandomNumberGenerator { Seed = unchecked((ulong)seed) };
        foreach (var cell in TravellingCells())
        {
            if (Math.Max(Math.Abs(cell.X), Math.Abs(cell.Y)) > _groups.MaxCarrierCell) continue;
            var k = (Vector2)cell * step;
            float magnitude = k.Length();
            float measure = DetailCellMeasure(magnitude, step, peakLength, settings, out float omega);
            if (measure <= 0f) continue;
            _detailCells.Add(new(omega, measure, GaussianPhase(rng)));
            AddPropagation(k / magnitude, magnitude, cell, omega);
            _groups.AddMode(cell, k);
        }
        if (_detailCells.Count == 0)
            throw new ArgumentOutOfRangeException(nameof(peakLength), peakLength,
                $"No positive-energy Fourier cell on the {Resolution}×{Resolution} grid at {domain} m domain and {settings.DepthMeters} m depth " +
                $"fits the open wavenumber band ({DetailLowEdge}, {settings.ShortWaveCutoffRatio}) × peak wavenumber.");
        FillDetailDirection(wind, AirConditions.FairSpeed, false, _seeds);
        FillDetailDirection(wind, AirConditions.GaleSpeed, true, _stormSeeds);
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

    private readonly record struct FetchLobe(double Wind, double Fetch, Vector2 Heading, float Spread, float Share, float Gamma)
    {
        private readonly float _peakOmega = 22f * MathF.Cbrt(Gravity * Gravity / ((float)Wind * (float)Fetch));
        private readonly float _alpha = 0.076f * MathF.Pow(Gravity * (float)Fetch / ((float)Wind * (float)Wind), -0.22f);
        private readonly double _precisePeakOmega = 22d * Math.Cbrt(Gravity * Gravity / (Wind * Fetch));
        private readonly double _logScale = Math.Log(Share * 0.076d * Gravity * Gravity) - 0.22d * Math.Log(Gravity * Fetch / (Wind * Wind));

        internal Vector2 Power(DetailCell cell, Vector2 direction)
        {
            if (Share == 0f) return Vector2.Zero;
            float ratio = cell.Omega / _peakOmega;
            float width = ratio < 1f ? 0.07f : 0.09f;
            float separation = (ratio - 1f) / width;
            float peak = MathF.Pow(Gamma, MathF.Exp(-0.5f * separation * separation));
            float tail = MathF.Exp(-1.25f / MathF.Pow(ratio, 4f)) / MathF.Pow(cell.Omega, 5f);
            float spread = Spread * MathF.Pow(ratio, ratio < 1f ? (float)BelowPeakSpreadExponent : (float)AbovePeakSpreadExponent);
            float cos = Mathf.Clamp(Heading.Dot(direction), -1f, 1f);
            var weights = new Vector2(MathF.Pow(0.5f * (1f + cos), spread), MathF.Pow(0.5f * (1f - cos), spread));
            return weights * (Share * _alpha * Gravity * Gravity * peak * tail * cell.Measure * (float)MitsuyasuNormalizer(spread));
        }

        internal ModeLogPower LogPower(DetailCell cell, Vector2 direction)
        {
            if (Share == 0f) return new(double.NegativeInfinity, double.NegativeInfinity);
            double ratio = cell.Omega / _precisePeakOmega;
            double spread = Spread * Math.Pow(ratio, ratio < 1d ? BelowPeakSpreadExponent : AbovePeakSpreadExponent);
            double separation = (ratio - 1d) / (ratio < 1d ? 0.07d : 0.09d);
            double logPeak = Math.Log(Gamma) * Math.Exp(-0.5d * separation * separation);
            double logTail = -1.25d / Math.Pow(ratio, 4d) - 5d * Math.Log(cell.Omega);
            var radial = new RadialLogPower(_logScale + logPeak + logTail + Math.Log(cell.Measure * MitsuyasuNormalizer(spread)), spread);
            double cos = Mathf.Clamp(Heading.Dot(direction), -1f, 1f);
            return new(radial.At(0.5d * (1d + cos)), radial.At(0.5d * (1d - cos)));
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
        float largest = 0f;
        target.Clear();
        for (int i = 0; i < _detailCells.Count; i++)
        {
            var cell = _detailCells[i];
            var direction = new Vector2(_propagation[i].X, _propagation[i].Y);
            var power = primary.Power(cell, direction) + crossing.Power(cell, direction);
            largest = MathF.Max(largest, MathF.Max(power.X, power.Y));
            float forward = MathF.Sqrt(power.X), reverse = MathF.Sqrt(power.Y);
            target.Add(cell.Phase * new Vector4(forward, forward, reverse, reverse));
        }
        return largest;
    }

    private void FillRelativeDetailSeeds(FetchLobe primary, FetchLobe crossing, List<Vector4> target)
    {
        Span<ModeLogPower> powers = stackalloc ModeLogPower[_detailCells.Count];
        double largest = double.NegativeInfinity;
        for (int i = 0; i < powers.Length; i++)
        {
            var direction = new Vector2(_propagation[i].X, _propagation[i].Y);
            var incident = primary.LogPower(_detailCells[i], direction);
            var cross = crossing.LogPower(_detailCells[i], direction);
            powers[i] = new(AddLogPowers(incident.Forward, cross.Forward), AddLogPowers(incident.Reverse, cross.Reverse));
            largest = Math.Max(largest, Math.Max(powers[i].Forward, powers[i].Reverse));
        }
        if (!double.IsFinite(largest)) throw new InvalidOperationException("The fetch spectrum has no energy within its wave band.");
        for (int i = 0; i < powers.Length; i++)
        {
            float forward = (float)Math.Exp(0.5d * (powers[i].Forward - largest));
            float reverse = (float)Math.Exp(0.5d * (powers[i].Reverse - largest));
            target[i] = _detailCells[i].Phase * new Vector4(forward, forward, reverse, reverse);
        }
    }

    private static double AddLogPowers(double first, double second)
    {
        double larger = Math.Max(first, second);
        if (double.IsNegativeInfinity(larger)) return larger;
        return larger + Math.Log(1d + Math.Exp(Math.Min(first, second) - larger));
    }
}
