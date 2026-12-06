using Godot;
using System;
using System.Collections.Generic;
using Watcher.Domain.Investigation;
using Watcher.Domain.Stations;
using Watcher.Domain.Weather;
using Kind = PatrolInteractionKind;

internal enum EvacuationPhase
{
    OffshoreEscape,
    WakeLanternLever,
    WakeHarbourDiesel,
    RetrieveCores,
    RaceToWatch,
    BlackoutBypass,
    OverloadBroadcast,
    Epilogue,
    FreeRoam,
}

internal sealed partial class EvacuationDirector : Node
{
    internal const string WeatherProcessPath = "res://world/weather/processes/evacuation_superstorm.tres";
    internal const string FactTowerAwake = "evac.tower-awake";
    internal const string FactCoreLegacy = "evac.core-legacy";
    internal const string FactCoreKittiwake = "evac.core-kittiwake";
    internal const string FactCoreSpit = "evac.core-spit";
    internal const string FactWarningSent = "evac.warning-sent";
    internal const int CampaignFactTotal = 5;

    internal const double OpeningHour = 16.0d;
    internal const float WallFromDegrees = 225f;
    internal const float OpeningWallDistanceMeters = 15000f;
    internal const float WallSpeedMetersPerSecond = 15.0f;
    internal const float BroadcastHoldSeconds = 8.0f;

    private const float HarbourArrivalMeters = 148f;
    private const float BlackoutApproachMeters = 160f;
    private const float BlackoutCoverThreshold = 0.80f;
    private const float RaceWallMinDistanceMeters = 1800f;
    private const float RaceWallLeadMeters = 700f;
    private const float BlackoutWallArrivalMeters = 220f;
    private const float SampleIntervalSeconds = 0.25f;
    private const float AnomalyAlertThreshold = 0.62f;
    private const float BearingLostThreshold = 0.78f;
    private const float MaxRadioInterference = 0.85f;
    private const float BroadcastTensionBoostDb = 1.8f;
    private const float Stage1FadeInSeconds = 2.5f;
    private const float Stage3FadeSeconds = 5.5f;
    private const float Stage4FadeSeconds = 3.5f;
    private const float ResumeMusicFadeSeconds = 2.0f;
    private const float FreeRoamMusicFadeSeconds = 5.0f;
    private const string AnomalyBeltId = "evac.anomaly_belt";
    private const string WallStaticId = "evac.wall_static";
    private const double AnomalyBeltX = -560d;
    private const double AnomalyBeltZ = 1260d;
    private const float AnomalyCoreRadius = 170f;
    private const float AnomalyOuterRadius = 520f;
    private static readonly string[] CampaignBeaconIds = ["watch_station", "kittiwake", "legacy_watch", "spit_shoal"];

    private WatchStation _station;
    private PatrolPlayer _player;
    private VoyageRuntime _voyage;
    private InvestigationJournal _journal;
    private StoryRadioChannel _radio;
    private EvacuationMusicDirector _music;
    private EvacuationInteractables _interactables;
    private double _elapsedSeconds;
    private float _sampleElapsed;
    private float _telegraphHoldSeconds;
    private float _wakeDialogueRemaining;
    private bool _wakeDialoguePending;
    private bool _gameplayStarted;
    private bool _freshRun;
    private bool _broadcastAudioStarted;
    private bool _anomalyAlerted;
    private bool _bearingLostAlerted;
    private bool _defeatSuspended;

    internal EvacuationPhase Phase { get; private set; }
    internal StoryRadioChannel Radio => _radio;
    internal EvacuationMusicDirector Music => _music;
    internal EvacuationInteractables Interactables => _interactables;
    internal float TelegraphProgress => Mathf.Clamp(_telegraphHoldSeconds / BroadcastHoldSeconds, 0f, 1f);
    internal bool TelegraphComplete => Phase is EvacuationPhase.Epilogue or EvacuationPhase.FreeRoam;
    internal bool IsBlackoutActive => Phase is EvacuationPhase.BlackoutBypass or EvacuationPhase.OverloadBroadcast;
    internal bool SuppressesFixedReceiver => IsBlackoutActive || Phase == EvacuationPhase.Epilogue;
    internal int CollectedCoreCount => CountCollectedCores();
    internal TimeSpan ShiftElapsed => TimeSpan.FromSeconds(_elapsedSeconds);

