using System;

namespace Watcher.Domain.Voyage;

public static class RingWaveSettings
{
    public const int HardSlotLimit = 3;
}

public readonly record struct RingWaveSlot(
    ulong Id,
    float ChartX,
    float ChartZ,
    float RadiusMeters,
    float HalfThicknessMeters,
    float Height,
    float TroughDepth,
    float Strength,
    float Phase,
    float SeedFraction,
    float Steepness,
    float SpeedMps,
    float FoamIntensity,
    float SprayIntensity,
    float ImpactBoilStrength,
    float ImpactCraterDepth,
    float WaveBoost,
    float HazardSeverity,
    float AudioRangeMeters)
{
    public const float MaxWaveBoost = 1.5f;

    public void Validate()
    {
        Require(float.IsFinite(ChartX), nameof(ChartX));
        Require(float.IsFinite(ChartZ), nameof(ChartZ));
        Require(float.IsFinite(RadiusMeters) && RadiusMeters >= 0f, nameof(RadiusMeters));
        Require(float.IsFinite(HalfThicknessMeters) && HalfThicknessMeters > 0f, nameof(HalfThicknessMeters));
        Require(float.IsFinite(Height) && Height >= 0f, nameof(Height));
        Require(float.IsFinite(TroughDepth) && TroughDepth >= 0f, nameof(TroughDepth));
        Require(Strength is >= 0f and <= 1f, nameof(Strength));
        Require(float.IsFinite(Phase), nameof(Phase));
        Require(SeedFraction is >= 0f and < 1f, nameof(SeedFraction));
        Require(Steepness is >= 0f and <= 1f, nameof(Steepness));
        Require(float.IsFinite(SpeedMps) && SpeedMps >= 0f, nameof(SpeedMps));
        Require(FoamIntensity is >= 0f and <= 4f, nameof(FoamIntensity));
        Require(SprayIntensity is >= 0f and <= 4f, nameof(SprayIntensity));
        Require(ImpactBoilStrength is >= 0f and <= 1f, nameof(ImpactBoilStrength));
        Require(ImpactCraterDepth is >= 0f and <= 10f, nameof(ImpactCraterDepth));
        Require(WaveBoost is >= 0f and <= MaxWaveBoost, nameof(WaveBoost));
        Require(HazardSeverity is >= 0f and <= 3f, nameof(HazardSeverity));
        Require(float.IsFinite(AudioRangeMeters) && AudioRangeMeters >= 0f, nameof(AudioRangeMeters));
    }

    private static void Require(bool valid, string name)
    {
        if (!valid) throw new ArgumentOutOfRangeException(name);
    }
}

public readonly record struct RingWaveSurfaceSample(float Height, float GradientX, float GradientZ, float AmbientWaveGain, float CrestFactor);

public readonly record struct RingWaveFlowSample(
    float VelocityX, float VelocityZ, float CrestFactor, float FrontFaceFactor, float BackSlopeFactor,
    float OutwardDirX, float OutwardDirZ, float HazardSeverity, ulong DominantId);
