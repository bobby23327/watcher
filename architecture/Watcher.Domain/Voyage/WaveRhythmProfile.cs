using System;

namespace Watcher.Domain.Voyage;

public readonly record struct WaveRhythmSettings(
    bool Enabled,
    float HeadClimbSlopeThreshold,
    float HeadClimbFullSlope,
    float HeadOnAlignmentStart,
    float HeadOnAlignmentFull,
    float HeadOnThrottleThreshold,
    float HeadSlamDragMetersPerSecondSquared,
    float ObliqueCutMinAlignment,
    float ObliqueCutPeakAlignment,
    float ObliqueCutMaxAlignment,
    float ObliqueDragReliefFraction,
    float ObliqueStabilityAssist,
    float SurfSlopeThreshold,
    float SurfFullSlope,
    float SurfMinSpeedMetersPerSecond,
    float SurfMinThrottle,
    float SurfAccelerationMetersPerSecondSquared,
    float SurfDragReductionFraction,
    float MaxSurfSpeedMetersPerSecond,
    float SurfChargeRatePerSecond,
    float SurfDecayRatePerSecond,
    float RogueBackSurfBonus,
    float BeamSlopeThreshold,
    float BeamFullSlope,
    float BeamRollTorqueScale,
    float BeamYawTorqueScale,
    float MaxSafeRollDegrees,
    float MaxSurfFovDegrees)
{
    public static WaveRhythmSettings Default { get; } = new(
        Enabled: true,
        HeadClimbSlopeThreshold: 0.085f,
        HeadClimbFullSlope: 0.30f,
        HeadOnAlignmentStart: 0.74f,
        HeadOnAlignmentFull: 0.96f,
        HeadOnThrottleThreshold: 0.56f,
        HeadSlamDragMetersPerSecondSquared: 2.35f,
        ObliqueCutMinAlignment: 0.34f,
        ObliqueCutPeakAlignment: 0.66f,
        ObliqueCutMaxAlignment: 0.92f,
        ObliqueDragReliefFraction: 0.62f,
        ObliqueStabilityAssist: 0.30f,
        SurfSlopeThreshold: 0.060f,
        SurfFullSlope: 0.26f,
        SurfMinSpeedMetersPerSecond: 3.4f,
        SurfMinThrottle: 0.28f,
        SurfAccelerationMetersPerSecondSquared: 1.55f,
        SurfDragReductionFraction: 0.28f,
        MaxSurfSpeedMetersPerSecond: 16.2f,
        SurfChargeRatePerSecond: 2.25f,
        SurfDecayRatePerSecond: 0.58f,
        RogueBackSurfBonus: 0.55f,
        BeamSlopeThreshold: 0.11f,
        BeamFullSlope: 0.34f,
        BeamRollTorqueScale: 1.85f,
        BeamYawTorqueScale: 0.78f,
        MaxSafeRollDegrees: 30f,
        MaxSurfFovDegrees: 3.6f);

    public void Validate()
    {
        Require(HeadClimbSlopeThreshold is >= 0.01f and < 0.8f, nameof(HeadClimbSlopeThreshold));
        Require(HeadClimbFullSlope > HeadClimbSlopeThreshold && HeadClimbFullSlope <= 1.5f, nameof(HeadClimbFullSlope));
        Require(HeadOnAlignmentStart is >= 0.3f and < 0.99f, nameof(HeadOnAlignmentStart));
        Require(HeadOnAlignmentFull > HeadOnAlignmentStart && HeadOnAlignmentFull <= 1f, nameof(HeadOnAlignmentFull));
        Require(HeadOnThrottleThreshold is >= 0f and <= 1f, nameof(HeadOnThrottleThreshold));
        Require(HeadSlamDragMetersPerSecondSquared is >= 0f and <= 12f, nameof(HeadSlamDragMetersPerSecondSquared));
        Require(ObliqueCutMinAlignment is >= 0f and < 0.95f, nameof(ObliqueCutMinAlignment));
        Require(ObliqueCutPeakAlignment > ObliqueCutMinAlignment && ObliqueCutPeakAlignment < ObliqueCutMaxAlignment, nameof(ObliqueCutPeakAlignment));
        Require(ObliqueCutMaxAlignment <= 1f, nameof(ObliqueCutMaxAlignment));
        Require(ObliqueDragReliefFraction is >= 0f and <= 0.95f, nameof(ObliqueDragReliefFraction));
        Require(ObliqueStabilityAssist is >= 0f and <= 1f, nameof(ObliqueStabilityAssist));
        Require(SurfSlopeThreshold is >= 0.01f and < 0.8f, nameof(SurfSlopeThreshold));
        Require(SurfFullSlope > SurfSlopeThreshold && SurfFullSlope <= 1.5f, nameof(SurfFullSlope));
        Require(SurfMinSpeedMetersPerSecond is >= 0f and <= 12f, nameof(SurfMinSpeedMetersPerSecond));
        Require(SurfMinThrottle is >= 0f and <= 1f, nameof(SurfMinThrottle));
        Require(SurfAccelerationMetersPerSecondSquared is >= 0f and <= 8f, nameof(SurfAccelerationMetersPerSecondSquared));
        Require(SurfDragReductionFraction is >= 0f and <= 0.7f, nameof(SurfDragReductionFraction));
        Require(MaxSurfSpeedMetersPerSecond is >= 12f and <= 24f, nameof(MaxSurfSpeedMetersPerSecond));
        Require(SurfChargeRatePerSecond is > 0f and <= 20f, nameof(SurfChargeRatePerSecond));
        Require(SurfDecayRatePerSecond is > 0f and <= 10f, nameof(SurfDecayRatePerSecond));
        Require(RogueBackSurfBonus is >= 0f and <= 2f, nameof(RogueBackSurfBonus));
        Require(BeamSlopeThreshold is >= 0.02f and < 1f, nameof(BeamSlopeThreshold));
        Require(BeamFullSlope > BeamSlopeThreshold && BeamFullSlope <= 1.5f, nameof(BeamFullSlope));
        Require(BeamRollTorqueScale is >= 0f and <= 8f, nameof(BeamRollTorqueScale));
        Require(BeamYawTorqueScale is >= 0f and <= 6f, nameof(BeamYawTorqueScale));
        Require(MaxSafeRollDegrees is >= 10f and <= 45f, nameof(MaxSafeRollDegrees));
        Require(MaxSurfFovDegrees is >= 0f and <= 10f, nameof(MaxSurfFovDegrees));
    }

    private static void Require(bool valid, string name)
    {
        if (!valid) throw new ArgumentOutOfRangeException(name);
    }
}

public enum WaveRhythmPhase
{
    Neutral = 0,
    HeadSlam = 1,
    QuarteringCut = 2,
    Surfing = 3,
    BeamBroach = 4,
}

public readonly record struct WaveRhythmInput(
    float DeltaSeconds,
    float AheadSpeedMps,
    float Throttle,
    float PropellerGrip,
    float BowWaveLoad,
    float ForwardWaterSlope,
    float SideWaterSlope,
    float HullRollRadians,
    float RogueBackSlopeFactor,
    float RogueCrestFactor,
    float RogueBroadsideAlignment);

public readonly record struct WaveRhythmOutput(
    WaveRhythmPhase Phase,
    float ForwardAccelerationMps2,
    float DragReliefFraction,
    float RollTorqueNormalized,
    float YawTorqueNormalized,
    float SurfMomentum01,
    float QuarteringCut01,
    float HeadSlamPenalty01,
    float BeamBroach01,
    float RecommendedFovOffsetDeg,
    float SprayBoost01,
    float HelmKick01);
