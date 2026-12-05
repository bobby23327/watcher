#nullable enable
using System;

internal sealed partial class EvacuationSelfTalk
{
    internal const float NightSunElevation = -0.02f;
    internal const float DuskSunElevation = 0.05f;
    internal const float StormHelmSunElevation = 0.08f;
    internal const float DimCloudWallCover = 0.55f;
    internal const float DarkCloudWallCover = 0.72f;
    internal const float PitchDarkCloudWallCover = 0.85f;
    internal const float UnpoweredGridThreshold = 0.1f;

    internal const float BilgeCriticalLiters = 55f;
    internal const float DoorStrainWindSpeed = 8.0f;
    internal const float BlindingWindMetersPerSecond = 14.0f;
    internal const float HeavyRainRate = 12.0f;
    internal const float StormHelmRainRate = 8.0f;
    internal const float WetOutsideRainRate = 4.0f;
    internal const float WindyOutsideSpeed = 7.5f;

    internal const string KeyLightFading = "KEEPER_REMARK_LIGHT_NORMAL_01";
    internal const string KeyLightFootingClearer = "KEEPER_REMARK_LIGHT_NORMAL_02";
    internal const string KeyLightPitchHand = "KEEPER_REMARK_LIGHT_TENSE_01";
    internal const string KeyLightPitchBlack = "KEEPER_REMARK_LIGHT_TENSE_02";

    internal const string KeyExertionClimbCalm = "KEEPER_REMARK_EXERTION_NORMAL_01";
    internal const string KeyExertionBoxOpened = "KEEPER_REMARK_EXERTION_NORMAL_02";
    internal const string KeyExertionClimbTense = "KEEPER_REMARK_EXERTION_TENSE_01";
    internal const string KeyExertionDoorJam = "KEEPER_REMARK_EXERTION_TENSE_02";

    internal const string KeyAnchorDown = "KEEPER_REMARK_ANCHOR_NORMAL_01";
    internal const string KeyAnchorDepart = "KEEPER_REMARK_ANCHOR_NORMAL_02";
    internal const string KeyAnchorWindStrong = "KEEPER_REMARK_ANCHOR_TENSE_01";
    internal const string KeyAnchorHaulQuick = "KEEPER_REMARK_ANCHOR_TENSE_02";

    internal const string KeyEngineTemperamental = "KEEPER_REMARK_ENGINE_NORMAL_01";
    internal const string KeyEngineSteady = "KEEPER_REMARK_ENGINE_NORMAL_02";
    internal const string KeyEngineDontDie = "KEEPER_REMARK_ENGINE_TENSE_01";
    internal const string KeyEnginePushThrough = "KEEPER_REMARK_ENGINE_TENSE_02";

    internal const string KeyBilgeShouldPump = "KEEPER_REMARK_BILGE_NORMAL_01";
    internal const string KeyBilgePumpRunning = "KEEPER_REMARK_BILGE_NORMAL_02";
    internal const string KeyBilgeTooFast = "KEEPER_REMARK_BILGE_TENSE_01";
    internal const string KeyBilgeGoingDown = "KEEPER_REMARK_BILGE_TENSE_02";

    internal const string KeyShallowGetting = "KEEPER_REMARK_SHALLOW_NORMAL_01";
    internal const string KeyShallowSandReef = "KEEPER_REMARK_SHALLOW_NORMAL_02";
    internal const string KeyShallowScraping = "KEEPER_REMARK_SHALLOW_TENSE_01";
    internal const string KeyShallowTooShallow = "KEEPER_REMARK_SHALLOW_TENSE_02";

    internal const string KeyWeatherWindShift = "KEEPER_REMARK_WEATHER_NORMAL_01";
    internal const string KeyWeatherSkyLow = "KEEPER_REMARK_WEATHER_NORMAL_02";
    internal const string KeyWeatherRainBlur = "KEEPER_REMARK_WEATHER_TENSE_01";
    internal const string KeyWeatherWindBlind = "KEEPER_REMARK_WEATHER_TENSE_02";

    internal const string KeyShelterWarmer = "KEEPER_REMARK_SHELTER_NORMAL_01";
    internal const string KeyShelterWetCold = "KEEPER_REMARK_SHELTER_NORMAL_02";
    internal const string KeyShelterWindDoor = "KEEPER_REMARK_SHELTER_TENSE_01";
    internal const string KeyShelterCatchBreath = "KEEPER_REMARK_SHELTER_TENSE_02";

