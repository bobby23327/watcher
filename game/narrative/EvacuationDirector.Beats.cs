#nullable enable
using System;
using Godot;

internal sealed partial class EvacuationDirector
{
    private static readonly Vector2 OpeningStartChart = new(-420f, 680f);
    private static readonly Vector2 LegacyChart = new(-1120f, 860f);
    private static readonly Vector2 KittiwakeChart = new(0f, 1660f);
    private static readonly Vector2 SpitChart = new(860f, 140f);

    private const float DebrisSightDistanceMeters = 90f;
    private const float SkuaFirstApproachMeters = 440f;
    private const float HelmDockTipMeters = 210f;
    private const float LegacyApproachMeters = 240f;
    private const float LegacyTipMeters = 220f;
    private const float KittiwakeApproachMeters = 260f;
    private const float KittiwakeTipMeters = 240f;
    private const float SpitApproachMeters = 220f;
    private const float SpitTipMeters = 210f;
    private const float WallPressureMeters = 6000f;
    private const float SkuaUrgentMeters = 700f;
    private const float HarbourFlickerMeters = 260f;
    private const float RadioRepeatTimeoutSeconds = 180f;
    private const float PostSilenceSighDelay = 0.4f;
    private const float PostSilenceVoiceDelay = 1.0f;

    private EvacuationSideHints _hints = null!;
    private KeeperVocalSfx _vocalSfx = null!;
    private EvacuationSelfTalk _selfTalk = null!;

    private bool _debrisSighted, _debrisHitPlayed, _skuaFirstPlayed;
    private bool _legacyApproached, _legacyBridgePlayed, _kittiwakeApproached, _spitApproached;
    private bool _wallPressurePlayed, _skuaMidScheduled, _skuaMidPlayed;
    private bool _skuaUrgentPlayed, _harbourFlickerPlayed, _needLanternPlayed, _telegraphReadyPlayed;
    private bool _rdfVoicePlayed, _beaconCycled, _helmPanelUsed;
    private bool _postSilencePending, _postSighPlayed;
    private float _openingElapsed, _retrievePilotElapsed, _racePilotElapsed, _blackoutOnFootElapsed;
    private float _skuaMidDelay, _act2IdleElapsed, _logbookTipDelay, _postSilenceElapsed;
    private bool _logbookTipArmed;

    internal KeeperVocalSfx VocalSfx => _vocalSfx;
    internal event Action<SideNoticeKind, string>? SideNoticeRequested;

    private void InitializeAudioAndHints()
    {
        _hints = new EvacuationSideHints(PublishSideNotice);
        _vocalSfx = new KeeperVocalSfx { Name = "KeeperVocalSfx" };
        AddChild(_vocalSfx);
        _vocalSfx.Bind(_station.Audio);
        _selfTalk = new EvacuationSelfTalk(_station, _player, _voyage, _vocalSfx, () => Phase, OnOpeningDebrisHit,
            _hints.EmitTip, OnHazardStoryTransmission);
        _voyage.BeaconCycled += OnBeaconCycled;
        _voyage.HelmPanelUsed += OnHelmPanelUsed;
    }

    private void DisposeAudioAndHints()
    {
        SideNoticeRequested = null;
        if (IsInstanceValid(_voyage))
        {
            _voyage.BeaconCycled -= OnBeaconCycled;
            _voyage.HelmPanelUsed -= OnHelmPanelUsed;
        }
        _selfTalk?.Dispose();
        _selfTalk = null!;
    }

    private void PublishSideNotice(SideNoticeKind kind, string text) =>
        SideNoticeRequested?.Invoke(kind, text);

    private void OnBeaconCycled() => _beaconCycled = true;
    private void OnHelmPanelUsed() => _helmPanelUsed = true;

    private void OnOpeningDebrisHit()
    {
        if (_debrisHitPlayed) return;
        _debrisHitPlayed = true;
        _selfTalk.PlayTsk();
        _radio.Play("evac.act0.debris_hit", interrupt: false);
    }

    private void OnHazardStoryTransmission(string transmissionId) =>
        _radio.Play(transmissionId, interrupt: false);

