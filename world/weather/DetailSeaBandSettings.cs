using System;

public readonly record struct DetailSeaBandSettings(float FetchMeters, float DepthMeters, float DirectionalSpread,
    float CrossingFraction, float ShortWaveCutoffRatio, float OrbitGain, float GroupContrast, float PhaseWarpFraction,
    float AdvectedNoiseFraction)
{
    public float DomainMeters { get; init; }
    public float PeakWavelengthMeters { get; init; }
    public float CrossingAngleDegrees { get; init; } = 36f;
    public float CrossingFetchRatio { get; init; } = 0.67f;
    public float CrossingWindSpeedRatio { get; init; } = 0.84f;
    public float PeakEnhancement { get; init; } = FftSeaSpectrum.PeakEnhancement;

    public static DetailSeaBandSettings Chop => new(4200f, 3f, 8f, 0.18f, 2.75f, 0.85f, 0.30f, 0.045f, 0.12f);
    public static DetailSeaBandSettings Ripple => new(880f, 1.1f, 5f, 0.24f, 3.1f, 0.65f, 0.36f, 0.055f, 0.16f)
        { CrossingAngleDegrees = -27f };

    public void Validate()
    {
        if (!float.IsFinite(DomainMeters) || DomainMeters < 0f) throw new ArgumentOutOfRangeException(nameof(DomainMeters));
        if (!float.IsFinite(PeakWavelengthMeters) || PeakWavelengthMeters < 0f) throw new ArgumentOutOfRangeException(nameof(PeakWavelengthMeters));
        if (!float.IsFinite(FetchMeters) || FetchMeters <= 0f) throw new ArgumentOutOfRangeException(nameof(FetchMeters));
        if (!float.IsFinite(DepthMeters) || DepthMeters <= 0f) throw new ArgumentOutOfRangeException(nameof(DepthMeters));
        if (!float.IsFinite(DirectionalSpread) || DirectionalSpread < 0f) throw new ArgumentOutOfRangeException(nameof(DirectionalSpread));
        if (!(CrossingFraction >= 0f && CrossingFraction <= 1f)) throw new ArgumentOutOfRangeException(nameof(CrossingFraction));
        if (!float.IsFinite(ShortWaveCutoffRatio) || ShortWaveCutoffRatio <= 1f)
            throw new ArgumentOutOfRangeException(nameof(ShortWaveCutoffRatio), ShortWaveCutoffRatio,
                "The short-wave cutoff must exceed the peak wavenumber (ratio > 1).");
        if (!float.IsFinite(OrbitGain) || OrbitGain < 0f) throw new ArgumentOutOfRangeException(nameof(OrbitGain));
        if (!(GroupContrast >= 0f && GroupContrast <= 1f)) throw new ArgumentOutOfRangeException(nameof(GroupContrast));
        if (!(PhaseWarpFraction >= 0f && PhaseWarpFraction <= 0.12f)) throw new ArgumentOutOfRangeException(nameof(PhaseWarpFraction));
        if (!(AdvectedNoiseFraction >= 0f && AdvectedNoiseFraction <= 1f)) throw new ArgumentOutOfRangeException(nameof(AdvectedNoiseFraction));
        if (!float.IsFinite(CrossingAngleDegrees)) throw new ArgumentOutOfRangeException(nameof(CrossingAngleDegrees));
        if (!float.IsFinite(CrossingFetchRatio) || CrossingFetchRatio <= 0f) throw new ArgumentOutOfRangeException(nameof(CrossingFetchRatio));
        if (!float.IsFinite(CrossingWindSpeedRatio) || CrossingWindSpeedRatio <= 0f) throw new ArgumentOutOfRangeException(nameof(CrossingWindSpeedRatio));
        if (!float.IsFinite(PeakEnhancement) || PeakEnhancement < 1f) throw new ArgumentOutOfRangeException(nameof(PeakEnhancement));
    }
}