    internal event Action<string> HintRequested;
    internal event Action<TimeSpan, int, int> EpilogueTriggered;

    internal void Bind(WatchStation station, PatrolPlayer player, VoyageRuntime voyage,
        InvestigationJournal journal, bool freshRun)
    {
        ArgumentNullException.ThrowIfNull(station);
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(voyage);
        ArgumentNullException.ThrowIfNull(journal);
        if (_station != null) throw new InvalidOperationException("Evacuation director is already bound.");
        (_station, _player, _voyage, _journal, _freshRun) = (station, player, voyage, journal, freshRun);

        _radio = new StoryRadioChannel { Name = "EvacuationRadio" };
        AddChild(_radio);
        _radio.Bind(station.Audio, NarrativeCatalogLoader.Load(), () => TranslationServer.GetLocale());

        _music = new EvacuationMusicDirector { Name = "EvacuationMusic" };
        AddChild(_music);
        _music.Bind(station.Audio, NarrativeCatalogLoader.LoadMusic());

        var sectors = voyage.GetNode<VoyageStreaming>("Sectors");
        _interactables = new EvacuationInteractables(station, sectors, journal, () => Phase);
        _interactables.DieselOperated += OnDieselOperated;
        _station.BeaconIgnitionStruck += OnBeaconIgnitionStruck;
        _voyage.SavedStateRestored += SyncFromSavedJournal;
        InitializeAudioAndHints();
        player.AttachEvacuation(this);

        if (freshRun) BeginFreshRun();
        else if (!voyage.IsPlacing) SyncFromSavedJournal();
    }

    internal void OnGameplayStarted()
    {
        if (_gameplayStarted) return;
        _gameplayStarted = true;
        if (_freshRun && Phase == EvacuationPhase.OffshoreEscape)
        {
            _music?.TransitionTo(EvacuationMusicStage.Stage1DarkHarbour, Stage1FadeInSeconds);
            _voyage.CaptureOpeningCheckpoint();
            _radio.Play("evac.act0.wall_inbound", interrupt: true);
            QueueHint("EVAC_HINT_RETURN_HARBOUR");
            return;
        }
        SyncMusicForCurrentPhase(ResumeMusicFadeSeconds);
    }

    internal void SetPaused(bool paused) =>
        SetSessionAudio(paused, deferStreamPause: false, keepMusicLooping: false, defeatSuspended: false);

    internal void SetSessionAudio(bool paused, bool deferStreamPause, bool keepMusicLooping, bool defeatSuspended)
    {
        _defeatSuspended = defeatSuspended;
        _radio?.SetPaused(paused, deferStreamPause);
        _vocalSfx?.SetPaused(paused, deferStreamPause);
        _music?.SetPaused(paused && !keepMusicLooping, deferStreamPause);
    }

    internal void CommitDeferredStreamPause()
    {
        _radio?.CommitDeferredStreamPause();
        _vocalSfx?.CommitDeferredStreamPause();
        _music?.CommitDeferredStreamPause();
    }

    internal void ResetTransientAudioForRestore()
    {
        _wakeDialoguePending = false;
        _wakeDialogueRemaining = 0f;
        _postSilencePending = false;
        _postSighPlayed = false;
        _postSilenceElapsed = 0f;
        _telegraphHoldSeconds = 0f;
        _broadcastAudioStarted = false;
        _radio?.Stop();
        _vocalSfx?.ResetState();
        _music?.SetTensionBoostDb(0f);
    }
    internal void SetPowerSag(float sag) => _radio?.SetPowerSag(sag);

    internal void CollectInteractionChoices(List<PatrolInteractionChoice> choices, Camera3D eye)
    {
        _interactables?.Flush();
        _interactables?.CollectChoices(choices, eye, Phase);
    }

