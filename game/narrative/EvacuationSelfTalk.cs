#nullable enable
using System;
using Godot;
using Watcher.Domain.Keeper;

internal sealed class EvacuationSelfTalk : IDisposable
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
    private bool _sheltered;
    private bool _wasSquall;
    private bool _wasDark;
    private bool _wasLanternLit;
    private bool _wasPushingDoor;
    private bool _wasWading;
    private bool _wasScrubbing;
    private bool _disposed;

    internal EvacuationSelfTalk(WatchStation station, PatrolPlayer player, VoyageRuntime voyage,
        KeeperVocalSfx sfx, Func<EvacuationPhase> phase, Action onDebrisImpact)
    {
        _station = station;
        _player = player;
        _voyage = voyage;
        _sfx = sfx;
        _phase = phase;
        _onDebrisImpact = onDebrisImpact;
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
        _voyage.SearchlightToggled += OnSearchlightToggled;
        _voyage.PunchClockSaved += OnPunchClockSaved;
        _voyage.KeeperRested += OnKeeperRested;
        RustedBox.AnyBoxOpened += OnRustedBoxOpened;
    }

    internal void Step(float delta, bool gameplayActive, bool radioBusy)
    {
        if (_disposed || !gameplayActive) return;
        var tension = EffectiveTension();
        _sfx.StepBreathing(delta, tension.Level, _player.Vitals.Health, _sheltered);
        StepBodyMotion(delta, tension);
        StepWater(delta, tension);
        StepBoatState(delta, tension, radioBusy);
        StepEnvironment(delta, tension);
    }

    internal void PlayStoryEffort(bool heavy) =>
        _sfx.TryPlay(heavy ? "sfx.keeper.effort_heavy_tense" : "sfx.keeper.effort_pull_heavy_normal");

    internal void PlaySteelBreath() => _sfx.TryPlay("sfx.keeper.exhale_steel_tense", volumeDb: -10f);
    internal void PlayBlackoutFlinch() => _sfx.TryPlay("sfx.keeper.flinch_thunder_arc_tense", volumeDb: -7f);
    internal void PlayEndExhaustedSigh() => _sfx.TryPlay("sfx.keeper.exhausted_sigh_end", volumeDb: -9f);
    internal void PlayTsk() => _sfx.TryPlay("sfx.keeper.tsk_frustration_tense", volumeDb: -8f);
    internal void PlayAckHum() => _sfx.TryPlay("sfx.keeper.hum_ack_normal", volumeDb: -12f);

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

    private void StepBodyMotion(float delta, TensionReading tension)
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
            Emit(PlayerRemarkKind.PhysicalExertion, tension);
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
        Emit(PlayerRemarkKind.PhysicalExertion, tension);
    }

    private void StepWater(float delta, TensionReading tension)
    {
        var medium = _player.CurrentMedium;
        if (medium != _lastMedium)
        {
            if (_lastMedium == SurveyWalker.Medium.Land && medium != SurveyWalker.Medium.Land)
            {
                _sfx.TryPlay("sfx.keeper.water_plunge_gasp", volumeDb: -7f);
                Emit(PlayerRemarkKind.WaterCold, new TensionReading(Mathf.Max(tension.Level, 0.85f), TensionSource.WaterEntry));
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
                Emit(PlayerRemarkKind.WaterCold, new TensionReading(Mathf.Max(tension.Level, 0.85f), TensionSource.WaterEntry));
            }
        }
        else
        {
            _swimElapsed = 0f;
            StepShallowWade(tension);
        }
    }

    private void StepShallowWade(TensionReading tension)
    {
        if (_player.Piloting) { _wasWading = false; return; }
        Vector3 pos = _player.GlobalPosition;
        float submergence = _station.Ocean.Sea.SampleVoyageHeight(new(pos.X, pos.Z)) - pos.Y;
        bool wading = submergence >= ShallowWadeMinMeters && submergence <= ShallowWadeMaxMeters;
        if (wading && !_wasWading)
        {
            _sfx.TryPlay("sfx.keeper.water_wade_cold_normal", volumeDb: -11f);
            Emit(PlayerRemarkKind.WaterCold, tension);
        }
        _wasWading = wading;
    }

    private void StepBoatState(float delta, TensionReading tension, bool radioBusy)
    {
        var fault = _voyage.Boat.HazardFault.Stage;
        if (fault == VoyageBoatFaultStage.Stalled && _lastFaultStage != VoyageBoatFaultStage.Stalled)
        {
            _sfx.TryPlay("sfx.keeper.tsk_frustration_tense", volumeDb: -8f);
            Emit(PlayerRemarkKind.EngineStall, new TensionReading(Mathf.Max(tension.Level, 0.85f), TensionSource.Story));
        }
        _lastFaultStage = fault;

        var engineMode = _voyage.Boat.Engine.Mode;
        if (engineMode == BoatEngineMode.Running && _lastEngineMode == BoatEngineMode.Off && _player.Piloting)
            Emit(PlayerRemarkKind.EngineStall, tension);
        _lastEngineMode = engineMode;

        if (_player.Piloting && _voyage.BilgeLiters >= BilgeWarnLiters)
            Emit(PlayerRemarkKind.BilgeWater, tension);

        bool scrubbing = _player.Piloting && _voyage.Boat.GroundScrubStrength >= GroundScrubThreshold;
        if (scrubbing && !_wasScrubbing)
        {
            _sfx.TryPlay("sfx.keeper.tsk_frustration_tense", volumeDb: -8f);
            Emit(PlayerRemarkKind.ShallowWater, new TensionReading(Mathf.Max(tension.Level, 0.85f), TensionSource.Story));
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

    private void StepEnvironment(float delta, TensionReading tension)
    {
        var air = _station.Ocean.SampleAt(_player.GlobalPosition);
        float wind = air.Velocity.Length();
        bool squall = wind >= SquallWindMetersPerSecond;
        if (squall && !_wasSquall) Emit(PlayerRemarkKind.WeatherShift, tension);
        _wasSquall = squall;

        if (_player.Piloting && _station.Ocean.Sea.WaveRmsMeters <= DeadCalmWaveRms && wind <= DeadCalmWind)
            Emit(PlayerRemarkKind.DeadCalm, tension);

        if (_station.Ocean.CloudWallActive &&
            (_station.Ocean.CloudWallDistanceAt(_player.GlobalPosition) <= CloudWallRemarkMeters ||
             _station.Ocean.CloudWallCoverAt(_player.GlobalPosition) >= 0.25f))
            Emit(PlayerRemarkKind.CloudWall, tension);

        bool dark = _station.Clock.Daylight.SunDirection.Y < -0.02f || _phase() == EvacuationPhase.BlackoutBypass;
        if (dark && !_wasDark) Emit(PlayerRemarkKind.DarknessLight, tension);
        _wasDark = dark;

        bool lanternLit = _player.Hands.GetHeld(KeeperHand.Left) is HurricaneLanternItem { Lit: true } ||
            _player.Hands.GetHeld(KeeperHand.Right) is HurricaneLanternItem { Lit: true };
        if (lanternLit && !_wasLanternLit) Emit(PlayerRemarkKind.DarknessLight, tension);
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
        Emit(PlayerRemarkKind.ShallowWater, new TensionReading(Mathf.Max(EffectiveTension().Level, 0.9f), TensionSource.Story));
    }

    private void OnSearchlightToggled(bool powered) => Emit(PlayerRemarkKind.DarknessLight, EffectiveTension());

    private void OnRustedBoxOpened()
    {
        var tension = EffectiveTension();
        _sfx.TryPlay(IsTense(tension) ? "sfx.keeper.effort_heavy_tense" : "sfx.keeper.effort_pull_heavy_normal", volumeDb: -9f);
        Emit(PlayerRemarkKind.PhysicalExertion, tension);
    }

    private void OnAnchorChanged(bool lowered)
    {
        var tension = EffectiveTension();
        _sfx.TryPlay(IsTense(tension) ? "sfx.keeper.effort_heavy_tense" : "sfx.keeper.effort_pull_heavy_normal", volumeDb: -10f);
        Emit(PlayerRemarkKind.AnchorOp, tension);
    }

    private void OnSoundingMeasured(float depth)
    {
        if (depth > ShallowDepthMeters) return;
        var tension = depth <= GroundingDepthMeters
            ? new TensionReading(Mathf.Max(EffectiveTension().Level, 0.85f), TensionSource.Story)
            : EffectiveTension();
        if (depth <= GroundingDepthMeters) _sfx.TryPlay("sfx.keeper.tsk_frustration_tense", volumeDb: -8f);
        Emit(PlayerRemarkKind.ShallowWater, tension);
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
        if (!entered) return;
        var tension = EffectiveTension();
        _sfx.TryPlay(IsTense(tension) ? "sfx.keeper.breath_sprint_pant_tense" : "sfx.keeper.exhale_relief_normal", volumeDb: -11f);
        Emit(PlayerRemarkKind.ShelterTransition, tension);
    }

    private void OnHealthChanged(float health)
    {
        float drop = _lastHealth - health;
        _lastHealth = health;
        if (drop <= 0.5f) return;
        if (health <= 0f) { _sfx.TryPlay("sfx.keeper.defeat_collapse", volumeDb: -6f); return; }
        bool heavy = health < 60f || drop >= 18f;
        _sfx.TryPlay(heavy ? "sfx.keeper.hurt_heavy" : "sfx.keeper.hurt_light", volumeDb: -7f);
        var tension = heavy ? new TensionReading(Mathf.Max(EffectiveTension().Level, 0.9f), TensionSource.Injury) : EffectiveTension();
        Emit(PlayerRemarkKind.InjuryVitals, tension);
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
        _sfx.TryPlay("sfx.keeper.exhale_relief_normal", volumeDb: -11f);
        Emit(PlayerRemarkKind.SolitudeDuty, default);
    }

    private void Emit(PlayerRemarkKind kind, TensionReading tension) => _voyage.Remarks.TryEmit(kind, tension);
    private static bool IsTense(TensionReading tension) => tension.Level >= HighTension;

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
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
            _voyage.SearchlightToggled -= OnSearchlightToggled;
            _voyage.PunchClockSaved -= OnPunchClockSaved;
            _voyage.KeeperRested -= OnKeeperRested;
        }
    }
}
