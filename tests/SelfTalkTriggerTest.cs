using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using static EvacuationSelfTalk;

public partial class SelfTalkTriggerTest : AsyncSceneTest
{
    protected override Task RunTest()
    {
        var catalog = NarrativeCatalogLoader.Load();
        CheckPlayerRemarksApi(catalog);
        CheckDarknessAndLanternRules();
        CheckActionAndEnvironmentRules();
        CheckAllRuleKeysRegistered(catalog);
        GD.Print("PASS SelfTalkTriggerTest: daytime lantern silence, blackout dark gating, and all context-matched self-talk rules.");
        Quit();
        return Task.CompletedTask;
    }

    private static void CheckPlayerRemarksApi(Watcher.Domain.Investigation.NarrativeCatalog catalog)
    {
        var remarks = new PlayerRemarks(catalog);
        var emitted = new List<PlayerRemark>();
        remarks.Emitted += emitted.Add;

        Require(remarks.TryEmitLine(PlayerRemarkKind.DarknessLight, KeyLightFootingClearer),
            "TryEmitLine did not emit a valid darkness/light key.");
        Require(emitted.Count == 1 && emitted[0].TranslationKey == KeyLightFootingClearer,
            "TryEmitLine emitted the wrong key.");
        Require(!remarks.TryEmitLine(PlayerRemarkKind.DarknessLight, KeyLightFading),
            "TryEmitLine ignored group cooldown.");

        bool threwOnUnknownDuringCooldown = false;
        try { remarks.TryEmitLine(PlayerRemarkKind.DarknessLight, "NONEXISTENT_KEY"); }
        catch (InvalidOperationException) { threwOnUnknownDuringCooldown = true; }
        Require(threwOnUnknownDuringCooldown, "TryEmitLine must fail fast on unknown keys even during cooldown.");

        remarks.Advance(70d);
        string[] pair = [KeyLightPitchHand, KeyLightPitchBlack];
        Require(remarks.TryEmitFrom(PlayerRemarkKind.DarknessLight, pair) && emitted[^1].TranslationKey == KeyLightPitchHand,
            "TryEmitFrom did not emit the first candidate.");
        remarks.Advance(70d);
        Require(remarks.TryEmitFrom(PlayerRemarkKind.DarknessLight, pair) && emitted[^1].TranslationKey == KeyLightPitchBlack,
            "TryEmitFrom did not rotate to the second candidate.");
    }