    internal void ExecuteInteraction(Kind kind, string stableId)
    {
        switch (kind)
        {
            case Kind.PullLanternLever: PullLanternLever(); break;
            case Kind.ExtractClimateData: ExtractClimateData(stableId); break;
            case Kind.ToggleEmergencyBreaker: ToggleEmergencyBreaker(); break;
            default: throw new ArgumentOutOfRangeException(nameof(kind), kind, null);
        }
    }

    internal bool CanContinueTelegraph() =>
        Phase == EvacuationPhase.OverloadBroadcast && _player.HasControlInput && !_player.Piloting &&
        _interactables.CanReachTelegraph(_player.Lens);

    internal void PresentTelegraphHold(bool holding, float delta)
    {
        if (Phase != EvacuationPhase.OverloadBroadcast) return;
        if (!holding)
        {
            ResetTelegraphHold();
            return;
        }
        if (!_broadcastAudioStarted)
        {
            _broadcastAudioStarted = true;
            _selfTalk.PlaySteelBreath();
            _radio.Play("evac.act4.broadcast_final", interrupt: true);
        }
        _telegraphHoldSeconds = Mathf.Min(BroadcastHoldSeconds, _telegraphHoldSeconds + delta);
        float progress = TelegraphProgress;
        _station.SetTowerGridPower(Mathf.Lerp(0.35f, 0.22f, progress), Mathf.Lerp(0.72f, 1.0f, progress));
        _interactables.SetTelegraphProgress(active: true, progress);
        _music?.SetTensionBoostDb(progress * BroadcastTensionBoostDb);
        if (_telegraphHoldSeconds >= BroadcastHoldSeconds) CompleteBroadcast();
    }

    internal void EnterFreeRoam()
    {
        Phase = EvacuationPhase.FreeRoam;
        _voyage.ClearBeaconFilter();
        _station.Ocean.ClearCloudWall();
        _station.Ocean.ClearBaselineEscalation();
        _station.Ocean.ResumeAutomatic();
        ClearMagneticOverrides();
        _station.SetTowerGridPower(1f, 0f);
        _station.SetBeaconPowered(true);
        _radio.SetInterference(0f);
        _music?.EnterFreeRoam(FreeRoamMusicFadeSeconds);
        _voyage.RequestPhaseCheckpoint();
    }

    public override void _Process(double delta)
    {
        if (_station == null || !IsInstanceValid(_player) || _defeatSuspended) return;
        float dt = (float)delta;
        if (_gameplayStarted && Phase != EvacuationPhase.Epilogue) _elapsedSeconds += delta;
        StepTowerWakeDialogue(dt);
        _interactables.Flush();
        _interactables.StepVisuals(dt, _player.Lens.GlobalPosition, Phase);
        if (Phase == EvacuationPhase.OverloadBroadcast && !_broadcastAudioStarted)
            _interactables.SetTelegraphProgress(active: true, 0f);
        _sampleElapsed += dt;
        if (_sampleElapsed < SampleIntervalSeconds) return;
        float stepDt = _sampleElapsed;
        _sampleElapsed %= SampleIntervalSeconds;
        StepPhaseChecks(stepDt);
        StepDynamicBeats(stepDt);
    }

    private void BeginFreshRun()
    {
        Phase = EvacuationPhase.OffshoreEscape;
        var process = GD.Load<WeatherProcess>(WeatherProcessPath)
            ?? throw new InvalidOperationException($"Missing weather process '{WeatherProcessPath}'.");
        if (_station.Clock.SetHour(OpeningHour) != Error.Ok)
            throw new InvalidOperationException($"Cannot set evacuation clock to {OpeningHour}.");
        _station.Ocean.PlayProcess(process);
        _station.Ocean.StartCloudWallFrom(WallFromDegrees, OpeningWallDistanceMeters, WallSpeedMetersPerSecond, mature: true);
        _station.Ocean.SetBaselineEscalation(StormEscalationProfile.Evacuation);
        _station.SetTowerGridPower(0f, 0f);
        _station.SetBeaconPowered(false);
        ApplyCampaignBeaconFilter();
        _voyage.TuneBeaconToHome();
        _voyage.ActivateOpeningDebris();
        ClearMagneticOverrides();
        _voyage.CaptureOpeningCheckpoint();
    }

