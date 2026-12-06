#nullable enable
using System;
using Godot;
using Watcher.Domain.Keeper;

internal sealed partial class EvacuationSelfTalk : IDisposable
{
    private const float HighTension = 0.65f;
    private const float WaveSlamMinStrength = 0.35f;
    private const float BilgeWarnLiters = 26f;
    private const float ShallowDepthMeters = 2.4f;
    private const float GroundingDepthMeters = 1.35f;
    private const float SquallWindMetersPerSecond = 11.5f;
    private const float DeadCalmWaveRms = 0.22f;
    private const float DeadCalmWind = 2.2f;
    private const float SprintRecoverSeconds = 3.5f;
    private const float SwimShiverSeconds = 5.0f;
    private const float SolitudeCruiseSeconds = 95.0f;
    private const float CloudWallRemarkMeters = 3500f;
    private const float ShallowWadeMinMeters = 0.06f;
    private const float ShallowWadeMaxMeters = 0.65f;
    private const float GroundScrubThreshold = 0.15f;

    private readonly WatchStation _station;
    private readonly PatrolPlayer _player;
    private readonly VoyageRuntime _voyage;
    private readonly KeeperVocalSfx _sfx;
    private readonly Func<EvacuationPhase> _phase;
    private readonly Action _onDebrisImpact;
    private readonly Action<string, bool>? _emitTip;
    private readonly Action<string>? _playStoryTransmission;
    private readonly Callable _shelterCallable;

    private SurveyWalker.Medium _lastMedium;
    private VoyageBoatFaultStage _lastFaultStage;
    private BoatEngineMode _lastEngineMode;
    private float _lastHealth;
    private float _sprintElapsed;
    private float _swimElapsed;
    private float _cruiseElapsed;
    private float _climbRungAccumulator;
    private float _lastClimbPhase;
    private bool _statePrimed;
    private bool _sheltered;
    private bool _wasSquall;
    private bool _wasDark;
    private bool _wasLanternLit;
    private bool _wasPushingDoor;
    private bool _wasWading;
    private bool _wasScrubbing;
    private bool _disposed;

    internal bool IsDarkForBlackout => IsDarkForBlackoutLantern(SampleLightEnvironment());

    internal EvacuationSelfTalk(WatchStation station, PatrolPlayer player, VoyageRuntime voyage,
        KeeperVocalSfx sfx, Func<EvacuationPhase> phase, Action onDebrisImpact,
        Action<string, bool>? emitTip = null, Action<string>? playStoryTransmission = null)
    {
        _station = station;
        _player = player;
        _voyage = voyage;
        _sfx = sfx;
        _phase = phase;
        _onDebrisImpact = onDebrisImpact;
        _emitTip = emitTip;
        _playStoryTransmission = playStoryTransmission;
        _lastMedium = player.CurrentMedium;
        _lastHealth = player.Vitals.Health;
        _lastFaultStage = voyage.Boat.HazardFault.Stage;
        _lastEngineMode = voyage.Boat.Engine.Mode;
        _shelterCallable = Callable.From<bool>(OnShelterChanged);

        _station.Connect(WatchStation.SignalName.ShelterChanged, _shelterCallable);
        _station.Audio.ThunderAccented += OnThunderAccented;
        _player.Vitals.HealthChanged += OnHealthChanged;
        _player.Landed += OnLanded;
        _voyage.Boat.Feedback.ImpactPlayed += OnBoatImpact;
        _voyage.Boat.Grounded += OnBoatGrounded;
        _voyage.AnchorChanged += OnAnchorChanged;
        _voyage.SoundingMeasured += OnSoundingMeasured;
        _voyage.PunchClockSaved += OnPunchClockSaved;
        _voyage.KeeperRested += OnKeeperRested;
        RustedBox.AnyBoxOpened += OnRustedBoxOpened;
        BindHazards();
    }