    internal const string KeyWaterFreezing = "KEEPER_REMARK_WATER_NORMAL_01";
    internal const string KeyWaterDryRocks = "KEEPER_REMARK_WATER_NORMAL_02";
    internal const string KeyWaterPlungeCold = "KEEPER_REMARK_WATER_TENSE_01";
    internal const string KeyWaterStiff = "KEEPER_REMARK_WATER_TENSE_02";

    internal const string KeyInjuryAnkle = "KEEPER_REMARK_INJURY_LIGHT_01";
    internal const string KeyInjuryCanWalk = "KEEPER_REMARK_INJURY_LIGHT_02";
    internal const string KeyInjuryHoldOn = "KEEPER_REMARK_INJURY_HEAVY_01";
    internal const string KeyInjuryCanDo = "KEEPER_REMARK_INJURY_HEAVY_02";

    internal const string KeyDutyBackToWork = "KEEPER_REMARK_DUTY_NORMAL_03";
    internal const string KeyDutySteadyHands = "KEEPER_REMARK_DUTY_TENSE_02";

    private static readonly string[] DarknessPitchKeys = [KeyLightPitchHand, KeyLightPitchBlack];
    private static readonly string[] DarknessFadingKeys = [KeyLightFading];
    private static readonly string[] EngineStartCalmKeys = [KeyEngineTemperamental, KeyEngineSteady];
    private static readonly string[] EngineStartTenseKeys = [KeyEnginePushThrough];
    private static readonly string[] BilgeCriticalKeys = [KeyBilgeTooFast, KeyBilgeGoingDown];
    private static readonly string[] BilgePumpRunningKeys = [KeyBilgePumpRunning];
    private static readonly string[] BilgeNeedPumpKeys = [KeyBilgeShouldPump];
    private static readonly string[] ShallowWarnKeys = [KeyShallowGetting, KeyShallowSandReef];
    private static readonly string[] ShallowTooShallowKeys = [KeyShallowTooShallow];
    private static readonly string[] WeatherCalmKeys = [KeyWeatherWindShift, KeyWeatherSkyLow];
    private static readonly string[] WeatherRainBlurKeys = [KeyWeatherRainBlur];
    private static readonly string[] WeatherWindBlindKeys = [KeyWeatherWindBlind];
    private static readonly string[] ShelterWarmAndWetKeys = [KeyShelterWarmer, KeyShelterWetCold];
    private static readonly string[] ShelterWarmOnlyKeys = [KeyShelterWarmer];
    private static readonly string[] ShelterWindDoorKeys = [KeyShelterWindDoor];
    private static readonly string[] ShelterCatchBreathKeys = [KeyShelterCatchBreath];
    private static readonly string[] WaterWadeKeys = [KeyWaterFreezing, KeyWaterDryRocks];
    private static readonly string[] InjuryLightOnFootKeys = [KeyInjuryAnkle, KeyInjuryCanWalk];
    private static readonly string[] InjuryHeavyKeys = [KeyInjuryHoldOn, KeyInjuryCanDo];

    internal readonly record struct LightEnvironment(
        float SunElevation,
        float CloudWallCover,
        bool CloudWallActive,
        bool Sheltered,
        float TowerBasePower,
        bool BeaconPowered,
        EvacuationPhase Phase)
    {
        internal bool IsNight => SunElevation < NightSunElevation;
        internal bool IsDarkSky => IsNight || (CloudWallActive && CloudWallCover >= DarkCloudWallCover);

        // Unlit interiors stay daylight-lit through windows during clear afternoon (Act 1);
        // they only read as dark during blackout, twilight/night, or heavy storm wall cover.
        internal bool IsDarkIndoors => Sheltered && TowerBasePower < UnpoweredGridThreshold && !BeaconPowered &&
            (Phase == EvacuationPhase.BlackoutBypass || SunElevation < DuskSunElevation ||
             (CloudWallActive && CloudWallCover >= DimCloudWallCover));

        internal bool IsDark => IsDarkSky || IsDarkIndoors;

        internal bool IsPitchDark => IsDarkIndoors ||
            (IsNight && (!Sheltered || TowerBasePower < UnpoweredGridThreshold)) ||
            (CloudWallActive && CloudWallCover >= PitchDarkCloudWallCover);
    }

    internal static string? SelectLanternLitKey(LightEnvironment light, bool piloting) =>
        !piloting && light.IsDark ? KeyLightFootingClearer : null;