    private void SyncFromSavedJournal()
    {
        RestorePhaseFromJournal();
        if (_gameplayStarted) SyncMusicForCurrentPhase(ResumeMusicFadeSeconds);
    }

    private void RestorePhaseFromJournal()
    {
        _wakeDialoguePending = false;
        _wakeDialogueRemaining = 0f;
        _postSilencePending = false;
        _postSighPlayed = false;
        _postSilenceElapsed = 0f;
        _telegraphHoldSeconds = 0f;
        _broadcastAudioStarted = false;
        _anomalyAlerted = false;
        _bearingLostAlerted = false;
        _music?.SetTensionBoostDb(0f);
        _interactables.SetTelegraphProgress(active: false, 0f);

        if (_journal.Contains(FactWarningSent))
        {
            Phase = EvacuationPhase.FreeRoam;
            _voyage.ClearBeaconFilter();
            _voyage.DisposeOpeningDebris();
            _station.Ocean.ClearCloudWall();
            _station.Ocean.ClearBaselineEscalation();
            _station.Ocean.ResumeAutomatic();
            ClearMagneticOverrides();
            _station.SetTowerGridPower(1f, 0f);
            _station.SetBeaconPowered(true);
            _radio.SetInterference(0f);
            _interactables.SetLeverEngaged(true);
            _interactables.SyncExtractedStates(Phase);
            ResetBeatsForRestoredPhase();
            return;
        }
        ApplyCampaignBeaconFilter();
        _station.Ocean.SetBaselineEscalation(StormEscalationProfile.Evacuation);
        if (CountCollectedCores() == 3)
        {
            ClearMagneticOverrides();
            _voyage.DisposeOpeningDebris();
            _radio.SetInterference(0f);
            _interactables.SetLeverEngaged(true);
            if (ShouldTriggerBlackout())
            {
                Phase = EvacuationPhase.BlackoutBypass;
                _station.SetTowerGridPower(0f, 0f);
                _station.SetBeaconPowered(false);
            }
            else
            {
                Phase = EvacuationPhase.RaceToWatch;
                _station.SetTowerGridPower(1f, 0f);
                _station.SetBeaconPowered(true);
            }
            _interactables.SyncExtractedStates(Phase);
            ResetBeatsForRestoredPhase();
            return;
        }
        if (_journal.Contains(FactTowerAwake))
        {
            Phase = EvacuationPhase.RetrieveCores;
            _voyage.DisposeOpeningDebris();
            _station.SetTowerGridPower(1f, 0f);
            _station.SetBeaconPowered(true);
            ApplyElectromagneticState();
            _interactables.SetLeverEngaged(true);
            _interactables.SyncExtractedStates(Phase);
            ResetBeatsForRestoredPhase();
            return;
        }
        bool nearWatch = DistanceToWatchMeters() <= HarbourArrivalMeters;
        Phase = nearWatch ? EvacuationPhase.WakeLanternLever : EvacuationPhase.OffshoreEscape;
        ClearMagneticOverrides();
        _radio.SetInterference(0f);
        if (Phase == EvacuationPhase.OffshoreEscape)
        {
            _voyage.ActivateOpeningDebris();
            _voyage.TuneBeaconToHome();
        }
        else _voyage.DisposeOpeningDebris();
        _station.SetTowerGridPower(0f, 0f);
        _station.SetBeaconPowered(false);
        _interactables.SetLeverEngaged(false);
        _interactables.SyncExtractedStates(Phase);
        ResetBeatsForRestoredPhase();
    }

