#nullable enable
using System;
using System.Numerics;
using System.Text.Json.Serialization;
using Watcher.Domain.Magnetic;

public enum MagneticStoryOverrideMode
{
    PointAtChartTarget = 0,
    GlobalDirectionBias = 1,
    ForceTurbulence = 2,
    LocalChartZone = 3,
}

public sealed record MagneticStoryOverride(
    [property: JsonRequired] string Id,
    [property: JsonRequired] MagneticStoryOverrideMode Mode,
    double ChartX = 0d,
    float ChartY = 0f,
    double ChartZ = 0d,
    float DirectionX = 0f,
    float DirectionY = 0f,
    float DirectionZ = -1f,
    float Strength = 2.5f,
    float CoreRadius = 15f,
    float OuterRadius = 120f,
    float Turbulence = 0.25f,
    float ElectromagneticStrength = 0f,
    float SpinRateRadiansPerSecond = 0f,
    bool PersistInVoyage = true)
{
    public void Validate()
    {
        if (string.IsNullOrWhiteSpace(Id) || Id.Length > 64)
            throw new ArgumentException("A magnetic story override needs a non-empty ID up to 64 characters.", nameof(Id));
        if (!Enum.IsDefined(Mode))
            throw new ArgumentOutOfRangeException(nameof(Mode));
        if (!double.IsFinite(ChartX) || !float.IsFinite(ChartY) || !double.IsFinite(ChartZ))
            throw new ArgumentOutOfRangeException(nameof(ChartX), "Chart coordinates must be finite.");
        if (!float.IsFinite(DirectionX) || !float.IsFinite(DirectionY) || !float.IsFinite(DirectionZ))
            throw new ArgumentOutOfRangeException(nameof(DirectionX), "Direction must be finite.");
        if (!float.IsFinite(Strength) || MathF.Abs(Strength) > 64f)
            throw new ArgumentOutOfRangeException(nameof(Strength));
        if (!float.IsFinite(CoreRadius) || !float.IsFinite(OuterRadius) || CoreRadius < 0f || OuterRadius <= 0f || CoreRadius > OuterRadius)
            throw new ArgumentOutOfRangeException(nameof(OuterRadius));
        if (!float.IsFinite(Turbulence) || Turbulence is < 0f or > 1f)
            throw new ArgumentOutOfRangeException(nameof(Turbulence));
        if (!float.IsFinite(ElectromagneticStrength) || ElectromagneticStrength is < 0f or > 1f)
            throw new ArgumentOutOfRangeException(nameof(ElectromagneticStrength));
        if (!float.IsFinite(SpinRateRadiansPerSecond) || MathF.Abs(SpinRateRadiansPerSecond) > 24f)
            throw new ArgumentOutOfRangeException(nameof(SpinRateRadiansPerSecond));
    }

    internal Vector3 DirectionVector => new(DirectionX, DirectionY, DirectionZ);
}