    internal void Step(float delta, bool gameplayActive, bool radioBusy)
    {
        if (_disposed || !gameplayActive) return;
        if (!_statePrimed) { PrimeState(); return; }
        var tension = EffectiveTension();
        var air = _station.Ocean.SampleAt(_player.GlobalPosition);
        _sfx.StepBreathing(delta, tension.Level, _player.Vitals.Health, _sheltered);
        StepBodyMotion(delta, tension, air.WindSpeed);
        StepWater(delta);
        StepBoatState(delta, tension, radioBusy);
        StepEnvironment(tension, air);
        StepHazards(delta, tension, radioBusy);
    }

    internal void PlayStoryEffort(bool heavy) =>
        _sfx.TryPlay(heavy ? "sfx.keeper.effort_heavy_tense" : "sfx.keeper.effort_pull_heavy_normal");

    internal void PlaySteelBreath() => _sfx.TryPlay("sfx.keeper.exhale_steel_tense", volumeDb: -10f);
    internal void PlayBlackoutFlinch() => _sfx.TryPlay("sfx.keeper.flinch_thunder_arc_tense", volumeDb: -7f);
    internal void PlayEndExhaustedSigh() => _sfx.TryPlay("sfx.keeper.exhausted_sigh_end", volumeDb: -9f);
    internal void PlayTsk() => _sfx.TryPlay("sfx.keeper.tsk_frustration_tense", volumeDb: -8f);
    internal void PlayAckHum() => _sfx.TryPlay("sfx.keeper.hum_ack_normal", volumeDb: -12f);

    private void PrimeState()
    {
        _statePrimed = true;
        _sheltered = _station.Exposure.Sample(_player.Lens.GlobalPosition).Sheltered;
        var air = _station.Ocean.SampleAt(_player.GlobalPosition);
        _wasSquall = !_sheltered && air.WindSpeed >= SquallWindMetersPerSecond;
        _wasDark = SampleLightEnvironment().IsDark;
        _wasLanternLit = IsLanternLit();
        _wasPushingDoor = _player.PushingDoor;
        _wasWading = false;
        _wasScrubbing = _player.Piloting && _voyage.Boat.GroundScrubStrength >= GroundScrubThreshold;
        _lastMedium = _player.CurrentMedium;
        _lastHealth = _player.Vitals.Health;
        _lastFaultStage = _voyage.Boat.HazardFault.Stage;
        _lastEngineMode = _voyage.Boat.Engine.Mode;
    }

    private TensionReading EffectiveTension()
    {
        var current = _player.Vitals.Tension.Current;
        var phase = _phase();
        bool storyTense = phase is EvacuationPhase.RaceToWatch or EvacuationPhase.BlackoutBypass or EvacuationPhase.OverloadBroadcast;
        bool stormTense = _station.Ocean.Sea.WaveRmsMeters >= 1.05f ||
            (_station.Ocean.CloudWallActive && _station.Ocean.CloudWallCoverAt(_player.GlobalPosition) >= 0.45f);
        if (!storyTense && !stormTense) return current;
        var source = current.DominantSource == TensionSource.Injury ? TensionSource.Injury : TensionSource.Story;
        return new TensionReading(Mathf.Max(current.Level, 0.85f), source);
    }

    private LightEnvironment SampleLightEnvironment()
    {
        float wallCover = _station.Ocean.CloudWallActive ? _station.Ocean.CloudWallCoverAt(_player.GlobalPosition) : 0f;
        return new LightEnvironment(
            SunElevation: _station.Clock.Daylight.SunDirection.Y,
            CloudWallCover: wallCover,
            CloudWallActive: _station.Ocean.CloudWallActive,
            Sheltered: _sheltered,
            TowerBasePower: _station.TowerGridPower.BasePower,
            BeaconPowered: _station.BeaconPowered,
            Phase: _phase());
    }

    private bool IsLanternLit() =>
        _player.Hands.GetHeld(KeeperHand.Left) is HurricaneLanternItem { Lit: true } ||
        _player.Hands.GetHeld(KeeperHand.Right) is HurricaneLanternItem { Lit: true };

    private bool IsStandingOnBoat()
    {
        Vector3 feet = _player.GlobalPosition;
        return _voyage.Boat.SupportsDeckStance(feet) ||
            (_voyage.Boat.WithinDeckContactRange(feet) && _player.HasCurrentFloor &&
             FootContacts.TryFloor(_player, out var floor) && floor.Collider == _voyage.Boat);
    }