    private void StepPhaseChecks(float stepDt)
    {
        if (Phase == EvacuationPhase.OffshoreEscape && DistanceToWatchMeters() <= HarbourArrivalMeters)
            ArriveAtWatchHarbour();
        else if (Phase == EvacuationPhase.RetrieveCores)
            SampleElectromagneticAlerts();
        else if (Phase == EvacuationPhase.RaceToWatch && ShouldTriggerBlackout())
            TriggerBlackout();
        else if (Phase == EvacuationPhase.FreeRoam)
            StepFreeRoamMusic(stepDt);
    }

    private void ArriveAtWatchHarbour()
    {
        _voyage.DisposeOpeningDebris();
        Phase = EvacuationPhase.WakeLanternLever;
        _radio.Play("evac.act1.harbour_dark", interrupt: true);
        _radio.Play("evac.act1.tower_offline", interrupt: false);
        QueueHint("EVAC_HINT_LANTERN_CLUTCH");
    }

    private void PullLanternLever()
    {
        if (Phase != EvacuationPhase.WakeLanternLever) return;
        if (_interactables.LanternLever is { } lever) _station.PlayLanternClutchFeedback(lever.GlobalPosition);
        _interactables.SetLeverEngaged(true);
        Phase = EvacuationPhase.WakeHarbourDiesel;
        _player.FeelMechanicalPulse(0.28f);
        _selfTalk.PlayStoryEffort(heavy: false);
        _radio.Play("evac.act1.clutch_engaged", interrupt: true);
        QueueHint("EVAC_HINT_START_DIESEL");
    }

    private void OnDieselOperated()
    {
        if (Phase is EvacuationPhase.OffshoreEscape or EvacuationPhase.WakeLanternLever)
        {
            _voyage.ShowInteractionNotice(UiText.Label("EVAC_HINT_LANTERN_CLUTCH"));
            _selfTalk.PlayTsk();
            _radio.Play("evac.act1.diesel_locked", interrupt: true);
            return;
        }
        if (Phase != EvacuationPhase.WakeHarbourDiesel) return;
        _station.SetTowerGridPower(1f, 0f);
        _station.SetBeaconPowered(true);
        _station.TriggerTowerWakeSequence();
        _music?.PrepareBeaconIgnition();
        _player.FeelMechanicalPulse(0.38f);
        _journal.RecordFact(FactTowerAwake, "watch-04.evac-wake", _station.Clock.StoryMinuteOfDay);
        Phase = EvacuationPhase.RetrieveCores;
        _logbookTipArmed = true;
        ApplyElectromagneticState();
        _voyage.RequestPhaseCheckpoint();
        _wakeDialoguePending = true;
        _wakeDialogueRemaining = TowerWakeSequence.BeaconLitDialogueDelaySeconds;
    }

    private void OnBeaconIgnitionStruck()
    {
        if (!IsInstanceValid(_player)) return;
        _player.TriggerBeaconIgnitionGlare();
        _player.FeelMechanicalPulse(0.22f);
        _music?.TriggerBeaconIgnition();
    }

    private void StepTowerWakeDialogue(float dt)
    {
        if (!_wakeDialoguePending) return;
        if (Phase != EvacuationPhase.RetrieveCores || !_station.BeaconPowered)
        {
            _wakeDialoguePending = false;
            _wakeDialogueRemaining = 0f;
            return;
        }
        _wakeDialogueRemaining -= dt;
        if (_wakeDialogueRemaining > 0f) return;
        _wakeDialoguePending = false;
        _wakeDialogueRemaining = 0f;
        _radio.Play("evac.act1.beacon_lit", interrupt: true);
        _radio.Play("evac.act1.wake_brief", interrupt: false);
        QueueHint("EVAC_HINT_RELAY_CORES");
    }

