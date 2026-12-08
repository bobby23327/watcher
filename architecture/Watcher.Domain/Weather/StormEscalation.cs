using System;

namespace Watcher.Domain.Weather;

public readonly record struct StormEscalationReading(
    float WindFromDegrees,
    float MinWindSpeed,
    float MinRainRate,
    float WindDirectionWeight,
    float MinSquallWeight,
    float LightningFrequencyMultiplier = StormEscalationProfile.DefaultStartLightningFrequencyMultiplier,
    float MinHillStrength = 0f,
    float MinOffshoreRiseMeters = 0f)
{
    public static StormEscalationReading None { get; } = new(0f, 0f, 0f, 0f, 0f,
        StormEscalationProfile.DefaultStartLightningFrequencyMultiplier, 0f, 0f);

    public bool IsActive => MinWindSpeed > 0f || MinRainRate > 0f || MinSquallWeight > 0f
        || LightningFrequencyMultiplier > StormEscalationProfile.DefaultStartLightningFrequencyMultiplier
        || MinHillStrength > 0f || MinOffshoreRiseMeters > 0f;

    public WindReading ApplyWind(WindReading baseline, bool overridesWind)
    {
        if (overridesWind || MinWindSpeed <= 0f) return baseline;
        float speed = MathF.Max(baseline.Speed, MinWindSpeed);
        if (WindDirectionWeight <= 0f) return new(baseline.FromDegrees, speed);
        var steered = baseline.BlendTo(new(WindFromDegrees, speed), WindDirectionWeight);
        return new(steered.FromDegrees, speed);
    }

    public float ApplyRain(float baselineRainRate, bool overridesRain) =>
        overridesRain || MinRainRate <= 0f ? baselineRainRate : MathF.Max(baselineRainRate, MinRainRate);

    public AirReading Apply(AirReading baseline, bool overridesWind, bool overridesRain) =>
        new(ApplyWind(baseline.Wind, overridesWind), ApplyRain(baseline.RainRate, overridesRain));
}

public sealed record StormEscalationProfile
{
    public const float DefaultEvacuationBearingDegrees = 225f;
    public const float DefaultStartWindSpeed = 5.5f;
    public const float DefaultPeakWindSpeed = 26.0f;
    public const float DefaultStartRainRate = 0.0f;
    public const float DefaultPeakRainRate = 52.0f;
    public const double DefaultRampDurationSeconds = 1080.0d;
    public const float DefaultWindExponent = 1.15f;
    public const float DefaultRainExponent = 1.55f;
    public const float DefaultMaxWindDirectionWeight = 0.85f;
    public const double DefaultSquallWeightStartSeconds = 300.0d;
    public const float DefaultMaxSquallWeight = 0.85f;
    public const float DefaultStartLightningFrequencyMultiplier = 1.0f;
    public const float DefaultPeakLightningFrequencyMultiplier = 2.5f;
    public const float DefaultLightningFrequencyExponent = 1.35f;
    public const float DefaultStartHillStrength = 0.36f;
    public const float DefaultPeakHillStrength = 1.0f;
    public const float DefaultHillStrengthExponent = 0.72f;
    public const float DefaultStartOffshoreRiseMeters = 0.0f;
    public const float DefaultPeakOffshoreRiseMeters = 24.0f;
    public const float DefaultOffshoreRiseExponent = 1.45f;
    public const float MaximumOffshoreRiseMeters = 60.0f;

    public static StormEscalationProfile Evacuation { get; } = new(
        DefaultEvacuationBearingDegrees,
        DefaultStartWindSpeed,
        DefaultPeakWindSpeed,
        DefaultStartRainRate,
        DefaultPeakRainRate,
        DefaultRampDurationSeconds,
        DefaultWindExponent,
        DefaultRainExponent,
        DefaultMaxWindDirectionWeight,
        DefaultSquallWeightStartSeconds,
        DefaultMaxSquallWeight,
        DefaultStartLightningFrequencyMultiplier,
        DefaultPeakLightningFrequencyMultiplier,
        DefaultLightningFrequencyExponent,
        DefaultStartHillStrength,
        DefaultPeakHillStrength,
        DefaultHillStrengthExponent,
        DefaultStartOffshoreRiseMeters,
        DefaultPeakOffshoreRiseMeters,
        DefaultOffshoreRiseExponent);

    public float WindFromDegrees { get; }
    public float StartWindSpeed { get; }
    public float PeakWindSpeed { get; }
    public float StartRainRate { get; }
    public float PeakRainRate { get; }
    public double RampDurationSeconds { get; }
    public float WindExponent { get; }
    public float RainExponent { get; }
    public float MaxWindDirectionWeight { get; }
    public double SquallWeightStartSeconds { get; }
    public float MaxSquallWeight { get; }
    public float StartLightningFrequencyMultiplier { get; }
    public float PeakLightningFrequencyMultiplier { get; }
    public float LightningFrequencyExponent { get; }
    public float StartHillStrength { get; }
    public float PeakHillStrength { get; }
    public float HillStrengthExponent { get; }
    public float StartOffshoreRiseMeters { get; }
    public float PeakOffshoreRiseMeters { get; }
    public float OffshoreRiseExponent { get; }