    private void StepBodyMotion(float delta, TensionReading tension, float windSpeed)
    {
        if (_player.CurrentMovement == PatrolPlayer.Movement.Sprinting) _sprintElapsed += delta;
        else if (_sprintElapsed >= SprintRecoverSeconds)
        {
            _sprintElapsed = 0f;
            _sfx.TryPlay(IsTense(tension) ? "sfx.keeper.breath_sprint_pant_tense" : "sfx.keeper.breath_exert_recover_normal");
        }
        else _sprintElapsed = 0f;

        if (_player.IsClimbing) StepClimbing(tension);
        else _climbRungAccumulator = 0f;

        bool pushing = _player.PushingDoor;
        if (pushing && !_wasPushingDoor)
        {
            _sfx.TryPlay(IsTense(tension) ? "sfx.keeper.effort_heavy_tense" : "sfx.keeper.effort_light_normal");
            EmitLineIfAny(PlayerRemarkKind.PhysicalExertion, SelectDoorPushKey(IsTense(tension), windSpeed));
        }
        _wasPushingDoor = pushing;
    }

    private void StepClimbing(TensionReading tension)
    {
        float phase = _player.InterpolatedClimbPhase;
        float diff = Mathf.Abs(phase - _lastClimbPhase);
        _lastClimbPhase = phase;
        if (diff > 0.5f) diff = 1f - diff;
        _climbRungAccumulator += diff;
        if (_climbRungAccumulator < 2.2f) return;
        _climbRungAccumulator = 0f;
        _sfx.TryPlay(IsTense(tension) ? "sfx.keeper.effort_climb_rung_tense" : "sfx.keeper.effort_climb_rung_normal", volumeDb: -12f);
        EmitLine(PlayerRemarkKind.PhysicalExertion, SelectClimbKey(IsTense(tension)));
    }

    private void StepWater(float delta)
    {
        var medium = _player.CurrentMedium;
        if (medium != _lastMedium)
        {
            if (_lastMedium == SurveyWalker.Medium.Land && medium != SurveyWalker.Medium.Land)
            {
                _sfx.TryPlay("sfx.keeper.water_plunge_gasp", volumeDb: -7f);
                EmitLine(PlayerRemarkKind.WaterCold, KeyWaterPlungeCold);
                HandleSwimBoardTip();
            }
            else if (_lastMedium != SurveyWalker.Medium.Land && medium == SurveyWalker.Medium.Land && IsStandingOnBoat())
            {
                _sfx.TryPlay("sfx.keeper.exhale_relief_normal", volumeDb: -11f);
                EmitLine(PlayerRemarkKind.FieldGear, KeyFieldGearBackOnDeck);
            }
            else if (_lastMedium == SurveyWalker.Medium.Diving && medium == SurveyWalker.Medium.Surface)
            {
                _sfx.TryPlay("sfx.keeper.water_resurface_cough", volumeDb: -7f);
            }
            _lastMedium = medium;
        }
        if (medium != SurveyWalker.Medium.Land)
        {
            _swimElapsed += delta;
            if (_swimElapsed >= SwimShiverSeconds)
            {
                _swimElapsed = 0f;
                _sfx.TryPlay("sfx.keeper.cold_shiver_tense", volumeDb: -10f);
                EmitLine(PlayerRemarkKind.WaterCold, KeyWaterStiff);
            }
            _wasWading = false;
            return;
        }
        _swimElapsed = 0f;
        StepShallowWade();
    }

    private void StepShallowWade()
    {
        var candidates = SelectShallowWadeKeys(_player.Piloting, _sheltered, IsStandingOnBoat());
        if (candidates.IsEmpty) { _wasWading = false; return; }
        Vector3 pos = _player.GlobalPosition;
        float submergence = _station.Ocean.Sea.SampleVoyageHeight(new(pos.X, pos.Z)) - pos.Y;
        bool wading = submergence >= ShallowWadeMinMeters && submergence <= ShallowWadeMaxMeters;
        if (wading && !_wasWading)
        {
            _sfx.TryPlay("sfx.keeper.water_wade_cold_normal", volumeDb: -11f);
            EmitFrom(PlayerRemarkKind.WaterCold, candidates);
        }
        _wasWading = wading;
    }