    private void ExtractClimateData(string factId)
    {
        if (Phase != EvacuationPhase.RetrieveCores || string.IsNullOrWhiteSpace(factId) || _journal.Contains(factId)) return;
        string sourceId = factId switch
        {
            FactCoreLegacy => "legacy.relay-core",
            FactCoreKittiwake => "kittiwake.relay-core",
            FactCoreSpit => "spit.relay-core",
            _ => throw new ArgumentOutOfRangeException(nameof(factId), factId, null),
        };
        _journal.RecordFact(factId, sourceId, _station.Clock.StoryMinuteOfDay);
        string reading = _interactables.MarkInstrumentExtracted(factId, Phase);
        ApplyElectromagneticState();
        _act2IdleElapsed = 0f;
        _selfTalk.PlayStoryEffort(heavy: false);
        string coreCall = IslandCoreTransmission(factId);
        int collected = CountCollectedCores();
        if (collected >= 3) BeginRaceHome(coreCall);
        else
        {
            _radio.Play(coreCall, interrupt: true);
            _radio.Play(collected == 1 ? "evac.act2.progress_1of3" : "evac.act2.progress_2of3", interrupt: false);
            if (collected == 1) _skuaMidScheduled = true;
            if (collected == 2) TransitionMusicWithCheckpoint(EvacuationMusicStage.Stage3ClosingStorm, Stage3FadeSeconds);
            _hints.EmitTaskRaw(FormatExtractionProgressHint(factId, reading, collected));
        }
    }

    private string FormatExtractionProgressHint(string factId, string reading, int collected)
    {
        bool zh = TranslationServer.GetLocale().StartsWith("zh", StringComparison.Ordinal);
        string dataset = factId switch
        {
            FactCoreLegacy => zh ? "旧双岛风场数据" : "Legacy wind data",
            FactCoreKittiwake => zh ? "基蒂韦克气压数据" : "Kittiwake barograph data",
            FactCoreSpit => zh ? "浅潮沙嘴潮涌数据" : "Spit Shoal tide data",
            _ => factId,
        };
        string remaining = FormatRemainingStations(zh);
        string readingText = string.IsNullOrWhiteSpace(reading) ? (zh ? "已读" : "logged") : reading;
        return UiText.Label("EVAC_HINT_EXTRACTION_PROGRESS")
            .Replace("{dataset}", dataset, StringComparison.Ordinal)
            .Replace("{reading}", readingText, StringComparison.Ordinal)
            .Replace("{collected}", collected.ToString(), StringComparison.Ordinal)
            .Replace("{remaining}", remaining, StringComparison.Ordinal);
    }

    private string FormatRemainingStations(bool zh)
    {
        var names = new List<string>(2);
        if (!_journal.Contains(FactCoreLegacy)) names.Add(zh ? "旧双岛（LEGACY）" : "Legacy (LEGACY)");
        if (!_journal.Contains(FactCoreKittiwake)) names.Add(zh ? "基蒂韦克（KITTIWAKE）" : "Kittiwake (KITTIWAKE)");
        if (!_journal.Contains(FactCoreSpit)) names.Add(zh ? "浅潮沙嘴（SPIT）" : "Spit Shoal (SPIT)");
        return string.Join(zh ? "、" : ", ", names);
    }

    private void BeginRaceHome(string finalCoreCall)
    {
        Phase = EvacuationPhase.RaceToWatch;
        _voyage.TuneBeaconToHome();
        _radio.SetInterference(0f);
        if (_station.Ocean.CloudWallActive)
        {
            float targetDistance = Mathf.Max(RaceWallMinDistanceMeters, DistanceToWatchMeters() + RaceWallLeadMeters);
            _station.Ocean.AdjustCloudWallApproach(targetDistance, WallSpeedMetersPerSecond);
        }
        _selfTalk.PlaySteelBreath();
        TransitionMusicWithCheckpoint(EvacuationMusicStage.Stage4RaceToWatch, Stage4FadeSeconds);
        _radio.Play(finalCoreCall, interrupt: true);
        _radio.Play("evac.act3.all_cores_cutoff", interrupt: false);
        _radio.Play("evac.act3.race_home", interrupt: false);
        QueueHint("EVAC_HINT_RACE_HOME");
    }