    private void StepDynamicBeats(float dt)
    {
        if (_gameplayStarted && Phase != EvacuationPhase.Epilogue)
            _selfTalk?.Step(dt, _player.HasControlInput, IsDialogueBusy);
        if (_postSilencePending) StepPostBlackoutSilence(dt);
        if (!_gameplayStarted || Phase is EvacuationPhase.Epilogue or EvacuationPhase.FreeRoam) return;
        StepLogbookTip(dt);
        switch (Phase)
        {
            case EvacuationPhase.OffshoreEscape: StepOffshoreBeats(dt); break;
            case EvacuationPhase.WakeLanternLever:
                if (!_player.Piloting) _hints.EmitTip("EVAC_TIP_ONFOOT_INTERACT");
                break;
            case EvacuationPhase.RetrieveCores: StepAct2Beats(dt); break;
            case EvacuationPhase.RaceToWatch: StepAct3Beats(dt); break;
            case EvacuationPhase.BlackoutBypass: StepBlackoutBeats(dt); break;
            case EvacuationPhase.OverloadBroadcast: StepTelegraphBeats(); break;
        }
    }

    private void StepPostBlackoutSilence(float dt)
    {
        _postSilenceElapsed += dt;
        if (!_postSighPlayed && _postSilenceElapsed >= PostSilenceSighDelay)
        {
            _postSighPlayed = true;
            _selfTalk.PlayEndExhaustedSigh();
        }
        if (_postSilenceElapsed < PostSilenceVoiceDelay) return;
        _radio.Play("evac.act4.post_silence", interrupt: true);
        _postSilencePending = false;
        SyncDialogueBusy();
    }

    private void StepLogbookTip(float dt)
    {
        if (!_logbookTipArmed) return;
        _logbookTipDelay += dt;
        if (_logbookTipDelay < 10f || _player.InspectingHooks) return;
        _logbookTipArmed = false;
        _hints.EmitTip("EVAC_TIP_LOGBOOK_OPEN");
    }

    private void StepOffshoreBeats(float dt)
    {
        _openingElapsed += dt;
        if (_openingElapsed >= 4f && _player.Piloting && _player.ShowButtonHints)
            _hints.EmitTip("EVAC_TIP_BOAT_STEER");
        Vector2 pos = PlayerChartXz();
        if (!_debrisSighted && pos.DistanceTo(OpeningStartChart) >= DebrisSightDistanceMeters)
        {
            _debrisSighted = true;
            _radio.Play("evac.act0.debris_sight", interrupt: false);
        }
        float watchDist = pos.Length();
        if (!_skuaFirstPlayed && watchDist <= SkuaFirstApproachMeters)
        {
            _skuaFirstPlayed = true;
            _radio.Play("evac.act0.skua_first", interrupt: false);
        }
        if (!_helmPanelUsed && _player.Piloting && watchDist <= HelmDockTipMeters)
            _hints.EmitTip("EVAC_TIP_HELM_DOCK");
    }

    private void StepAct2Beats(float dt)
    {
        StepAct2GuidanceTimers(dt);
        StepAct2IslandApproaches();
        if (!_wallPressurePlayed && _station.Ocean.CloudWallActive &&
            _station.Ocean.CloudWallDistanceAt(_station.GlobalPosition) <= WallPressureMeters)
        {
            _wallPressurePlayed = true;
            TransitionMusicWithCheckpoint(EvacuationMusicStage.Stage3ClosingStorm, Stage3FadeSeconds);
            _radio.Play("evac.act2.wall_pressure", interrupt: false);
        }
        if (_player.Piloting && !_voyage.WiperActive && !_voyage.Boat.Panel.Powered &&
            EvacuationSelfTalk.ShouldSuggestStormHelmGear(
                _station.Clock.Daylight.SunDirection.Y, _station.Ocean.SampleAt(_player.GlobalPosition).RainRate))
            _hints.EmitTip("EVAC_TIP_STORM_HELM_GEAR");
    }