    private void StepBoatState(float delta, TensionReading tension, bool radioBusy)
    {
        var fault = _voyage.Boat.HazardFault.Stage;
        if (_player.Piloting && fault == VoyageBoatFaultStage.Stalled && _lastFaultStage != VoyageBoatFaultStage.Stalled)
        {
            _sfx.TryPlay("sfx.keeper.tsk_frustration_tense", volumeDb: -8f);
            EmitLine(PlayerRemarkKind.EngineStall, SelectEngineStallKey());
        }
        _lastFaultStage = fault;

        var engineMode = _voyage.Boat.Engine.Mode;
        if (engineMode == BoatEngineMode.Running && _lastEngineMode == BoatEngineMode.Off && _player.Piloting)
            EmitFrom(PlayerRemarkKind.EngineStall, SelectEngineStartKeys(IsTense(tension)));
        _lastEngineMode = engineMode;

        if (_player.Piloting)
            EmitFromIfAny(PlayerRemarkKind.BilgeWater, SelectBilgeKeys(_voyage.BilgeLiters, _voyage.BilgePumpRunning, IsTense(tension)));

        bool scrubbing = _player.Piloting && _voyage.Boat.GroundScrubStrength >= GroundScrubThreshold;
        if (scrubbing && !_wasScrubbing)
        {
            _sfx.TryPlay("sfx.keeper.tsk_frustration_tense", volumeDb: -8f);
            EmitLine(PlayerRemarkKind.ShallowWater, SelectBottomScrapeKey());
        }
        _wasScrubbing = scrubbing;

        if (_player.Piloting && !radioBusy && _voyage.Boat.VelocityXZ.LengthSquared() > 4f)
        {
            _cruiseElapsed += delta;
            if (_cruiseElapsed >= SolitudeCruiseSeconds)
            {
                _cruiseElapsed = 0f;
                Emit(PlayerRemarkKind.SolitudeDuty, tension);
            }
        }
        else _cruiseElapsed = 0f;
    }

    private void StepEnvironment(TensionReading tension, AirConditions air)
    {
        float wind = air.WindSpeed;
        bool squall = !_sheltered && wind >= SquallWindMetersPerSecond;
        if (squall && !_wasSquall)
            EmitFromIfAny(PlayerRemarkKind.WeatherShift,
                SelectWeatherShiftKeys(wind, air.RainRate, _sheltered, _player.Piloting, IsTense(tension)));
        _wasSquall = squall;

        if (_player.Piloting && _station.Ocean.Sea.WaveRmsMeters <= DeadCalmWaveRms && wind <= DeadCalmWind)
            Emit(PlayerRemarkKind.DeadCalm, tension);

        if (!_sheltered && _station.Ocean.CloudWallActive &&
            (_station.Ocean.CloudWallDistanceAt(_player.GlobalPosition) <= CloudWallRemarkMeters ||
             _station.Ocean.CloudWallCoverAt(_player.GlobalPosition) >= 0.25f))
            Emit(PlayerRemarkKind.CloudWall, tension);

        var light = SampleLightEnvironment();
        bool lanternLit = IsLanternLit();
        if (light.IsDark && !_wasDark)
            EmitFromIfAny(PlayerRemarkKind.DarknessLight,
                SelectDarknessOnsetKeys(light, lanternLit, _voyage.Boat.Panel.Powered, _player.Piloting, IsTense(tension)));
        _wasDark = light.IsDark;

        if (lanternLit && !_wasLanternLit)
            EmitLineIfAny(PlayerRemarkKind.DarknessLight, SelectLanternLitKey(light, _player.Piloting));
        _wasLanternLit = lanternLit;

        if (!_sheltered && wind >= 6f && _player.CurrentMedium == SurveyWalker.Medium.Land)
            _sfx.TryPlay("sfx.keeper.cold_exhale_normal", volumeDb: -15f);
    }