    private bool ShouldTriggerBlackout()
    {
        float watchDistance = DistanceToWatchMeters();
        if (watchDistance <= BlackoutApproachMeters) return true;
        return watchDistance <= 320f && _station.Ocean.CloudWallActive &&
            _station.Ocean.CloudWallCoverAt(_station.GlobalPosition) >= BlackoutCoverThreshold;
    }

    private void TriggerBlackout()
    {
        if (_station.Ocean.CloudWallActive)
            _station.Ocean.AdjustCloudWallApproach(BlackoutWallArrivalMeters, WallSpeedMetersPerSecond);
        _station.SetTowerGridPower(0f, 0f);
        _station.SetBeaconPowered(false);
        Phase = EvacuationPhase.BlackoutBypass;
        _music?.TriggerBlackoutDrop();
        _voyage.RequestPhaseCheckpoint();
        _selfTalk.PlayBlackoutFlinch();
        _radio.Play("evac.act4.blackout_trip", interrupt: true);
        QueueHint("EVAC_HINT_EMERGENCY_BYPASS");
        if (!IsPlayerLanternLit())
            _voyage.ShowInteractionNotice(UiText.Label("EVAC_HINT_EMERGENCY_BYPASS"));
    }

    private void ToggleEmergencyBreaker()
    {
        if (Phase != EvacuationPhase.BlackoutBypass) return;
        _station.SetTowerGridPower(0.35f, 0.72f);
        Phase = EvacuationPhase.OverloadBroadcast;
        _telegraphHoldSeconds = 0f;
        _broadcastAudioStarted = false;
        _selfTalk.PlayStoryEffort(heavy: true);
        _radio.Play("evac.act4.bypass_closed", interrupt: true);
        _interactables.SetTelegraphProgress(active: true, 0f);
        QueueHint("EVAC_HINT_HOLD_TELEGRAPH");
    }

    private void ResetTelegraphHold()
    {
        if (_telegraphHoldSeconds <= 0f && !_broadcastAudioStarted) return;
        bool abortedMidHold = _telegraphHoldSeconds >= 0.35f;
        _telegraphHoldSeconds = 0f;
        _broadcastAudioStarted = false;
        _radio.Stop();
        _station.SetTowerGridPower(0.35f, 0.72f);
        _interactables.SetTelegraphProgress(active: true, 0f);
        _music?.SetTensionBoostDb(0f);
        if (abortedMidHold)
        {
            _selfTalk.PlayTsk();
            _radio.Play("evac.act4.telegraph_abort", interrupt: true);
            _hints.EmitTip("EVAC_TIP_TELEGRAPH_RETRY", showOnce: false);
        }
    }

    private void CompleteBroadcast()
    {
        _journal.RecordFact(FactWarningSent, "watch-04.telegraph", _station.Clock.StoryMinuteOfDay);
        _interactables.SetTelegraphProgress(active: false, 1f);
        _station.SetTowerGridPower(0f, 0f);
        _station.SetBeaconPowered(false);
        _radio.Stop();
        _music?.HardCutToSilence();
        _postSilencePending = true;
        _postSighPlayed = false;
        _postSilenceElapsed = 0f;
        Phase = EvacuationPhase.Epilogue;
        EpilogueTriggered?.Invoke(ShiftElapsed, CountCampaignFacts(), CampaignFactTotal);
    }

    private void SampleElectromagneticAlerts()
    {
        float interference = _station.MagneticField.SampleAtWorld(_player.GlobalPosition).ElectromagneticInterference;
        _radio.SetInterference(Mathf.Min(MaxRadioInterference, interference));
        if (!_anomalyAlerted && interference >= AnomalyAlertThreshold)
        {
            _anomalyAlerted = true;
            _radio.Play("evac.act2.anomaly_enter", interrupt: false);
        }
        if (!_bearingLostAlerted && interference >= BearingLostThreshold)
        {
            _bearingLostAlerted = true;
            _radio.Play("evac.act2.bearing_lost", interrupt: false);
            _hints.EmitTip("EVAC_TIP_BEARING_LOST");
        }
    }