    private void StepAct2GuidanceTimers(float dt)
    {
        if (_player.Piloting && !_beaconCycled)
        {
            _retrievePilotElapsed += dt;
            if (_retrievePilotElapsed >= 15f) _hints.EmitTip("EVAC_TIP_RDF_BEACON");
            if (!_rdfVoicePlayed && _retrievePilotElapsed >= 25f)
            {
                _rdfVoicePlayed = true;
                _radio.Play("evac.act1.rdf_hint", interrupt: false);
            }
        }
        if (_skuaMidScheduled && !_skuaMidPlayed && _player.Piloting)
        {
            _skuaMidDelay += dt;
            if (_skuaMidDelay >= 25f)
            {
                _skuaMidPlayed = true;
                _radio.Play("evac.act2.skua_mid", interrupt: false);
            }
        }
        _act2IdleElapsed = Mathf.Min(RadioRepeatTimeoutSeconds, _act2IdleElapsed + dt);
        if (_act2IdleElapsed >= RadioRepeatTimeoutSeconds && !IsDialogueBusy && !_station.Audio.StationReceptionActive)
        {
            _act2IdleElapsed = 0f;
            _radio.Play("evac.sys.radio_check_repeat", interrupt: false);
        }
    }

    private void StepAct2IslandApproaches()
    {
        Vector2 pos = PlayerChartXz();
        if (!_journal.Contains(FactCoreLegacy))
        {
            float d = pos.DistanceTo(LegacyChart);
            if (!_legacyApproached && d <= LegacyApproachMeters) { _legacyApproached = true; _radio.Play("evac.act2.legacy_approach", interrupt: false); }
            if (d <= LegacyTipMeters) _hints.EmitTip("EVAC_TIP_LEGACY_SITE");
            if (!_legacyBridgePlayed && !_player.Piloting && d <= 95f && _player.GlobalPosition.Y >= 5.5f)
            {
                _legacyBridgePlayed = true;
                _radio.Play("evac.act2.legacy_bridge", interrupt: false);
            }
        }
        if (!_journal.Contains(FactCoreKittiwake))
        {
            float d = pos.DistanceTo(KittiwakeChart);
            if (!_kittiwakeApproached && d <= KittiwakeApproachMeters) { _kittiwakeApproached = true; _radio.Play("evac.act2.kittiwake_approach", interrupt: false); }
            if (d <= KittiwakeTipMeters) _hints.EmitTip("EVAC_TIP_KITTIWAKE_SITE");
        }
        if (!_journal.Contains(FactCoreSpit))
        {
            float d = pos.DistanceTo(SpitChart);
            if (!_spitApproached && d <= SpitApproachMeters) { _spitApproached = true; _radio.Play("evac.act2.spit_approach", interrupt: false); }
            if (d <= SpitTipMeters) _hints.EmitTip("EVAC_TIP_SPIT_SOUNDING");
        }
    }

    private void StepAct3Beats(float dt)
    {
        if (_player.Piloting)
        {
            _racePilotElapsed += dt;
            if (_racePilotElapsed >= 3f) _hints.EmitTip("EVAC_TIP_RACE_RETURN");
        }
        float watchDist = DistanceToWatchMeters();
        if (!_skuaUrgentPlayed && watchDist <= SkuaUrgentMeters)
        {
            _skuaUrgentPlayed = true;
            _radio.Play("evac.act3.skua_urgent", interrupt: false);
        }
        if (!_harbourFlickerPlayed && watchDist <= HarbourFlickerMeters)
        {
            _harbourFlickerPlayed = true;
            _radio.Play("evac.act3.harbour_flicker", interrupt: true);
        }
    }

    private void StepBlackoutBeats(float dt)
    {
        if (_player.Piloting || IsPlayerLanternLit() || !_selfTalk.IsDarkForBlackout)
        {
            _blackoutOnFootElapsed = 0f;
            return;
        }
        _blackoutOnFootElapsed += dt;
        if (_blackoutOnFootElapsed < 3f) return;
        _hints.EmitTip("EVAC_TIP_USE_LANTERN");
        if (!_needLanternPlayed)
        {
            _needLanternPlayed = true;
            _radio.Play("evac.act4.need_lantern", interrupt: false);
        }
    }

    private void StepTelegraphBeats()
    {
        if (_broadcastAudioStarted || !CanContinueTelegraph()) return;
        _hints.EmitTip("EVAC_TIP_TELEGRAPH_HOLD");
        if (!_telegraphReadyPlayed)
        {
            _telegraphReadyPlayed = true;
            _radio.Play("evac.act4.telegraph_ready", interrupt: false);
        }
    }

