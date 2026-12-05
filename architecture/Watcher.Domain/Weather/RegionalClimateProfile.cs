using System;

namespace Watcher.Domain.Weather;

public sealed record RegionalClimateProfile
{
    public float PrevailingCenterDegrees { get; init; } = 248f;
    public float PrevailingSectorHalfSpanDegrees { get; init; } = 64f;
    public float FrontVeerMaxDegrees { get; init; } = 32f;
    public float BaseWindSpeedMinMps { get; init; } = 2.5f;
    public float BaseWindSpeedMaxMps { get; init; } = 10.5f;
    public float DailyWindSpeedFloorMps { get; init; } = 1.0f;
    public float DailyWindSpeedCapMps { get; init; } = 14.0f;
    public float SpatialWavelengthMetres { get; init; } = 2800f;
    public float SpatialBearingAmplitudeDegrees { get; init; } = 24f;
    public float SpatialSpeedAmplitudeMps { get; init; } = 3.5f;
    public float MinPressureHpa { get; init; } = 988f;
    public float MaxPressureHpa { get; init; } = 1028f;
    public float MajorStormInstabilityThreshold { get; init; } = 0.72f;
    public double MajorStormCooldownGameHours { get; init; } = 6.0d;
    public double ShowerWindowGameHours { get; init; } = 1.25d;
    public double ShowerMinLifetimeGameHours { get; init; } = 2.0d;
    public double ShowerMaxLifetimeGameHours { get; init; } = 5.0d;
    public float ShowerMinRainMmPerHour { get; init; } = 8f;
    public float ShowerMaxRainMmPerHour { get; init; } = 28f;
    public int MaxClimateShowers { get; init; } = 3;
    public float ShowerMinRangeMetres { get; init; } = 2000f;
    public float ShowerMaxRangeMetres { get; init; } = 6200f;
    public float CloudWallInflowRangeMetres { get; init; } = 16000f;
    public float CloudWallBearingSpreadScale { get; init; } = 0.75f;
    public float AuroraExclusionHalfAngleDegrees { get; init; } = 35f;

    public static RegionalClimateProfile NorthReach { get; } = new();

    public void Validate()
    {
        RequireRange(PrevailingCenterDegrees, 0f, 360f, nameof(PrevailingCenterDegrees));
        RequireRange(PrevailingSectorHalfSpanDegrees, 0f, 180f, nameof(PrevailingSectorHalfSpanDegrees));
        RequireRange(FrontVeerMaxDegrees, 0f, 90f, nameof(FrontVeerMaxDegrees));
        RequireRange(BaseWindSpeedMinMps, 0f, WindReading.MaximumSpeed, nameof(BaseWindSpeedMinMps));
        RequireRange(BaseWindSpeedMaxMps, BaseWindSpeedMinMps, WindReading.MaximumSpeed, nameof(BaseWindSpeedMaxMps));
        RequireRange(DailyWindSpeedFloorMps, 0f, WindReading.MaximumSpeed, nameof(DailyWindSpeedFloorMps));
        RequireRange(DailyWindSpeedCapMps, DailyWindSpeedFloorMps, WindReading.MaximumSpeed, nameof(DailyWindSpeedCapMps));
        RequirePositive(SpatialWavelengthMetres, nameof(SpatialWavelengthMetres));
        RequireRange(SpatialBearingAmplitudeDegrees, 0f, 90f, nameof(SpatialBearingAmplitudeDegrees));
        RequireRange(SpatialSpeedAmplitudeMps, 0f, 20f, nameof(SpatialSpeedAmplitudeMps));
        RequireRange(MinPressureHpa, 900f, 1060f, nameof(MinPressureHpa));
        RequireRange(MaxPressureHpa, MinPressureHpa + 1f, 1080f, nameof(MaxPressureHpa));
        RequireRange(MajorStormInstabilityThreshold, 0f, 1f, nameof(MajorStormInstabilityThreshold));
        RequirePositive(MajorStormCooldownGameHours, nameof(MajorStormCooldownGameHours));
        RequirePositive(ShowerWindowGameHours, nameof(ShowerWindowGameHours));
        RequirePositive(ShowerMinLifetimeGameHours, nameof(ShowerMinLifetimeGameHours));
        if (!double.IsFinite(ShowerMaxLifetimeGameHours) || ShowerMaxLifetimeGameHours < ShowerMinLifetimeGameHours)
            throw new ArgumentOutOfRangeException(nameof(ShowerMaxLifetimeGameHours));
        RequireRange(ShowerMinRainMmPerHour, 0f, 100f, nameof(ShowerMinRainMmPerHour));
        RequireRange(ShowerMaxRainMmPerHour, ShowerMinRainMmPerHour, 100f, nameof(ShowerMaxRainMmPerHour));
        if (MaxClimateShowers is < 0 or > 4)
            throw new ArgumentOutOfRangeException(nameof(MaxClimateShowers));
        RequirePositive(ShowerMinRangeMetres, nameof(ShowerMinRangeMetres));
        if (!float.IsFinite(ShowerMaxRangeMetres) || ShowerMaxRangeMetres < ShowerMinRangeMetres)
            throw new ArgumentOutOfRangeException(nameof(ShowerMaxRangeMetres));
        RequirePositive(CloudWallInflowRangeMetres, nameof(CloudWallInflowRangeMetres));
        RequireRange(CloudWallBearingSpreadScale, 0f, 1f, nameof(CloudWallBearingSpreadScale));
        RequireRange(AuroraExclusionHalfAngleDegrees, 0f, 90f, nameof(AuroraExclusionHalfAngleDegrees));
    }

    private static void RequireRange(float value, float min, float max, string name)
    {
        if (!float.IsFinite(value) || value < min || value > max)
            throw new ArgumentOutOfRangeException(name);
    }

    private static void RequirePositive(double value, string name)
    {
        if (!double.IsFinite(value) || value <= 0d)
            throw new ArgumentOutOfRangeException(name);
    }
}