    private void ApplyElectromagneticState()
    {
        float remaining = (3 - CountCollectedCores()) / 3f;
        if (remaining <= 0f)
        {
            ClearMagneticOverrides();
            return;
        }
        _station.MagneticField.SetStoryOverride(new MagneticStoryOverride(
            AnomalyBeltId, MagneticStoryOverrideMode.LocalChartZone,
            ChartX: AnomalyBeltX, ChartY: 0f, ChartZ: AnomalyBeltZ,
            Strength: 2.6f * remaining, CoreRadius: AnomalyCoreRadius, OuterRadius: AnomalyOuterRadius,
            Turbulence: 0.85f * remaining, ElectromagneticStrength: 1.0f * remaining,
            SpinRateRadiansPerSecond: 1.6f * remaining, PersistInVoyage: true));
        _station.MagneticField.SetStoryOverride(new MagneticStoryOverride(
            WallStaticId, MagneticStoryOverrideMode.ForceTurbulence,
            Strength: 0f, Turbulence: 0.24f * remaining, ElectromagneticStrength: 0.36f * remaining,
            PersistInVoyage: true));
    }

    private void ApplyCampaignBeaconFilter() =>
        _voyage.SetBeaconFilter(CampaignBeaconIds, IsCampaignBeaconCollected);

    private bool IsCampaignBeaconCollected(string coastId) => coastId switch
    {
        "legacy_watch" => _journal.Contains(FactCoreLegacy),
        "kittiwake" => _journal.Contains(FactCoreKittiwake),
        "spit_shoal" => _journal.Contains(FactCoreSpit),
        _ => false,
    };

    private void ClearMagneticOverrides()
    {
        _station.MagneticField.ClearStoryOverride(AnomalyBeltId);
        _station.MagneticField.ClearStoryOverride(WallStaticId);
    }

    private bool IsPlayerLanternLit() =>
        _player.Hands.GetHeld(KeeperHand.Left) is HurricaneLanternItem { Lit: true } ||
        _player.Hands.GetHeld(KeeperHand.Right) is HurricaneLanternItem { Lit: true };

    private float DistanceToWatchMeters()
    {
        var chart = _voyage.GlobalPlayerPosition;
        return new Vector2((float)chart.X, (float)chart.Z).Length();
    }

    private int CountCollectedCores()
    {
        int count = 0;
        if (_journal.Contains(FactCoreLegacy)) count++;
        if (_journal.Contains(FactCoreKittiwake)) count++;
        if (_journal.Contains(FactCoreSpit)) count++;
        return count;
    }

    private int CountCampaignFacts()
    {
        int count = CountCollectedCores();
        if (_journal.Contains(FactTowerAwake)) count++;
        if (_journal.Contains(FactWarningSent)) count++;
        return count;
    }

    private void TransitionMusicWithCheckpoint(EvacuationMusicStage stage, float fadeSeconds)
    {
        bool stageChanged = _music != null && _music.EffectiveStage != stage;
        _music?.TransitionTo(stage, fadeSeconds);
        if (stageChanged) _voyage.RequestPhaseCheckpoint();
    }

    private void QueueHint(string key) => _hints.EmitTask(key);

    public override void _ExitTree()
    {
        HintRequested = null;
        EpilogueTriggered = null;
        DisposeAudioAndHints();
        if (IsInstanceValid(_player)) _player.DetachEvacuation(this);
        if (IsInstanceValid(_voyage))
        {
            _voyage.ClearBeaconFilter();
            _voyage.SavedStateRestored -= SyncFromSavedJournal;
        }
        if (_interactables != null)
        {
            _interactables.DieselOperated -= OnDieselOperated;
            _interactables.Dispose();
            _interactables = null;
        }
        if (IsInstanceValid(_station)) _station.BeaconIgnitionStruck -= OnBeaconIgnitionStruck;
        if (IsInstanceValid(_station?.Ocean)) _station.Ocean.ClearBaselineEscalation();
        _wakeDialoguePending = false;
        _station = null;
        _player = null;
        _voyage = null;
        _journal = null;
        _music = null;
    }
}