    private void ResetBeatsForRestoredPhase()
    {
        bool offshore = Phase == EvacuationPhase.OffshoreEscape;
        if (offshore)
        {
            _debrisSighted = false;
            _debrisHitPlayed = false;
            _skuaFirstPlayed = false;
            _openingElapsed = 0f;
        }
        _legacyApproached = _journal.Contains(FactCoreLegacy);
        _legacyBridgePlayed = _legacyApproached;
        _kittiwakeApproached = _journal.Contains(FactCoreKittiwake);
        _spitApproached = _journal.Contains(FactCoreSpit);
        int cores = CountCollectedCores();
        bool wallPressured = _station.Ocean.CloudWallActive &&
            _station.Ocean.CloudWallDistanceAt(_station.GlobalPosition) <= WallPressureMeters;
        _wallPressurePlayed = Phase != EvacuationPhase.RetrieveCores || wallPressured;
        _skuaMidScheduled = Phase == EvacuationPhase.RetrieveCores && cores == 1;
        _skuaMidPlayed = cores >= 2;
        _skuaMidDelay = 0f;
        _act2IdleElapsed = 0f;
        _retrievePilotElapsed = 0f;
        _skuaUrgentPlayed = Phase != EvacuationPhase.RaceToWatch;
        _harbourFlickerPlayed = Phase != EvacuationPhase.RaceToWatch;
        _racePilotElapsed = 0f;
        _needLanternPlayed = false;
        _blackoutOnFootElapsed = 0f;
        _telegraphReadyPlayed = false;
        _logbookTipArmed = false;
        _logbookTipDelay = 0f;
        _selfTalk?.ResetHazardBeats(Phase, cores);
    }

    private void SyncMusicForCurrentPhase(float fadeSeconds)
    {
        if (_music == null) return;
        if (Phase == EvacuationPhase.FreeRoam)
        {
            if (!_music.IsFreeRoamActive) _music.EnterFreeRoam(fadeSeconds);
            return;
        }
        bool wallPressured = _station.Ocean.CloudWallActive &&
            _station.Ocean.CloudWallDistanceAt(_station.GlobalPosition) <= WallPressureMeters;
        var stage = Phase switch
        {
            EvacuationPhase.OffshoreEscape or EvacuationPhase.WakeLanternLever or EvacuationPhase.WakeHarbourDiesel =>
                EvacuationMusicStage.Stage1DarkHarbour,
            EvacuationPhase.RetrieveCores =>
                CountCollectedCores() >= 2 || wallPressured
                    ? EvacuationMusicStage.Stage3ClosingStorm
                    : EvacuationMusicStage.Stage2MidnightVoyage,
            EvacuationPhase.RaceToWatch => EvacuationMusicStage.Stage4RaceToWatch,
            EvacuationPhase.BlackoutBypass or EvacuationPhase.OverloadBroadcast => EvacuationMusicStage.Stage5BlackoutEightSeconds,
            EvacuationPhase.Epilogue => EvacuationMusicStage.Silence,
            _ => EvacuationMusicStage.Silence,
        };
        if (_music.HasPendingStage && _music.PendingStage == stage) return;
        _music.TransitionTo(stage, fadeSeconds);
    }

    private void StepFreeRoamMusic(float dt)
    {
        if (_music == null || !_gameplayStarted) return;
        var ocean = _station.Ocean;
        var air = ocean.SampleAt(_player.GlobalPosition);
        bool wallActive = ocean.CloudWallActive;
        float wallCover = wallActive ? ocean.CloudWallCoverAt(_player.GlobalPosition) : 0f;
        float wallDist = wallActive ? ocean.CloudWallDistanceAt(_station.GlobalPosition) : float.PositiveInfinity;
        if (_music.StepFreeRoamWeather(dt, ocean.Sea.WaveRmsMeters, air.WindSpeed, wallActive, wallCover, wallDist))
            _voyage.RequestPhaseCheckpoint();
    }

    private Vector2 PlayerChartXz()
    {
        var chart = _voyage.GlobalPlayerPosition;
        return new Vector2((float)chart.X, (float)chart.Z);
    }

    private static string IslandCoreTransmission(string factId) => factId switch
    {
        FactCoreLegacy => "evac.act2.legacy_core",
        FactCoreKittiwake => "evac.act2.kittiwake_core",
        FactCoreSpit => "evac.act2.spit_core",
        _ => throw new ArgumentOutOfRangeException(nameof(factId), factId, null),
    };
}