    internal static ReadOnlySpan<string> SelectDarknessOnsetKeys(
        LightEnvironment light, bool lanternLit, bool searchlightPowered, bool piloting, bool tense)
    {
        if (!light.IsDark || lanternLit || (piloting && searchlightPowered)) return ReadOnlySpan<string>.Empty;
        if (light.IsDarkIndoors || (light.IsPitchDark && tense)) return DarknessPitchKeys;
        return DarknessFadingKeys;
    }

    internal static bool IsDarkForBlackoutLantern(LightEnvironment light) => light.IsDark;

    internal static bool ShouldSuggestStormHelmGear(float sunElevation, float rainRate) =>
        sunElevation < StormHelmSunElevation || rainRate >= StormHelmRainRate;

    internal static string SelectClimbKey(bool tense) =>
        tense ? KeyExertionClimbTense : KeyExertionClimbCalm;

    internal static string? SelectDoorPushKey(bool tense, float windSpeed) =>
        tense || windSpeed >= DoorStrainWindSpeed ? KeyExertionDoorJam : null;

    internal static string SelectRustedBoxKey() => KeyExertionBoxOpened;

    internal static string SelectAnchorKey(bool lowered, bool tense, float windSpeed)
    {
        if (lowered)
            return tense && windSpeed >= SquallWindMetersPerSecond ? KeyAnchorWindStrong : KeyAnchorDown;
        return tense ? KeyAnchorHaulQuick : KeyAnchorDepart;
    }

    internal static string SelectEngineStallKey() => KeyEngineDontDie;

    internal static ReadOnlySpan<string> SelectEngineStartKeys(bool tense) =>
        tense ? EngineStartTenseKeys : EngineStartCalmKeys;

    internal static ReadOnlySpan<string> SelectBilgeKeys(float bilgeLiters, bool pumpRunning, bool tense)
    {
        if (bilgeLiters < BilgeWarnLiters) return ReadOnlySpan<string>.Empty;
        if (bilgeLiters >= BilgeCriticalLiters || (tense && !pumpRunning)) return BilgeCriticalKeys;
        return pumpRunning ? BilgePumpRunningKeys : BilgeNeedPumpKeys;
    }

    internal static ReadOnlySpan<string> SelectSoundingKeys(float depth)
    {
        if (depth > ShallowDepthMeters) return ReadOnlySpan<string>.Empty;
        return depth <= GroundingDepthMeters ? ShallowTooShallowKeys : ShallowWarnKeys;
    }

    internal static string SelectBottomScrapeKey() => KeyShallowScraping;

    internal static ReadOnlySpan<string> SelectWeatherShiftKeys(
        float windSpeed, float rainRate, bool sheltered, bool piloting, bool tense)
    {
        if (sheltered || windSpeed < SquallWindMetersPerSecond) return ReadOnlySpan<string>.Empty;
        if (rainRate >= HeavyRainRate && tense) return WeatherRainBlurKeys;
        if (!piloting && windSpeed >= BlindingWindMetersPerSecond && tense) return WeatherWindBlindKeys;
        return WeatherCalmKeys;
    }

    internal static ReadOnlySpan<string> SelectShelterEntryKeys(float outdoorWindSpeed, float outdoorRainRate, bool tense)
    {
        bool wetOutside = outdoorRainRate >= WetOutsideRainRate;
        bool windyOutside = outdoorWindSpeed >= WindyOutsideSpeed;
        if (!wetOutside && !windyOutside && !tense) return ReadOnlySpan<string>.Empty;
        if (tense)
            return outdoorWindSpeed >= SquallWindMetersPerSecond ? ShelterWindDoorKeys : ShelterCatchBreathKeys;
        return wetOutside ? ShelterWarmAndWetKeys : ShelterWarmOnlyKeys;
    }

    internal static ReadOnlySpan<string> SelectShallowWadeKeys(bool piloting, bool sheltered, bool onBoat) =>
        piloting || sheltered || onBoat ? ReadOnlySpan<string>.Empty : WaterWadeKeys;

    internal static ReadOnlySpan<string> SelectInjuryKeys(
        float health, float drop, bool piloting, SurveyWalker.Medium medium)
    {
        if (drop <= 0.5f || health <= 0f) return ReadOnlySpan<string>.Empty;
        if (health < 60f || drop >= 18f) return InjuryHeavyKeys;
        return !piloting && medium == SurveyWalker.Medium.Land ? InjuryLightOnFootKeys : ReadOnlySpan<string>.Empty;
    }

    internal static string SelectRestDutyKey(bool tense) =>
        tense ? KeyDutySteadyHands : KeyDutyBackToWork;
}