    public StormEscalationProfile(
        float windFromDegrees,
        float startWindSpeed,
        float peakWindSpeed,
        float startRainRate,
        float peakRainRate,
        double rampDurationSeconds,
        float windExponent = DefaultWindExponent,
        float rainExponent = DefaultRainExponent,
        float maxWindDirectionWeight = DefaultMaxWindDirectionWeight,
        double squallWeightStartSeconds = DefaultSquallWeightStartSeconds,
        float maxSquallWeight = DefaultMaxSquallWeight,
        float startLightningFrequencyMultiplier = DefaultStartLightningFrequencyMultiplier,
        float peakLightningFrequencyMultiplier = DefaultPeakLightningFrequencyMultiplier,
        float lightningFrequencyExponent = DefaultLightningFrequencyExponent,
        float startHillStrength = DefaultStartHillStrength,
        float peakHillStrength = DefaultPeakHillStrength,
        float hillStrengthExponent = DefaultHillStrengthExponent,
        float startOffshoreRiseMeters = DefaultStartOffshoreRiseMeters,
        float peakOffshoreRiseMeters = DefaultPeakOffshoreRiseMeters,
        float offshoreRiseExponent = DefaultOffshoreRiseExponent)
    {
        ValidateAirBounds(windFromDegrees, startWindSpeed, peakWindSpeed, startRainRate, peakRainRate,
            rampDurationSeconds, windExponent, rainExponent, maxWindDirectionWeight, squallWeightStartSeconds, maxSquallWeight);
        ValidateLightningBounds(startLightningFrequencyMultiplier, peakLightningFrequencyMultiplier, lightningFrequencyExponent);
        ValidateHillBounds(startHillStrength, peakHillStrength, hillStrengthExponent);
        ValidateOffshoreRiseBounds(startOffshoreRiseMeters, peakOffshoreRiseMeters, offshoreRiseExponent);

        WindFromDegrees = windFromDegrees % 360f;
        StartWindSpeed = startWindSpeed;
        PeakWindSpeed = peakWindSpeed;
        StartRainRate = startRainRate;
        PeakRainRate = peakRainRate;
        RampDurationSeconds = rampDurationSeconds;
        WindExponent = windExponent;
        RainExponent = rainExponent;
        MaxWindDirectionWeight = maxWindDirectionWeight;
        SquallWeightStartSeconds = squallWeightStartSeconds;
        MaxSquallWeight = maxSquallWeight;
        StartLightningFrequencyMultiplier = startLightningFrequencyMultiplier;
        PeakLightningFrequencyMultiplier = peakLightningFrequencyMultiplier;
        LightningFrequencyExponent = lightningFrequencyExponent;
        StartHillStrength = startHillStrength;
        PeakHillStrength = peakHillStrength;
        HillStrengthExponent = hillStrengthExponent;
        StartOffshoreRiseMeters = startOffshoreRiseMeters;
        PeakOffshoreRiseMeters = peakOffshoreRiseMeters;
        OffshoreRiseExponent = offshoreRiseExponent;
    }

    private static void ValidateAirBounds(
        float windFromDegrees, float startWindSpeed, float peakWindSpeed, float startRainRate, float peakRainRate,
        double rampDurationSeconds, float windExponent, float rainExponent, float maxWindDirectionWeight,
        double squallWeightStartSeconds, float maxSquallWeight)
    {
        if (!float.IsFinite(windFromDegrees) || windFromDegrees is < 0f or > 360f)
            throw new ArgumentOutOfRangeException(nameof(windFromDegrees));
        if (!float.IsFinite(startWindSpeed) || startWindSpeed is < 0f or > WindReading.MaximumSpeed)
            throw new ArgumentOutOfRangeException(nameof(startWindSpeed));
        if (!float.IsFinite(peakWindSpeed) || peakWindSpeed < startWindSpeed || peakWindSpeed > WindReading.MaximumSpeed)
            throw new ArgumentOutOfRangeException(nameof(peakWindSpeed));
        if (!float.IsFinite(startRainRate) || startRainRate is < 0f or > 100f)
            throw new ArgumentOutOfRangeException(nameof(startRainRate));
        if (!float.IsFinite(peakRainRate) || peakRainRate < startRainRate || peakRainRate > 100f)
            throw new ArgumentOutOfRangeException(nameof(peakRainRate));
        if (!double.IsFinite(rampDurationSeconds) || rampDurationSeconds <= 0d)
            throw new ArgumentOutOfRangeException(nameof(rampDurationSeconds));
        if (!float.IsFinite(windExponent) || windExponent <= 0f)
            throw new ArgumentOutOfRangeException(nameof(windExponent));
        if (!float.IsFinite(rainExponent) || rainExponent <= 0f)
            throw new ArgumentOutOfRangeException(nameof(rainExponent));
        if (!float.IsFinite(maxWindDirectionWeight) || maxWindDirectionWeight is < 0f or > 1f)
            throw new ArgumentOutOfRangeException(nameof(maxWindDirectionWeight));
        if (!double.IsFinite(squallWeightStartSeconds) || squallWeightStartSeconds < 0d || squallWeightStartSeconds >= rampDurationSeconds)
            throw new ArgumentOutOfRangeException(nameof(squallWeightStartSeconds));
        if (!float.IsFinite(maxSquallWeight) || maxSquallWeight is < 0f or > 1f)
            throw new ArgumentOutOfRangeException(nameof(maxSquallWeight));
    }

