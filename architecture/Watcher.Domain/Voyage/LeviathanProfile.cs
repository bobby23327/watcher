using System;
using System.Numerics;

namespace Watcher.Domain.Voyage;

public enum LeviathanActionKind
{
    PatrolSubmerged,
    BreachSlam,
    TailSlap,
    BubbleNetVortex,
    SurfaceSurge,
    UnderHullStalk,
    RetreatDive,
}

public enum LeviathanBreachPhase
{
    None,
    PreBreachBoil,
    AirborneArc,
    Splashdown,
    SubmergeRecovery,
}

public enum LeviathanEventKind
{
    Awakened,
    PreBreachBoil,
    BreachErupt,
    SplashdownImpact,
    TailSlapTelegraph,
    TailSlapImpact,
    BubbleNetStart,
    VortexFormed,
    SurgeBlowMist,
    SurgeBoatImpact,
    DeterredByLight,
    DeterredByHorn,
    DistantVocalCall,
}

public readonly record struct LeviathanProgressionInput(
    bool BeaconLit,
    int CoresCollected,
    bool IsRaceHome,
    bool IsFreeRoam,
    float ActiveMinutesSinceLit,
    float StormWeight,
    int? DebugForcedCount = null,
    float? DebugEscalationOverride = null)
{
    internal void Validate()
    {
        LeviathanSettings.Require(CoresCollected is >= 0 and <= 3, nameof(CoresCollected));
        LeviathanSettings.Require(float.IsFinite(ActiveMinutesSinceLit) && ActiveMinutesSinceLit >= 0f,
            nameof(ActiveMinutesSinceLit));
        LeviathanSettings.Require(StormWeight is >= 0f and <= 1f, nameof(StormWeight));
        LeviathanSettings.Require(DebugForcedCount is null or (>= 1 and <= LeviathanSettings.HardBeastLimit),
            nameof(DebugForcedCount));
        LeviathanSettings.Require(DebugEscalationOverride is null or (>= 0f and <= 1f), nameof(DebugEscalationOverride));
    }
}

public readonly record struct LeviathanEscalationState(
    bool Unlocked,
    float Escalation01,
    int TargetBeastCount,
    float BreachIntervalMinSeconds,
    float BreachIntervalMaxSeconds,
    float GlobalMinBreachGapSeconds,
    float Aggression01);

public static class LeviathanEscalationEvaluator
{
    public static LeviathanEscalationState Evaluate(in LeviathanSettings settings, in LeviathanProgressionInput input)
    {
        settings.Validate();
        return EvaluateValidated(in settings, in input);
    }

    internal static LeviathanEscalationState EvaluateValidated(
        in LeviathanSettings settings, in LeviathanProgressionInput input)
    {
        input.Validate();
        bool unlocked = settings.Enabled && input.BeaconLit;
        float progress = unlocked ? input.DebugEscalationOverride ?? Progress(in settings, in input) : 0f;
        float frequency = LeviathanKinematics.Smooth01(progress);
        int count = unlocked ? input.DebugForcedCount ?? TargetCount(in settings, in input) : 0;
        return new(unlocked, progress, count,
            LeviathanKinematics.Lerp(settings.EarlyBreachIntervalSeconds.Min, settings.LateBreachIntervalSeconds.Min, frequency),
            LeviathanKinematics.Lerp(settings.EarlyBreachIntervalSeconds.Max, settings.LateBreachIntervalSeconds.Max, frequency),
            LeviathanKinematics.Lerp(settings.EarlyGlobalBreachGapSeconds, settings.LateGlobalBreachGapSeconds, frequency),
            unlocked ? 0.25f + 0.60f * progress + 0.15f * input.StormWeight : 0f);
    }

    private static int TargetCount(in LeviathanSettings settings, in LeviathanProgressionInput input)
    {
        int cores = CampaignCores(in input);
        if (IsCampaignRaceHome(in input) || cores >= 2 || input.ActiveMinutesSinceLit >= settings.EscalationPeakMinutes)
            return LeviathanSettings.HardBeastLimit;
        return cores >= 1 || input.ActiveMinutesSinceLit >= settings.EscalationMidMinutes ? 2 : 1;
    }

