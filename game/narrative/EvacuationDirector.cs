using Godot;
using System;
using System.Collections.Generic;
using Watcher.Domain.Investigation;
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
    private const string AnomalyBeltId = "evac.anomaly_belt";
    private const string WallStaticId = "evac.wall_static";
    private const double AnomalyBeltX = -560d;
    private const double AnomalyBeltZ = 1260d;
    private const float AnomalyCoreRadius = 170f;
    private const float AnomalyOuterRadius = 520f;

    private WatchStation _station;
    private PatrolPlayer _player;
    private VoyageRuntime _voyage;
    private InvestigationJournal _journal;
    private StoryRadioChannel _radio;
    private EvacuationInteractables _interactables;
    private double _elapsedSeconds;
    private float _sampleElapsed;
    private float _telegraphHoldSeconds;
    private bool _gameplayStarted;
    private bool _freshRun;
    private bool _broadcastAudioStarted;
    private bool _anomalyAlerted;
    private bool _bearingLostAlerted;

    internal EvacuationPhase Phase { get; private set; }
    internal StoryRadioChannel Radio => _radio;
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

        var sectors = voyage.GetNode<VoyageStreaming>("Sectors");
        _interactables = new EvacuationInteractables(station, sectors, journal, () => Phase);
        _interactables.DieselOperated += OnDieselOperated;
        _voyage.SavedStateRestored += SyncFromSavedJournal;
        player.AttachEvacuation(this);

        if (freshRun) BeginFreshRun();
        else if (!voyage.IsPlacing) SyncFromSavedJournal();
    }

    internal void OnGameplayStarted()
    {
        if (_gameplayStarted) return;
        _gameplayStarted = true;
        if (!_freshRun || Phase != EvacuationPhase.OffshoreEscape) return;
        _radio.Play("evac.alert.wall_inbound", interrupt: true);
        QueueHint("EVAC_HINT_RETURN_HARBOUR");
    }

    internal void SetPaused(bool paused) => _radio?.SetPaused(paused);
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
            _radio.Play("tx.evac.broadcast", interrupt: true);
        }
        _telegraphHoldSeconds = Mathf.Min(BroadcastHoldSeconds, _telegraphHoldSeconds + delta);
        float progress = TelegraphProgress;
        _station.SetTowerGridPower(Mathf.Lerp(0.35f, 0.22f, progress), Mathf.Lerp(0.72f, 1.0f, progress));
        _interactables.SetTelegraphProgress(active: true, progress);
        if (_telegraphHoldSeconds >= BroadcastHoldSeconds) CompleteBroadcast();
    }

    internal void EnterFreeRoam()
    {
        Phase = EvacuationPhase.FreeRoam;
        _station.Ocean.ClearCloudWall();
        _station.Ocean.ResumeAutomatic();
        ClearMagneticOverrides();
        _station.SetTowerGridPower(1f, 0f);
        _station.SetBeaconPowered(true);
        _radio.SetInterference(0f);
    }

    public override void _Process(double delta)
    {
        if (_station == null || !IsInstanceValid(_player)) return;
        float dt = (float)delta;
        if (_gameplayStarted && Phase != EvacuationPhase.Epilogue) _elapsedSeconds += delta;
        _interactables.Flush();
        _interactables.StepVisuals(dt, _player.Lens.GlobalPosition, Phase);
        if (Phase == EvacuationPhase.OverloadBroadcast && !_broadcastAudioStarted)
            _interactables.SetTelegraphProgress(active: true, 0f);
        _sampleElapsed += dt;
        if (_sampleElapsed < SampleIntervalSeconds) return;
        _sampleElapsed %= SampleIntervalSeconds;
        StepPhaseChecks();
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
        _station.SetTowerGridPower(0f, 0f);
        _station.SetBeaconPowered(false);
        _voyage.TuneBeaconToHome();
        _voyage.ActivateOpeningDebris();
        ClearMagneticOverrides();
    }

    private void SyncFromSavedJournal()
    {
        if (_journal.Contains(FactWarningSent))
        {
            Phase = EvacuationPhase.FreeRoam;
            _station.Ocean.ClearCloudWall();
            _station.Ocean.ResumeAutomatic();
            ClearMagneticOverrides();
            _interactables.SyncExtractedStates(Phase);
            return;
        }
        if (CountCollectedCores() == 3)
        {
            Phase = EvacuationPhase.RaceToWatch;
            ClearMagneticOverrides();
            _station.SetTowerGridPower(1f, 0f);
            _station.SetBeaconPowered(true);
            _interactables.SyncExtractedStates(Phase);
            return;
        }
        if (_journal.Contains(FactTowerAwake))
        {
            Phase = EvacuationPhase.RetrieveCores;
            _station.SetTowerGridPower(1f, 0f);
            _station.SetBeaconPowered(true);
            ApplyElectromagneticState();
            _interactables.SyncExtractedStates(Phase);
            return;
        }
        bool nearWatch = DistanceToWatchMeters() <= HarbourArrivalMeters;
        Phase = nearWatch ? EvacuationPhase.WakeLanternLever : EvacuationPhase.OffshoreEscape;
        _station.SetTowerGridPower(0f, 0f);
        _station.SetBeaconPowered(false);
        _interactables.SyncExtractedStates(Phase);
    }

    private void StepPhaseChecks()
    {
        if (Phase == EvacuationPhase.OffshoreEscape && DistanceToWatchMeters() <= HarbourArrivalMeters)
            ArriveAtWatchHarbour();
        else if (Phase == EvacuationPhase.RetrieveCores)
            SampleElectromagneticAlerts();
        else if (Phase == EvacuationPhase.RaceToWatch && ShouldTriggerBlackout())
            TriggerBlackout();
    }

    private void ArriveAtWatchHarbour()
    {
        _voyage.DisposeOpeningDebris();
        Phase = EvacuationPhase.WakeLanternLever;
        _radio.Play("evac.alert.tower_offline", interrupt: true);
        QueueHint("EVAC_HINT_LANTERN_CLUTCH");
    }

    private void PullLanternLever()
    {
        if (Phase != EvacuationPhase.WakeLanternLever) return;
        _interactables.SetLeverEngaged(true);
        Phase = EvacuationPhase.WakeHarbourDiesel;
        _radio.Play("evac.alert.clutch_engaged", interrupt: true);
        QueueHint("EVAC_HINT_START_DIESEL");
    }

    private void OnDieselOperated()
    {
        if (Phase is EvacuationPhase.OffshoreEscape or EvacuationPhase.WakeLanternLever)
        {
            _voyage.ShowInteractionNotice(UiText.Label("EVAC_HINT_LANTERN_CLUTCH"));
            if (!_radio.IsPlaying) _radio.Play("evac.alert.tower_offline", interrupt: false);
            return;
        }
        if (Phase != EvacuationPhase.WakeHarbourDiesel) return;
        _station.SetTowerGridPower(1f, 0f);
        _station.SetBeaconPowered(true);
        _journal.RecordFact(FactTowerAwake, "watch-04.evac-wake", _station.Clock.StoryMinuteOfDay);
        Phase = EvacuationPhase.RetrieveCores;
        ApplyElectromagneticState();
        _radio.Play("tx.evac.wake_brief", interrupt: true);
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
        int collected = CountCollectedCores();
        if (collected >= 3) BeginRaceHome();
        else
        {
            _radio.Play("evac.alert.core_synced", interrupt: true);
            _radio.Play("tx.evac.core_locked", interrupt: false);
            HintRequested?.Invoke(FormatExtractionProgressHint(factId, reading, collected));
        }
    }

    private string FormatExtractionProgressHint(string factId, string reading, int collected)
    {
        bool zh = TranslationServer.GetLocale().StartsWith("zh", StringComparison.Ordinal);
        string dataset = factId switch
        {
            FactCoreLegacy => zh ? "旧双岛风场数据" : "Legacy wind-shear data",
            FactCoreKittiwake => zh ? "Kittiwake 气压数据" : "Kittiwake barograph data",
            FactCoreSpit => zh ? "浅潮沙嘴潮涌数据" : "Spit hydrograph data",
            _ => factId,
        };
        string remaining = FormatRemainingStations(zh);
        string readingPart = string.IsNullOrWhiteSpace(reading) ? "" : zh ? $"（{reading}）" : $" ({reading})";
        return zh
            ? $"已提取{dataset}{readingPart} · {collected}/3 · 剩余：{remaining}"
            : $"{dataset} logged{readingPart} · {collected}/3 · Remaining: {remaining}";
    }

    private string FormatRemainingStations(bool zh)
    {
        var names = new List<string>(2);
        if (!_journal.Contains(FactCoreLegacy)) names.Add(zh ? "旧双岛测风桩" : "Legacy");
        if (!_journal.Contains(FactCoreKittiwake)) names.Add(zh ? "Kittiwake 气压台" : "Kittiwake");
        if (!_journal.Contains(FactCoreSpit)) names.Add(zh ? "浅滩水文站" : "Spit Shoal");
        return string.Join(zh ? "、" : ", ", names);
    }

    private void BeginRaceHome()
    {
        Phase = EvacuationPhase.RaceToWatch;
        _voyage.TuneBeaconToHome();
        _radio.SetInterference(0f);
        if (_station.Ocean.CloudWallActive)
        {
            float targetDistance = Mathf.Max(RaceWallMinDistanceMeters, DistanceToWatchMeters() + RaceWallLeadMeters);
            _station.Ocean.AdjustCloudWallApproach(targetDistance, WallSpeedMetersPerSecond);
        }
        _radio.Play("evac.alert.core_synced", interrupt: true);
        _radio.Play("tx.evac.race_home", interrupt: false);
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
        _radio.Play("evac.alert.overload_trip", interrupt: true);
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
        _interactables.SetTelegraphProgress(active: true, 0f);
        QueueHint("EVAC_HINT_HOLD_TELEGRAPH");
    }

    private void ResetTelegraphHold()
    {
        if (_telegraphHoldSeconds <= 0f && !_broadcastAudioStarted) return;
        _telegraphHoldSeconds = 0f;
        _broadcastAudioStarted = false;
        _radio.Stop();
        _station.SetTowerGridPower(0.35f, 0.72f);
        _interactables.SetTelegraphProgress(active: true, 0f);
    }

    private void CompleteBroadcast()
    {
        _journal.RecordFact(FactWarningSent, "watch-04.telegraph", _station.Clock.StoryMinuteOfDay);
        _interactables.SetTelegraphProgress(active: false, 1f);
        _station.SetTowerGridPower(0f, 0f);
        _station.SetBeaconPowered(false);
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
            _radio.Play("evac.alert.anomaly_detected", interrupt: false);
        }
        if (!_bearingLostAlerted && interference >= BearingLostThreshold)
        {
            _bearingLostAlerted = true;
            _radio.Play("evac.alert.bearing_lost", interrupt: false);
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

    private void QueueHint(string key) => HintRequested?.Invoke(UiText.Label(key));

    public override void _ExitTree()
    {
        HintRequested = null;
        EpilogueTriggered = null;
        if (IsInstanceValid(_player)) _player.DetachEvacuation(this);
        if (IsInstanceValid(_voyage)) _voyage.SavedStateRestored -= SyncFromSavedJournal;
        if (_interactables != null)
        {
            _interactables.DieselOperated -= OnDieselOperated;
            _interactables.Dispose();
            _interactables = null;
        }
        _station = null;
        _player = null;
        _voyage = null;
        _journal = null;
    }
}