    private static void CheckDarknessAndLanternRules()
    {
        var brightAfternoonOutdoors = new LightEnvironment(
            SunElevation: 0.28f, CloudWallCover: 0f, CloudWallActive: true,
            Sheltered: false, TowerBasePower: 0f, BeaconPowered: false, Phase: EvacuationPhase.WakeLanternLever);
        Require(!brightAfternoonOutdoors.IsDark, "Bright afternoon outdoors must not be dark.");
        Require(SelectLanternLitKey(brightAfternoonOutdoors, piloting: false) == null,
            "Lighting lantern in daytime outdoors must not trigger a remark.");

        var brightAfternoonAct1Indoors = brightAfternoonOutdoors with { Sheltered = true };
        Require(!brightAfternoonAct1Indoors.IsDark, "Sunlit Act 1 tower interior must not be dark.");
        Require(SelectLanternLitKey(brightAfternoonAct1Indoors, piloting: false) == null,
            "Lighting lantern inside sunlit Act 1 tower must stay silent.");

        var blackoutDaytimeOutdoors = brightAfternoonOutdoors with { Phase = EvacuationPhase.BlackoutBypass };
        Require(!IsDarkForBlackoutLantern(blackoutDaytimeOutdoors),
            "Blackout outdoors in bright daylight must not trigger the 'pitch black inside' lantern prompt.");

        var blackoutIndoors = blackoutDaytimeOutdoors with { Sheltered = true };
        Require(blackoutIndoors.IsDark && blackoutIndoors.IsDarkIndoors && IsDarkForBlackoutLantern(blackoutIndoors),
            "Act 4 unpowered tower interior must register as dark.");
        Require(SelectLanternLitKey(blackoutIndoors, piloting: false) == KeyLightFootingClearer,
            "Lighting lantern in dark blackout interior must say footing is clearer, never pitch black.");
        Require(SelectLanternLitKey(blackoutIndoors, piloting: true) == null,
            "Lantern footing remark must not fire while piloting.");

        var onsetIndoors = SelectDarknessOnsetKeys(blackoutIndoors, lanternLit: false, searchlightPowered: false, piloting: false, tense: true);
        Require(onsetIndoors.Length == 2 && onsetIndoors[0] == KeyLightPitchHand && onsetIndoors[1] == KeyLightPitchBlack,
            "Entering dark blackout room without lantern must select pitch-dark remarks.");
        Require(SelectDarknessOnsetKeys(blackoutIndoors, lanternLit: true, searchlightPowered: false, piloting: false, tense: true).IsEmpty,
            "Darkness onset must not fire when the lantern is already lit.");

        var calmNightOutdoors = new LightEnvironment(
            SunElevation: -0.05f, CloudWallCover: 0f, CloudWallActive: false,
            Sheltered: false, TowerBasePower: 1f, BeaconPowered: true, Phase: EvacuationPhase.RetrieveCores);
        var calmDusk = SelectDarknessOnsetKeys(calmNightOutdoors, lanternLit: false, searchlightPowered: false, piloting: false, tense: false);
        Require(calmDusk.Length == 1 && calmDusk[0] == KeyLightFading,
            "Calm nightfall outdoors must select the fading-light line.");
        Require(SelectDarknessOnsetKeys(calmNightOutdoors, lanternLit: false, searchlightPowered: true, piloting: true, tense: false).IsEmpty,
            "Darkness onset at the helm must stay quiet if searchlight is already on.");

        Require(!ShouldSuggestStormHelmGear(sunElevation: 0.25f, rainRate: 0f),
            "Dry daytime sea must not trigger 'light fading & heavy rain' helm gear tip.");
        Require(ShouldSuggestStormHelmGear(sunElevation: 0.25f, rainRate: 10f),
            "Heavy rain should trigger the storm helm gear tip.");
        Require(ShouldSuggestStormHelmGear(sunElevation: 0.04f, rainRate: 0f),
            "Dusk light should trigger the storm helm gear tip.");
    }