    private static float Progress(in LeviathanSettings settings, in LeviathanProgressionInput input) =>
        IsCampaignRaceHome(in input) ? 1f : Math.Clamp(MathF.Max(CampaignCores(in input) / 3f,
            input.ActiveMinutesSinceLit / settings.EscalationPeakMinutes), 0f, 1f);

    private static int CampaignCores(in LeviathanProgressionInput input) => input.IsFreeRoam ? 0 : input.CoresCollected;

    private static bool IsCampaignRaceHome(in LeviathanProgressionInput input) => !input.IsFreeRoam && input.IsRaceHome;
}

public readonly record struct LeviathanSettings
{
    public const int HardBeastLimit = 3;
    public const float MinBreachCooldownFloorSeconds = 9f;
    public const float MinGlobalBreachGapFloorSeconds = 5f;
    public const float SplashdownInitialRadiusMeters = 14f;
    public const float FalseBottomRadiusMeters = 18f;
    public const float MinFalseBottomDepthMeters = 4.8f;
    public const float MaxFalseBottomDepthMeters = 9.5f;

    public bool Enabled { get; init; } = true;
    public bool TriggerInauguralBreachOnLight { get; init; } = true;
    public FloatRange EarlyBreachIntervalSeconds { get; init; } = new(16f, 26f);
    public FloatRange LateBreachIntervalSeconds { get; init; } = new(MinBreachCooldownFloorSeconds, 14f);
    public float EarlyGlobalBreachGapSeconds { get; init; } = 9.5f;
    public float LateGlobalBreachGapSeconds { get; init; } = MinGlobalBreachGapFloorSeconds;
    public float EscalationMidMinutes { get; init; } = 2f;
    public float EscalationPeakMinutes { get; init; } = 5f;
    public float MinWaterDepthMeters { get; init; } = 14f;
    public FloatRange EncounterDistanceMeters { get; init; } = new(65f, 240f);
    public FloatRange InauguralDistanceMeters { get; init; } = new(290f, 350f);
    public float DespawnDistanceMeters { get; init; } = 780f;
    public float SpawnSeparationMeters { get; init; } = 58f;
    public FloatRange BodyLengthMeters { get; init; } = new(34f, 42f);
    public float PatrolDepthMeters { get; init; } = 10.5f;
    public float PatrolSpeedMps { get; init; } = 7.2f;
    public float GravityMpsSquared { get; init; } = 10.6f;
    public float BreachLaunchDepthMeters { get; init; } = 3f;
    public FloatRange BreachVerticalSpeedMps { get; init; } = new(19.6f, 22.5f);
    public FloatRange BreachHorizontalSpeedMps { get; init; } = new(9f, 13f);
    public FloatRange BreachRollDegrees { get; init; } = new(18f, 42f);
    public FloatRange PreBreachBoilSeconds { get; init; } = new(2.2f, 2.6f);
    public float SubmergeRecoverySeconds { get; init; } = 2.4f;
    public FloatRange SplashdownWaveHeightMeters { get; init; } = new(4.4f, 6.8f);
    public FloatRange SplashdownWaveSpeedMps { get; init; } = new(13f, 17f);
    public FloatRange SplashdownWaveHalfThicknessMeters { get; init; } = new(9f, 13f);
    public FloatRange SplashdownPlumeHeightMeters { get; init; } = new(20f, 26f);
    public float TailSlapWindupSeconds { get; init; } = 1.7f;
    public FloatRange BubbleNetRadiusMeters { get; init; } = new(38f, 48f);
    public float BubbleNetOrbitSeconds { get; init; } = 3.2f;
    public float BubbleNetSpeedMps { get; init; } = 21f;
    public float BubbleNetBreachComboChance { get; init; } = 0.55f;
    public float SurfaceSurgeSpeedMps { get; init; } = 16f;
    public float UnderHullStalkSeconds { get; init; } = 5f;
    public FloatRange StalkBackDepthMeters { get; init; } = new(5.2f, 7.8f);
    public float SearchlightExposureSeconds { get; init; } = 1.35f;
    public float SearchlightRangeMeters { get; init; } = 65f;
    public float SearchlightHalfAngleDegrees { get; init; } = 26f;
    public float MinSearchlightIrradiance01 { get; init; } = 0.55f;
    public float LightResistanceSeconds { get; init; } = 22f;
    public float HornRangeMeters { get; init; } = 62f;
    public float HornResistanceSeconds { get; init; } = 24f;
    public FloatRange DistantCallIntervalSeconds { get; init; } = new(7f, 15f);

    public LeviathanSettings() { }

    public static LeviathanSettings Default { get; } = new();

    public void Validate()
    {
        ValidateSchedule();
        ValidateWater();
        ValidateBreach();
        ValidateWave();
        ValidateAttacks();
        ValidateDeterrents();
    }

    private void ValidateSchedule()
    {
        EarlyBreachIntervalSeconds.Validate(nameof(EarlyBreachIntervalSeconds), MinBreachCooldownFloorSeconds, 300f);
        LateBreachIntervalSeconds.Validate(nameof(LateBreachIntervalSeconds), MinBreachCooldownFloorSeconds, 300f);
        Require(LateBreachIntervalSeconds.Min <= EarlyBreachIntervalSeconds.Min
            && LateBreachIntervalSeconds.Max <= EarlyBreachIntervalSeconds.Max, nameof(LateBreachIntervalSeconds));
        Require(EarlyGlobalBreachGapSeconds is >= MinGlobalBreachGapFloorSeconds and <= 120f, nameof(EarlyGlobalBreachGapSeconds));
        Require(LateGlobalBreachGapSeconds >= MinGlobalBreachGapFloorSeconds
            && LateGlobalBreachGapSeconds <= EarlyGlobalBreachGapSeconds, nameof(LateGlobalBreachGapSeconds));
        Require(EscalationMidMinutes is >= 1f and <= 60f, nameof(EscalationMidMinutes));
        Require(EscalationPeakMinutes > EscalationMidMinutes && EscalationPeakMinutes <= 120f, nameof(EscalationPeakMinutes));
        DistantCallIntervalSeconds.Validate(nameof(DistantCallIntervalSeconds), 5f, 300f);
    }

    private void ValidateWater()
    {
        BodyLengthMeters.Validate(nameof(BodyLengthMeters), 34f, 42f);
        Require(MinWaterDepthMeters is >= 14f and <= 1000f, nameof(MinWaterDepthMeters));
        Require(PatrolDepthMeters >= MaxFalseBottomDepthMeters && PatrolDepthMeters <= MinWaterDepthMeters - 3f,
            nameof(PatrolDepthMeters));
        Require(PatrolSpeedMps is >= 1f and <= 14f, nameof(PatrolSpeedMps));
        EncounterDistanceMeters.Validate(nameof(EncounterDistanceMeters), 30f, 500f);
        InauguralDistanceMeters.Validate(nameof(InauguralDistanceMeters), EncounterDistanceMeters.Max, 1500f);
        Require(DespawnDistanceMeters > InauguralDistanceMeters.Max && DespawnDistanceMeters <= 3000f,
            nameof(DespawnDistanceMeters));
        Require(SpawnSeparationMeters is >= 20f and <= 200f, nameof(SpawnSeparationMeters));
    }

    private void ValidateBreach()
    {
        Require(GravityMpsSquared is >= 8f and <= 15f, nameof(GravityMpsSquared));
        Require(BreachLaunchDepthMeters >= 0.5f && BreachLaunchDepthMeters < PatrolDepthMeters, nameof(BreachLaunchDepthMeters));
        BreachVerticalSpeedMps.Validate(nameof(BreachVerticalSpeedMps), 15f, 30f);
        float minPeak = BreachVerticalSpeedMps.Min * BreachVerticalSpeedMps.Min / (2f * GravityMpsSquared)
            - BreachLaunchDepthMeters;
        Require(minPeak > 0f, nameof(BreachVerticalSpeedMps));
        BreachHorizontalSpeedMps.Validate(nameof(BreachHorizontalSpeedMps), 4f, 16f);
        BreachRollDegrees.Validate(nameof(BreachRollDegrees), 0f, 60f);
        PreBreachBoilSeconds.Validate(nameof(PreBreachBoilSeconds), 1f, 8f);
        Require(SubmergeRecoverySeconds is >= 0.5f and <= 8f, nameof(SubmergeRecoverySeconds));
    }

    private void ValidateWave()
    {
        SplashdownWaveHeightMeters.Validate(nameof(SplashdownWaveHeightMeters), 0.5f, 10f);
        SplashdownWaveSpeedMps.Validate(nameof(SplashdownWaveSpeedMps), 4f, 26f);
        SplashdownWaveHalfThicknessMeters.Validate(nameof(SplashdownWaveHalfThicknessMeters), 2f, 32f);
        SplashdownPlumeHeightMeters.Validate(nameof(SplashdownPlumeHeightMeters), 1f, 40f);
    }

    private void ValidateAttacks()
    {
        Require(TailSlapWindupSeconds is >= 0.5f and <= 6f, nameof(TailSlapWindupSeconds));
        BubbleNetRadiusMeters.Validate(nameof(BubbleNetRadiusMeters), 24f, 68f);
        Require(BubbleNetOrbitSeconds is >= 1f and <= 8f, nameof(BubbleNetOrbitSeconds));
        Require(BubbleNetSpeedMps is >= 5f and <= 30f, nameof(BubbleNetSpeedMps));
        Require(BubbleNetBreachComboChance is >= 0f and <= 1f, nameof(BubbleNetBreachComboChance));
        Require(SurfaceSurgeSpeedMps is >= 8f and <= 23f, nameof(SurfaceSurgeSpeedMps));
        Require(UnderHullStalkSeconds is >= 1f and <= 12f, nameof(UnderHullStalkSeconds));
        StalkBackDepthMeters.Validate(nameof(StalkBackDepthMeters), MinFalseBottomDepthMeters, MaxFalseBottomDepthMeters);
    }

    private void ValidateDeterrents()
    {
        Require(SearchlightExposureSeconds is >= 1.35f and <= 8f, nameof(SearchlightExposureSeconds));
        Require(SearchlightRangeMeters is >= 20f and <= 300f, nameof(SearchlightRangeMeters));
        Require(SearchlightHalfAngleDegrees is >= 1f and <= 45f, nameof(SearchlightHalfAngleDegrees));
        Require(MinSearchlightIrradiance01 is > 0f and <= 1f, nameof(MinSearchlightIrradiance01));
        Require(LightResistanceSeconds is >= 1f and <= 120f, nameof(LightResistanceSeconds));
        Require(HornRangeMeters is >= 10f and <= 160f, nameof(HornRangeMeters));
        Require(HornResistanceSeconds is >= 1f and <= 120f, nameof(HornResistanceSeconds));
    }

    internal static void Require(bool valid, string name)
    {
        if (!valid) throw new ArgumentOutOfRangeException(name);
    }
}