    private void OnBoatImpact(float strength)
    {
        if (!_player.Piloting) return;
        if (_phase() == EvacuationPhase.OffshoreEscape && _voyage.OpeningDebrisActive && strength >= 0.25f)
            _onDebrisImpact();
        var tension = EffectiveTension();
        if (strength < WaveSlamMinStrength)
        {
            if (strength >= 0.12f && !IsTense(tension)) _sfx.TryPlay("sfx.keeper.startle_mild_normal", volumeDb: -13f);
            return;
        }
        _sfx.TryPlay(IsTense(tension) ? "sfx.keeper.effort_helm_brace" : "sfx.keeper.effort_light_normal", volumeDb: -8f);
        Emit(PlayerRemarkKind.WaveSlam, tension);
    }

    private void OnBoatGrounded()
    {
        if (!_player.Piloting) return;
        _sfx.TryPlay("sfx.keeper.tsk_frustration_tense", volumeDb: -8f);
        EmitLine(PlayerRemarkKind.ShallowWater, SelectBottomScrapeKey());
    }

    private void OnRustedBoxOpened()
    {
        var tension = EffectiveTension();
        _sfx.TryPlay(IsTense(tension) ? "sfx.keeper.effort_heavy_tense" : "sfx.keeper.effort_pull_heavy_normal", volumeDb: -9f);
        EmitLine(PlayerRemarkKind.PhysicalExertion, SelectRustedBoxKey());
    }

    private void OnAnchorChanged(bool lowered)
    {
        var tension = EffectiveTension();
        float wind = _station.Ocean.SampleAt(_player.GlobalPosition).WindSpeed;
        _sfx.TryPlay(IsTense(tension) ? "sfx.keeper.effort_heavy_tense" : "sfx.keeper.effort_pull_heavy_normal", volumeDb: -10f);
        EmitLine(PlayerRemarkKind.AnchorOp, SelectAnchorKey(lowered, IsTense(tension), wind));
    }

    private void OnSoundingMeasured(float depth)
    {
        if (TryHandleFalseBottomSounding()) return;
        var candidates = SelectSoundingKeys(depth);
        if (candidates.IsEmpty) return;
        if (depth <= GroundingDepthMeters) _sfx.TryPlay("sfx.keeper.tsk_frustration_tense", volumeDb: -8f);
        EmitFrom(PlayerRemarkKind.ShallowWater, candidates);
    }

    private void OnThunderAccented(float strength)
    {
        if (strength < 0.15f) return;
        var tension = EffectiveTension();
        if (strength < 0.35f)
        {
            if (!IsTense(tension)) _sfx.TryPlay("sfx.keeper.startle_mild_normal", volumeDb: -13f);
            return;
        }
        var effective = strength >= 0.65f
            ? new TensionReading(Mathf.Max(tension.Level, 0.85f), TensionSource.Story)
            : tension;
        if (strength >= 0.65f) _sfx.TryPlay("sfx.keeper.flinch_thunder_arc_tense", volumeDb: -7f);
        Emit(PlayerRemarkKind.NearThunder, effective);
    }

    private void OnShelterChanged(bool sheltered)
    {
        bool entered = sheltered && !_sheltered;
        _sheltered = sheltered;
        if (!_statePrimed || !entered) return;
        var tension = EffectiveTension();
        var air = _station.Ocean.SampleAt(_player.GlobalPosition);
        var candidates = SelectShelterEntryKeys(air.WindSpeed, air.RainRate, IsTense(tension));
        if (candidates.IsEmpty) return;
        _sfx.TryPlay(IsTense(tension) ? "sfx.keeper.breath_sprint_pant_tense" : "sfx.keeper.exhale_relief_normal", volumeDb: -11f);
        EmitFrom(PlayerRemarkKind.ShelterTransition, candidates);
    }