    private static void CheckActionAndEnvironmentRules()
    {
        Require(SelectClimbKey(tense: false) == KeyExertionClimbCalm && SelectClimbKey(tense: true) == KeyExertionClimbTense,
            "Climbing must only pick climbing remarks.");
        Require(SelectRustedBoxKey() == KeyExertionBoxOpened,
            "Opening a rusted box must only pick the rusted-box remark.");
        Require(SelectDoorPushKey(tense: false, windSpeed: 3f) == null && SelectDoorPushKey(tense: false, windSpeed: 9f) == KeyExertionDoorJam,
            "Door push remark must only trigger when straining against wind or tension.");

        Require(SelectAnchorKey(lowered: true, tense: false, windSpeed: 5f) == KeyAnchorDown,
            "Lowering anchor in calm weather must say anchor is down.");
        Require(SelectAnchorKey(lowered: true, tense: true, windSpeed: 13f) == KeyAnchorWindStrong,
            "Lowering anchor in tense gale must remark on strong wind, not hauling anchor.");
        Require(SelectAnchorKey(lowered: false, tense: false, windSpeed: 5f) == KeyAnchorDepart &&
            SelectAnchorKey(lowered: false, tense: true, windSpeed: 13f) == KeyAnchorHaulQuick,
            "Raising anchor must pick departure/haul lines, never 'anchor down'.");

        Require(SelectEngineStallKey() == KeyEngineDontDie, "Engine stall must pick stall line.");
        var startCalm = SelectEngineStartKeys(tense: false);
        var startTense = SelectEngineStartKeys(tense: true);
        Require(startCalm.Length == 2 && startCalm[0] == KeyEngineTemperamental && startCalm[1] == KeyEngineSteady,
            "Calm engine start must not pick stall line.");
        Require(startTense.Length == 1 && startTense[0] == KeyEnginePushThrough,
            "Tense engine start must pick push-through line, not stall line.");

        Require(SelectBilgeKeys(30f, pumpRunning: false, tense: false)[0] == KeyBilgeShouldPump,
            "Bilge warning with pump off must never claim pump is running.");
        Require(SelectBilgeKeys(30f, pumpRunning: true, tense: false)[0] == KeyBilgePumpRunning,
            "Bilge warning with pump on should reassure pump is running.");
        Require(SelectBilgeKeys(60f, pumpRunning: true, tense: false)[0] == KeyBilgeTooFast,
            "Critical bilge flood must pick urgent flood lines.");

        var soundWarn = SelectSoundingKeys(2.0f);
        var soundCritical = SelectSoundingKeys(1.2f);
        Require(soundWarn.Length == 2 && soundWarn[0] == KeyShallowGetting && soundWarn[1] == KeyShallowSandReef,
            "Moderate shallow sounding must not claim bottom scraping.");
        Require(soundCritical.Length == 1 && soundCritical[0] == KeyShallowTooShallow,
            "Very shallow sounding must say too shallow, not scraping bottom.");
        Require(SelectBottomScrapeKey() == KeyShallowScraping, "Actual grounding/scrubbing must pick scraping line.");

        Require(SelectWeatherShiftKeys(13f, rainRate: 0f, sheltered: true, piloting: false, tense: true).IsEmpty,
            "Indoors must not fire outdoor weather-shift remark.");
        var drySquall = SelectWeatherShiftKeys(13f, rainRate: 0f, sheltered: false, piloting: true, tense: true);
        Require(drySquall.Length == 2 && drySquall[0] == KeyWeatherWindShift,
            "Dry squall must not say rain blurs vision or wind blinds eyes in cabin.");
        Require(SelectWeatherShiftKeys(13f, rainRate: 15f, sheltered: false, piloting: true, tense: true)[0] == KeyWeatherRainBlur,
            "Heavy rainy squall while tense must pick rain-blur line.");

        Require(SelectShelterEntryKeys(outdoorWindSpeed: 3f, outdoorRainRate: 0f, tense: false).IsEmpty,
            "Entering shelter in mild dry weather must stay silent.");
        var dryWindyShelter = SelectShelterEntryKeys(outdoorWindSpeed: 9f, outdoorRainRate: 0f, tense: false);
        Require(dryWindyShelter.Length == 1 && dryWindyShelter[0] == KeyShelterWarmer,
            "Entering shelter in dry wind must not say 'wet and cold out there'.");

        Require(SelectShallowWadeKeys(piloting: false, sheltered: false, onBoat: true).IsEmpty,
            "Standing on the boat deck must never fire shallow wading remarks.");
        Require(SelectShallowWadeKeys(piloting: false, sheltered: true, onBoat: false).IsEmpty,
            "Standing indoors must never fire shallow wading remarks.");
        Require(SelectShallowWadeKeys(piloting: false, sheltered: false, onBoat: false).Length == 2,
            "Actual outdoor shore wading must emit calm wade lines.");

        Require(SelectInjuryKeys(85f, 8f, piloting: true, SurveyWalker.Medium.Land).IsEmpty,
            "Minor boat bump must not say 'nearly rolled my ankle'.");
        Require(SelectInjuryKeys(85f, 8f, piloting: false, SurveyWalker.Medium.Surface).IsEmpty,
            "Minor swim cold damage must not say 'nearly rolled my ankle'.");
        Require(SelectInjuryKeys(85f, 8f, piloting: false, SurveyWalker.Medium.Land).Length == 2,
            "Minor on-foot injury must pick light on-foot remarks.");
        Require(SelectInjuryKeys(45f, 20f, piloting: true, SurveyWalker.Medium.Land).Length == 2,
            "Heavy injury must still emit heavy survival lines anywhere.");

        Require(SelectRestDutyKey(tense: false) == KeyDutyBackToWork && SelectRestDutyKey(tense: true) == KeyDutySteadyHands,
            "Resting duty remark must match calm vs tense pacing.");
    }