public interface ILeviathanWorldQuery
{
    /// <summary>Checks chart bounds and clearance from shoals, islands, obstacles and berths.</summary>
    bool IsWaterSafe(float chartX, float chartZ, float minDepthMeters);

    /// <summary>Returns finite depth below the local waterline, in metres.</summary>
    float SampleWaterDepth(float chartX, float chartZ);

    /// <summary>Returns the world height of the still-water line used by the Leviathan pose.</summary>
    float SampleMeanSurfaceLevel(float chartX, float chartZ) => 0f;

    /// <summary>Uses radians measured from chart +X towards chart +Z.</summary>
    bool TryPickDeepSite(float anchorX, float anchorZ, float minDist, float maxDist, float minDepth,
        float preferredBearingRad, out float outX, out float outZ);
}

/// <summary>The spotlight origin uses chart X/Z and world Y, with its full forward direction.</summary>
public readonly record struct LeviathanSearchlightBeam(Vector3 Origin, Vector3 Forward, float RangeMeters, float HalfAngleDegrees)
{
    internal void Validate()
    {
        LeviathanSettings.Require(IsFinite(Origin), nameof(Origin));
        LeviathanSettings.Require(IsFinite(Forward) && Forward.LengthSquared() is > 0f and < float.PositiveInfinity,
            nameof(Forward));
        LeviathanSettings.Require(float.IsFinite(RangeMeters) && RangeMeters > 0f, nameof(RangeMeters));
        LeviathanSettings.Require(HalfAngleDegrees is > 0f and <= 90f, nameof(HalfAngleDegrees));
    }

    private static bool IsFinite(Vector3 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && float.IsFinite(value.Z);
}

public readonly record struct LeviathanStepInput(
    float DeltaSeconds,
    float EnvDeltaSeconds,
    float BoatChartX,
    float BoatChartZ,
    float BoatHeadingX,
    float BoatHeadingZ,
    float BoatSpeedMps,
    float EngineNoise01,
    bool BoatUnderway,
    float ObserverChartX,
    float ObserverChartZ,
    bool DeadCalm,
    float SearchlightOriginX,
    float SearchlightOriginZ,
    float SearchlightDirX,
    float SearchlightDirZ,
    bool SearchlightPowered,
    LeviathanProgressionInput Progression,
    float? SearchlightIrradiance01 = null)
{
    public LeviathanSearchlightBeam? SearchlightBeam { get; init; }

    internal void Validate()
    {
        LeviathanSettings.Require(float.IsFinite(DeltaSeconds) && DeltaSeconds >= 0f, nameof(DeltaSeconds));
        LeviathanSettings.Require(float.IsFinite(EnvDeltaSeconds) && EnvDeltaSeconds >= 0f, nameof(EnvDeltaSeconds));
        LeviathanKinematics.RequireFinite(new(BoatChartX, BoatChartZ), nameof(BoatChartX));
        LeviathanKinematics.RequireFinite(new(BoatHeadingX, BoatHeadingZ), nameof(BoatHeadingX));
        LeviathanKinematics.RequireFinite(new(ObserverChartX, ObserverChartZ), nameof(ObserverChartX));
        LeviathanKinematics.RequireFinite(new(SearchlightOriginX, SearchlightOriginZ), nameof(SearchlightOriginX));
        LeviathanKinematics.RequireFinite(new(SearchlightDirX, SearchlightDirZ), nameof(SearchlightDirX));
        LeviathanSettings.Require(float.IsFinite(BoatSpeedMps) && BoatSpeedMps >= 0f, nameof(BoatSpeedMps));
        LeviathanSettings.Require(EngineNoise01 is >= 0f and <= 1f, nameof(EngineNoise01));
        LeviathanSettings.Require(SearchlightIrradiance01 is null or (>= 0f and <= 1f), nameof(SearchlightIrradiance01));
        SearchlightBeam?.Validate();
        LeviathanSettings.Require(!SearchlightPowered || SearchlightIrradiance01.HasValue || SearchlightBeam.HasValue
            || new Vector2(SearchlightDirX, SearchlightDirZ) != Vector2.Zero, nameof(SearchlightDirX));
    }
}

public readonly record struct LeviathanEvent(
    ulong BeastId,
    LeviathanEventKind Kind,
    float ChartX,
    float ChartZ,
    float DirX,
    float DirZ,
    float Intensity,
    float WaveHeightMeters,
    float WaveSpeedMps,
    float WaveHalfThicknessMeters,
    float SplashHeightMeters,
    float SeedFraction,
    float RadiusMeters = 0f,
    float ImpactEnergyJoules = 0f,
    float SplashIntensity = 0f,
    bool IsInaugural = false,
    double SimulationTimeSeconds = 0d);

/// <summary>Chart coordinates and centre height in metres, relative to the still-water line.</summary>
public readonly record struct LeviathanAgentView(
    ulong BeastId,
    float ChartX,
    float ChartZ,
    float HeightMeters,
    float DirX,
    float DirZ,
    float PitchRadians,
    float RollRadians,
    float SpineArch,
    float LateralBend,
    float FlukePhase,
    float FlukeAmplitude,
    float VelocityX,
    float VelocityY,
    float VelocityZ,
    bool IsSubmerged,
    bool IsAirborne,
    LeviathanActionKind Action,
    LeviathanBreachPhase BreachPhase,
    float ActionProgress,
    float BodyLengthMeters,
    bool IsVisible)
{
    public float YawRadians => MathF.Atan2(-DirX, -DirZ);
}