    private void OnHealthChanged(float health)
    {
        float drop = _lastHealth - health;
        _lastHealth = health;
        if (drop < -0.5f && _player.Vitals.LastChangeReason == HealthChangeReason.Treatment)
        {
            _healedOrRestedBefore = true;
            _sfx.TryPlay("sfx.keeper.exhale_relief_normal", volumeDb: -11f);
            EmitLine(PlayerRemarkKind.FieldGear, KeyFieldGearBandage);
            return;
        }
        if (drop <= 0.5f) return;
        if (health <= 0f) { _sfx.TryPlay("sfx.keeper.defeat_collapse", volumeDb: -6f); return; }
        bool heavy = health < 60f || drop >= 18f;
        _sfx.TryPlay(heavy ? "sfx.keeper.hurt_heavy" : "sfx.keeper.hurt_light", volumeDb: -7f);
        EmitFromIfAny(PlayerRemarkKind.InjuryVitals, SelectInjuryKeys(health, drop, _player.Piloting, _player.CurrentMedium));
        if (health < HealInjuryTipHealthThreshold && !_healedOrRestedBefore) EmitTip(TipHealInjury);
    }

    private void OnLanded(float impactSpeed)
    {
        if (impactSpeed >= 2.2f && _player.Vitals.Health >= _lastHealth - 0.1f)
            _sfx.TryPlay("sfx.keeper.land_light_normal", volumeDb: -12f);
    }

    private void OnPunchClockSaved()
    {
        _sfx.TryPlay("sfx.keeper.hum_ack_normal", volumeDb: -12f);
        Emit(PlayerRemarkKind.SolitudeDuty, EffectiveTension());
    }

    private void OnKeeperRested()
    {
        _healedOrRestedBefore = true;
        _sfx.TryPlay("sfx.keeper.exhale_relief_normal", volumeDb: -11f);
        EmitLine(PlayerRemarkKind.SolitudeDuty, SelectRestDutyKey(IsTense(EffectiveTension())));
    }

    private void Emit(PlayerRemarkKind kind, TensionReading tension) => _voyage.Remarks.TryEmit(kind, tension);
    private void EmitLine(PlayerRemarkKind kind, string textKey) => _voyage.Remarks.TryEmitLine(kind, textKey);
    private void EmitFrom(PlayerRemarkKind kind, ReadOnlySpan<string> keys) => _voyage.Remarks.TryEmitFrom(kind, keys);

    private void EmitLineIfAny(PlayerRemarkKind kind, string? textKey)
    {
        if (textKey != null) _voyage.Remarks.TryEmitLine(kind, textKey);
    }

    private void EmitFromIfAny(PlayerRemarkKind kind, ReadOnlySpan<string> keys)
    {
        if (!keys.IsEmpty) _voyage.Remarks.TryEmitFrom(kind, keys);
    }

    private static bool IsTense(TensionReading tension) => tension.Level >= HighTension;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        DisposeHazards();
        if (GodotObject.IsInstanceValid(_station))
        {
            if (_station.IsConnected(WatchStation.SignalName.ShelterChanged, _shelterCallable))
                _station.Disconnect(WatchStation.SignalName.ShelterChanged, _shelterCallable);
            if (GodotObject.IsInstanceValid(_station.Audio)) _station.Audio.ThunderAccented -= OnThunderAccented;
        }
        if (GodotObject.IsInstanceValid(_player))
        {
            _player.Vitals.HealthChanged -= OnHealthChanged;
            _player.Landed -= OnLanded;
        }
        RustedBox.AnyBoxOpened -= OnRustedBoxOpened;
        if (GodotObject.IsInstanceValid(_voyage))
        {
            if (GodotObject.IsInstanceValid(_voyage.Boat))
            {
                _voyage.Boat.Grounded -= OnBoatGrounded;
                if (GodotObject.IsInstanceValid(_voyage.Boat.Feedback))
                    _voyage.Boat.Feedback.ImpactPlayed -= OnBoatImpact;
            }
            _voyage.AnchorChanged -= OnAnchorChanged;
            _voyage.SoundingMeasured -= OnSoundingMeasured;
            _voyage.PunchClockSaved -= OnPunchClockSaved;
            _voyage.KeeperRested -= OnKeeperRested;
        }
    }
}