    private static void ValidateLightningBounds(float startMultiplier, float peakMultiplier, float exponent)
    {
        if (!float.IsFinite(startMultiplier) || startMultiplier <= 0f)
            throw new ArgumentOutOfRangeException(nameof(startMultiplier));
        if (!float.IsFinite(peakMultiplier) || peakMultiplier < startMultiplier)
            throw new ArgumentOutOfRangeException(nameof(peakMultiplier));
        if (!float.IsFinite(exponent) || exponent <= 0f)
            throw new ArgumentOutOfRangeException(nameof(exponent));
    }

    private static void ValidateHillBounds(float startStrength, float peakStrength, float exponent)
    {
        if (!float.IsFinite(startStrength) || startStrength is < 0f or > 1f)
            throw new ArgumentOutOfRangeException(nameof(startStrength));
        if (!float.IsFinite(peakStrength) || peakStrength < startStrength || peakStrength > 1f)
            throw new ArgumentOutOfRangeException(nameof(peakStrength));
        if (!float.IsFinite(exponent) || exponent <= 0f)
            throw new ArgumentOutOfRangeException(nameof(exponent));
    }

    private static void ValidateOffshoreRiseBounds(float startMeters, float peakMeters, float exponent)
    {
        if (!float.IsFinite(startMeters) || startMeters is < 0f or > MaximumOffshoreRiseMeters)
            throw new ArgumentOutOfRangeException(nameof(startMeters));
        if (!float.IsFinite(peakMeters) || peakMeters < startMeters || peakMeters > MaximumOffshoreRiseMeters)
            throw new ArgumentOutOfRangeException(nameof(peakMeters));
        if (!float.IsFinite(exponent) || exponent <= 0f)
            throw new ArgumentOutOfRangeException(nameof(exponent));
    }

    public StormEscalationReading Evaluate(double elapsedSeconds)
    {
        if (!double.IsFinite(elapsedSeconds) || elapsedSeconds < 0d)
            throw new ArgumentOutOfRangeException(nameof(elapsedSeconds));
        float progress = (float)Math.Clamp(elapsedSeconds / RampDurationSeconds, 0d, 1d);
        float wind = StartWindSpeed + (PeakWindSpeed - StartWindSpeed) * MathF.Pow(progress, WindExponent);
        float rain = StartRainRate + (PeakRainRate - StartRainRate) * MathF.Pow(progress, RainExponent);
        float directionWeight = SmoothStep(0.10f, 0.85f, progress) * MaxWindDirectionWeight;
        float squallSpan = (float)((elapsedSeconds - SquallWeightStartSeconds) / (RampDurationSeconds - SquallWeightStartSeconds));
        float squallWeight = SmoothStep(0f, 1f, squallSpan) * MaxSquallWeight;
        float lightningFrequency = StartLightningFrequencyMultiplier
            + (PeakLightningFrequencyMultiplier - StartLightningFrequencyMultiplier) * MathF.Pow(progress, LightningFrequencyExponent);
        // Forerunning storm swell builds earlier than local gale winds so rolling ocean hills grow visibly from the start.
        float hillStrength = StartHillStrength + (PeakHillStrength - StartHillStrength) * MathF.Pow(progress, HillStrengthExponent);
        float offshoreRise = StartOffshoreRiseMeters
            + (PeakOffshoreRiseMeters - StartOffshoreRiseMeters) * MathF.Pow(progress, OffshoreRiseExponent);
        return new(WindFromDegrees, wind, rain, directionWeight, squallWeight, lightningFrequency, hillStrength, offshoreRise);
    }

    private static float SmoothStep(float edge0, float edge1, float value)
    {
        float t = Math.Clamp((value - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }
}
