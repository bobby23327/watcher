#nullable enable
using System;
using Watcher.Domain.Voyage;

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

    internal const string KeyLeviathanCallDeep = "KEEPER_REMARK_LEVIATHAN_CALL_NORMAL_01";
    internal const string KeyLeviathanCallHull = "KEEPER_REMARK_LEVIATHAN_CALL_NORMAL_02";
    internal const string KeyLeviathanCallMulti = "KEEPER_REMARK_LEVIATHAN_CALL_TENSE_01";
    internal const string KeyLeviathanCallClose = "KEEPER_REMARK_LEVIATHAN_CALL_TENSE_02";

    internal const string KeyLeviathanBoil = "KEEPER_REMARK_LEVIATHAN_BREACH_NORMAL_01";
    internal const string KeyLeviathanBreachSize = "KEEPER_REMARK_LEVIATHAN_BREACH_NORMAL_02";
    internal const string KeyLeviathanBreachClose = "KEEPER_REMARK_LEVIATHAN_BREACH_TENSE_01";
    internal const string KeyLeviathanRingWave = "KEEPER_REMARK_LEVIATHAN_BREACH_TENSE_02";

    internal const string KeyLeviathanTailSlap = "KEEPER_REMARK_LEVIATHAN_ATTACK_NORMAL_01";
    internal const string KeyLeviathanBubbleNet = "KEEPER_REMARK_LEVIATHAN_ATTACK_NORMAL_02";
    internal const string KeyLeviathanSurgeMist = "KEEPER_REMARK_LEVIATHAN_ATTACK_TENSE_01";
    internal const string KeyLeviathanSurgeImpact = "KEEPER_REMARK_LEVIATHAN_ATTACK_TENSE_02";

    internal const string KeyLeviathanStalkShadow = "KEEPER_REMARK_LEVIATHAN_STALK_NORMAL_01";
    internal const string KeyLeviathanFalseBottom = "KEEPER_REMARK_LEVIATHAN_STALK_NORMAL_02";
    internal const string KeyLeviathanStalkKeel = "KEEPER_REMARK_LEVIATHAN_STALK_TENSE_01";
    internal const string KeyLeviathanStalkShallows = "KEEPER_REMARK_LEVIATHAN_STALK_TENSE_02";

    internal const string KeyLeviathanDeterLight = "KEEPER_REMARK_LEVIATHAN_DETER_LIGHT_01";
    internal const string KeyLeviathanDeterHorn = "KEEPER_REMARK_LEVIATHAN_DETER_HORN_01";
    internal const string KeyLeviathanDeterLightTense = "KEEPER_REMARK_LEVIATHAN_DETER_LIGHT_02";
    internal const string KeyLeviathanDeterShallow = "KEEPER_REMARK_LEVIATHAN_DETER_SHALLOW_01";

    internal const string KeyLeviathanShore = "KEEPER_REMARK_LEVIATHAN_SHORE_01";
    internal const string KeyLeviathanSwim = "KEEPER_REMARK_LEVIATHAN_SWIM_01";
    internal const string KeyLeviathanSwarm = "KEEPER_REMARK_LEVIATHAN_SWARM_01";
    internal const string KeyLeviathanClosePass = "KEEPER_REMARK_LEVIATHAN_CLOSE_PASS_01";

    internal const string KeyRogueWaveAngle = "KEEPER_REMARK_ROGUE_WAVE_NORMAL_01";
    internal const string KeyRogueWaveSurf = "KEEPER_REMARK_ROGUE_WAVE_NORMAL_02";
    internal const string KeyRogueWaveWall = "KEEPER_REMARK_ROGUE_WAVE_TENSE_01";
    internal const string KeyRogueWaveCrest = "KEEPER_REMARK_ROGUE_WAVE_TENSE_02";

    internal const string KeyWhirlpoolSpot = "KEEPER_REMARK_WHIRLPOOL_NORMAL_01";
    internal const string KeyWhirlpoolTangent = "KEEPER_REMARK_WHIRLPOOL_NORMAL_02";
    internal const string KeyWhirlpoolCore = "KEEPER_REMARK_WHIRLPOOL_TENSE_01";
    internal const string KeyWhirlpoolUndertow = "KEEPER_REMARK_WHIRLPOOL_TENSE_02";

    internal const string KeyFieldGearHorn = "KEEPER_REMARK_FIELD_GEAR_NORMAL_01";
    internal const string KeyFieldGearTelescope = "KEEPER_REMARK_FIELD_GEAR_NORMAL_02";
    internal const string KeyFieldGearBandage = "KEEPER_REMARK_FIELD_GEAR_TENSE_01";
    internal const string KeyFieldGearBackOnDeck = "KEEPER_REMARK_FIELD_GEAR_TENSE_02";

    internal const string TipLeviathanLight = "EVAC_TIP_LEVIATHAN_LIGHT";
    internal const string TipLeviathanHorn = "EVAC_TIP_LEVIATHAN_HORN";
    internal const string TipLeviathanFalseBottom = "EVAC_TIP_LEVIATHAN_FALSE_BOTTOM";
    internal const string TipLeviathanShallow = "EVAC_TIP_LEVIATHAN_SHALLOW";
    internal const string TipRingRogueWave = "EVAC_TIP_RING_ROGUE_WAVE";
    internal const string TipWhirlpoolEscape = "EVAC_TIP_WHIRLPOOL_ESCAPE";
    internal const string TipSwimBoardBoat = "EVAC_TIP_SWIM_BOARD_BOAT";
    internal const string TipHealInjury = "EVAC_TIP_HEAL_INJURY";

    internal const string TxLeviathanAwake = "evac.act1.leviathan_awake";
    internal const string TxSkuaLeviathan = "evac.act2.skua_leviathan";

    private const float LeviathanCallMaxMeters = 560f;
    private const float LeviathanCallCloseMeters = 180f;
    private const float LeviathanBoilMaxMeters = 260f;
    private const float LeviathanBreachMaxMeters = 380f;
    private const float LeviathanBreachCloseMeters = 160f;
    private const float LeviathanRingWaveMaxMeters = 280f;
    private const float LeviathanTailSlapMaxMeters = 240f;
    private const float LeviathanBubbleNetMaxMeters = 220f;
    private const float LeviathanSurgeMistMaxMeters = 100f;
    private const float LeviathanHornTipMaxMeters = 140f;
    private const float RogueWaveSpotMeters = 165f;
    internal const float LeviathanShallowEscapeDepthMeters = 14f;
    internal const float LeviathanSwimAlertMeters = 360f;
    internal const float HealInjuryTipHealthThreshold = 65f;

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
    private static readonly string[] LeviathanCallCalmKeys = [KeyLeviathanCallDeep, KeyLeviathanCallHull];
    private static readonly string[] LeviathanCallMultiKeys = [KeyLeviathanCallMulti];
    private static readonly string[] LeviathanCallCloseKeys = [KeyLeviathanCallClose];
    private static readonly string[] RogueWaveAngleKeys = [KeyRogueWaveAngle];
    private static readonly string[] RogueWaveSurfKeys = [KeyRogueWaveSurf];
    private static readonly string[] RogueWaveWallKeys = [KeyRogueWaveWall];
    private static readonly string[] RogueWaveCrestKeys = [KeyRogueWaveCrest];
    private static readonly string[] WhirlpoolRimKeys = [KeyWhirlpoolSpot, KeyWhirlpoolTangent];
    private static readonly string[] WhirlpoolCoreKeys = [KeyWhirlpoolCore];
    private static readonly string[] WhirlpoolUndertowKeys = [KeyWhirlpoolUndertow];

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

    internal static ReadOnlySpan<string> SelectLeviathanCallKeys(
        int activeBeastCount, float distanceMeters, bool sheltered, bool tense)
    {
        if (sheltered || distanceMeters > LeviathanCallMaxMeters) return ReadOnlySpan<string>.Empty;
        if (activeBeastCount >= 2 && (tense || distanceMeters <= 360f)) return LeviathanCallMultiKeys;
        if (distanceMeters <= LeviathanCallCloseMeters || tense) return LeviathanCallCloseKeys;
        return LeviathanCallCalmKeys;
    }

    internal static (PlayerRemarkKind Kind, string Key)? SelectLeviathanBreachRemark(
        LeviathanEventKind kind, float distanceMeters, bool sheltered, bool piloting, bool onLand, bool tense)
    {
        if (sheltered) return null;
        return kind switch
        {
            LeviathanEventKind.PreBreachBoil when distanceMeters <= LeviathanBoilMaxMeters =>
                (PlayerRemarkKind.LeviathanBreach, KeyLeviathanBoil),
            LeviathanEventKind.BreachErupt when distanceMeters <= LeviathanBreachMaxMeters =>
                !piloting && onLand
                    ? (PlayerRemarkKind.LeviathanEscape, KeyLeviathanShore)
                    : (PlayerRemarkKind.LeviathanBreach,
                        distanceMeters <= LeviathanBreachCloseMeters || tense ? KeyLeviathanBreachClose : KeyLeviathanBreachSize),
            LeviathanEventKind.SplashdownImpact when piloting && distanceMeters <= LeviathanRingWaveMaxMeters =>
                (PlayerRemarkKind.LeviathanBreach, KeyLeviathanRingWave),
            _ => null,
        };
    }

    internal static string? SelectLeviathanAttackKey(LeviathanEventKind kind, float distanceMeters, bool sheltered)
    {
        if (sheltered && kind != LeviathanEventKind.SurgeBoatImpact) return null;
        return kind switch
        {
            LeviathanEventKind.TailSlapTelegraph or LeviathanEventKind.TailSlapImpact
                when distanceMeters <= LeviathanTailSlapMaxMeters => KeyLeviathanTailSlap,
            LeviathanEventKind.BubbleNetStart or LeviathanEventKind.VortexFormed
                when distanceMeters <= LeviathanBubbleNetMaxMeters => KeyLeviathanBubbleNet,
            LeviathanEventKind.SurgeBlowMist when distanceMeters <= LeviathanSurgeMistMaxMeters => KeyLeviathanSurgeMist,
            LeviathanEventKind.SurgeBoatImpact => KeyLeviathanSurgeImpact,
            _ => null,
        };
    }

    internal static string SelectLeviathanStalkKey(bool falseBottomSounding, bool tense, bool injured)
    {
        if (falseBottomSounding) return KeyLeviathanFalseBottom;
        if (injured) return KeyLeviathanStalkShallows;
        return tense ? KeyLeviathanStalkKeel : KeyLeviathanStalkShadow;
    }

    internal static string? SelectLeviathanDeterKey(LeviathanEventKind kind, bool tense) => kind switch
    {
        LeviathanEventKind.DeterredByLight => tense ? KeyLeviathanDeterLightTense : KeyLeviathanDeterLight,
        LeviathanEventKind.DeterredByHorn => KeyLeviathanDeterHorn,
        _ => null,
    };

    internal static string? SelectLeviathanTipKey(
        LeviathanEventKind kind, float distanceMeters, bool piloting, bool searchlightPowered,
        bool deterredByLightBefore, bool deterredByHornBefore)
    {
        if (!piloting) return null;
        return kind switch
        {
            LeviathanEventKind.PreBreachBoil when !searchlightPowered && !deterredByLightBefore
                && distanceMeters <= LeviathanBoilMaxMeters => TipLeviathanLight,
            LeviathanEventKind.SurgeBlowMist when !searchlightPowered && !deterredByLightBefore => TipLeviathanLight,
            LeviathanEventKind.SurgeBlowMist when !deterredByHornBefore => TipLeviathanHorn,
            LeviathanEventKind.TailSlapTelegraph or LeviathanEventKind.BubbleNetStart
                when !deterredByHornBefore && distanceMeters <= LeviathanHornTipMaxMeters => TipLeviathanHorn,
            LeviathanEventKind.SplashdownImpact when distanceMeters <= LeviathanRingWaveMaxMeters => TipRingRogueWave,
            LeviathanEventKind.SurgeBoatImpact => TipLeviathanShallow,
            _ => null,
        };
    }

    internal static ReadOnlySpan<string> SelectRogueWaveKeys(
        RogueWaveTier? nearestTier, float nearestDistanceMeters,
        float crestFactor, float frontFaceFactor, float backSlopeFactor, float withWave, bool piloting, bool tense)
    {
        if (!piloting) return ReadOnlySpan<string>.Empty;
        if (crestFactor >= 0.45f) return RogueWaveCrestKeys;
        if (frontFaceFactor >= 0.35f || (nearestTier == RogueWaveTier.MonsterWall && nearestDistanceMeters <= RogueWaveSpotMeters))
            return RogueWaveWallKeys;
        if (backSlopeFactor >= 0.38f && withWave >= 0.55f && !tense) return RogueWaveSurfKeys;
        if (nearestTier is RogueWaveTier.FreakWave or RogueWaveTier.CrossSwell && nearestDistanceMeters <= RogueWaveSpotMeters)
            return RogueWaveAngleKeys;
        return ReadOnlySpan<string>.Empty;
    }

    internal static ReadOnlySpan<string> SelectWhirlpoolKeys(
        WhirlpoolTier dominantTier, float rimFactor, float coreFactor, float undertowSpeed, bool piloting, bool swimming)
    {
        if (swimming && undertowSpeed >= 0.35f) return WhirlpoolUndertowKeys;
        if (!piloting || dominantTier < WhirlpoolTier.Medium) return ReadOnlySpan<string>.Empty;
        if (coreFactor >= 0.35f) return WhirlpoolCoreKeys;
        if (rimFactor >= 0.25f) return WhirlpoolRimKeys;
        return ReadOnlySpan<string>.Empty;
    }
}