    private static void CheckAllRuleKeysRegistered(Watcher.Domain.Investigation.NarrativeCatalog catalog)
    {
        var remarks = new PlayerRemarks(catalog);
        (PlayerRemarkKind Kind, string Key)[] all =
        [
            (PlayerRemarkKind.DarknessLight, KeyLightFading),
            (PlayerRemarkKind.DarknessLight, KeyLightFootingClearer),
            (PlayerRemarkKind.DarknessLight, KeyLightPitchHand),
            (PlayerRemarkKind.DarknessLight, KeyLightPitchBlack),
            (PlayerRemarkKind.PhysicalExertion, KeyExertionClimbCalm),
            (PlayerRemarkKind.PhysicalExertion, KeyExertionBoxOpened),
            (PlayerRemarkKind.PhysicalExertion, KeyExertionClimbTense),
            (PlayerRemarkKind.PhysicalExertion, KeyExertionDoorJam),
            (PlayerRemarkKind.AnchorOp, KeyAnchorDown),
            (PlayerRemarkKind.AnchorOp, KeyAnchorDepart),
            (PlayerRemarkKind.AnchorOp, KeyAnchorWindStrong),
            (PlayerRemarkKind.AnchorOp, KeyAnchorHaulQuick),
            (PlayerRemarkKind.EngineStall, KeyEngineTemperamental),
            (PlayerRemarkKind.EngineStall, KeyEngineSteady),
            (PlayerRemarkKind.EngineStall, KeyEngineDontDie),
            (PlayerRemarkKind.EngineStall, KeyEnginePushThrough),
            (PlayerRemarkKind.BilgeWater, KeyBilgeShouldPump),
            (PlayerRemarkKind.BilgeWater, KeyBilgePumpRunning),
            (PlayerRemarkKind.BilgeWater, KeyBilgeTooFast),
            (PlayerRemarkKind.BilgeWater, KeyBilgeGoingDown),
            (PlayerRemarkKind.ShallowWater, KeyShallowGetting),
            (PlayerRemarkKind.ShallowWater, KeyShallowSandReef),
            (PlayerRemarkKind.ShallowWater, KeyShallowScraping),
            (PlayerRemarkKind.ShallowWater, KeyShallowTooShallow),
            (PlayerRemarkKind.WeatherShift, KeyWeatherWindShift),
            (PlayerRemarkKind.WeatherShift, KeyWeatherSkyLow),
            (PlayerRemarkKind.WeatherShift, KeyWeatherRainBlur),
            (PlayerRemarkKind.WeatherShift, KeyWeatherWindBlind),
            (PlayerRemarkKind.ShelterTransition, KeyShelterWarmer),
            (PlayerRemarkKind.ShelterTransition, KeyShelterWetCold),
            (PlayerRemarkKind.ShelterTransition, KeyShelterWindDoor),
            (PlayerRemarkKind.ShelterTransition, KeyShelterCatchBreath),
            (PlayerRemarkKind.WaterCold, KeyWaterFreezing),
            (PlayerRemarkKind.WaterCold, KeyWaterDryRocks),
            (PlayerRemarkKind.WaterCold, KeyWaterPlungeCold),
            (PlayerRemarkKind.WaterCold, KeyWaterStiff),
            (PlayerRemarkKind.InjuryVitals, KeyInjuryAnkle),
            (PlayerRemarkKind.InjuryVitals, KeyInjuryCanWalk),
            (PlayerRemarkKind.InjuryVitals, KeyInjuryHoldOn),
            (PlayerRemarkKind.InjuryVitals, KeyInjuryCanDo),
            (PlayerRemarkKind.SolitudeDuty, KeyDutyBackToWork),
            (PlayerRemarkKind.SolitudeDuty, KeyDutySteadyHands),
        ];
        foreach (var (kind, key) in all)
        {
            remarks.Advance(300d);
            Require(remarks.TryEmitLine(kind, key), $"Failed to emit catalog-backed remark ({kind}, {key}).");
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
