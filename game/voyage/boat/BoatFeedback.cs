using Godot;
using System;
using Watcher.Domain.Acoustics;

public partial class BoatFeedback : Node3D
{
    private const int SampleRate = 22050;
    private const int LoopSamples = SampleRate / 2;
    private const string EngineIdlePath = "res://game/voyage/boat/audio/engine_idle.wav";
    private const string EngineLoadPath = "res://game/voyage/boat/audio/engine_load.wav";
    private const string EngineStarterPath = "res://game/voyage/boat/audio/engine_starter.wav";
    private const string BowImpactPath = "res://game/voyage/boat/audio/bow_impact.wav";
    private const float EngineResponse = 4.0f;
    private const float EngineFadeInSeconds = 0.42f;
    private const float EngineFadeOutSeconds = 0.42f;
    private const float LoadFadeSeconds = 0.22f;
    private const float PitchResponseSeconds = 0.055f;
    private const float ScrubAttackSeconds = 0.16f;
    private const float ScrubReleaseSeconds = 0.30f;
    private const float SurfAttackSeconds = 0.18f;
    private const float SurfReleaseSeconds = 0.35f;
    private const float SailingEngineGain = 0.68f;
    private const float VentilationPitchGain = 0.46f;
    private const float StarterVolumeDb = -16.0f;
    // Mechanical helm (live gameplay) sits clearly above surf/wind without overpowering; legacy PresentEngine keeps SurveyBoatTest threshold.
    private const float MechanicalIdleVolumeDb = -28.0f;
    private const float MechanicalPowerVolumeDb = -13.2f;
    private const float IdleVolumeDb = -26.0f;
    private const float PowerVolumeDb = -12.0f;
    private const float OverrevVolumeBoostDb = 1.8f;
    private const float HighRpmIdleDuckDb = -1.4f;
    private const float LoadLayerOffsetDb = 1.0f;
    private const float IdlePitch = 0.72f;
    private const float PowerPitch = 1.52f;
    private const float IdleLoadPitch = 0.76f;
    private const float PowerLoadPitch = 1.82f;
    private const float OverrevPitchSlope = 0.95f;
    private const float MaxEnginePitch = 2.15f;
    private const float MaxLoadPitch = 2.30f;
    private const float ShutdownMinPitch = 0.36f;
    private const float MinimumVisibleWash = 0.01f;
    private const float ImpactDurationSeconds = 0.34f;
    private const float ImpactRangeMeters = 27f;
    private const float ImpactMinimumDb = -24f;
    private const float ImpactMaximumDb = -10.5f;
    private const float ScrubRangeMeters = 16f;
    private const float MinimumAudibleScrub = 0.04f;
    private const float ScrubMinimumDb = -35f;
    private const float ScrubMaximumDb = -23f;
    private const float MinimumAudibleSurf = 0.03f;
    private const float SurfMinimumDb = -33f;
    private const float SurfMaximumDb = -18.5f;
    private const float SurfRangeMeters = 22f;
    private const float SilentEnvelope = 0.002f;
    private static readonly float WheelLock = Mathf.DegToRad(108f);
    private static readonly Vector3 PortRimGrip = new Vector3(-.88f, .475f, 0).Normalized() * .184f;
    private const float WheelResponsePerSecond = 18f;
    private static readonly float WheelSettledAngle = Mathf.DegToRad(0.1f);
    private static readonly float WheelSettledSpeed = Mathf.DegToRad(1.4f);

    private AudioStreamPlayer3D _engine;
    private AudioStreamPlayer3D _engineLoad;
    private AudioStreamPlayer3D _impact;
    private AudioStreamPlayer3D _detent;
    private AudioStreamPlayer3D _helmSettle;
    private AudioStreamPlayer3D _starter;
    private AudioStreamPlayer3D _scrub;
    private AudioStreamPlayer3D _surf;
    private MeshInstance3D _wake;
    private ShaderMaterial _wash;
    private float _power;
    private float _engineEnvelope;
    private float _engineLoadEnvelope;
    private float _enginePitch = IdlePitch;
    private float _engineLoadPitch = IdleLoadPitch;
    private float _scrubEnvelope;
    private float _surfEnvelope;
    private MeshInstance3D _wheel;
    private HandControl _throttle;
    private Basis _wheelAtCenter;
    private float _wheelAngle;
    private float _wheelSpeed;
    private ImmersionAudio _audio;
    private StringName _engineRoute;
    private bool _engineQuiet;
    private bool _wasStalled;
    private bool _playedHelmSettle;
    internal event Action<float> ImpactPlayed;

    internal void BindAudio(ImmersionAudio audio)
    {
        ArgumentNullException.ThrowIfNull(audio);
        _audio = audio;
        _engineRoute = audio.WorldEffectsBus;
        SetEngineBuses(_engineRoute);
        _impact.Bus = audio.WorldEffectsBus;
        _detent.Bus = audio.NearBus;
        _helmSettle.Bus = audio.NearBus;
    }

    public override void _Ready()
    {
        _engine = GetNode<AudioStreamPlayer3D>("Engine");
        _wake = GetNode<MeshInstance3D>("PropellerWash");
        _wash = (ShaderMaterial)_wake.MaterialOverride;
        _wheel = GetNode<MeshInstance3D>("../Launch/SteeringWheel");
        _throttle = GetNode<HandControl>("../Throttle");
        _throttle.PresentPosition(.5f, 0f);
        _wheelAtCenter = _wheel.Basis;
        AssignClip(_engine, EngineIdlePath);
        PrepareEngineLoadVoice();
        PrepareImpactVoice();
        PrepareDetentVoice();
        PrepareHelmSettleVoice();
        PrepareStarterVoice();
        PrepareScrubVoice();
        PrepareSurfVoice();
        _wake.Hide();
    }

    public override void _ExitTree()
    {
        if (IsInstanceValid(_detent)) _detent.Stop();
        StopHelmSettle();
        DetachStream(_engine);
        DetachStream(_engineLoad);
        DetachStream(_starter);
        DetachStream(_impact);
        DetachStream(_scrub);
        DetachStream(_surf);
        _engineQuiet = false;
        _wasStalled = false;
        _engineEnvelope = _engineLoadEnvelope = _scrubEnvelope = _surfEnvelope = 0f;
        _enginePitch = IdlePitch;
        _engineLoadPitch = IdleLoadPitch;
        if (IsInstanceValid(_wheel)) ResetWheel();
        RequestReady();
    }

    private void PrepareEngineLoadVoice()
    {
        if (!IsInstanceValid(_engineLoad))
        {
            _engineLoad = new AudioStreamPlayer3D
            {
                Name = "EngineLoad",
                Position = _engine.Position,
                MaxDistance = _engine.MaxDistance,
                UnitSize = _engine.UnitSize,
                AttenuationFilterDb = _engine.AttenuationFilterDb,
            };
            AddChild(_engineLoad);
        }
        AssignClip(_engineLoad, EngineLoadPath);
    }

    private static void AssignClip(AudioStreamPlayer3D player, string path)
    {
        using var clip = GD.Load<AudioStream>(path)
            ?? throw new InvalidOperationException($"Missing boat audio clip '{path}'.");
        player.Stream = clip;
    }

    private void SetEngineBuses(StringName bus)
    {
        _engine.Bus = _engineLoad.Bus = _scrub.Bus = _surf.Bus = _starter.Bus = bus;
    }

    private static void DetachStream(AudioStreamPlayer3D voice)
    {
        if (!IsInstanceValid(voice)) return;
        voice.Stop();
        voice.Stream = null;
    }

    private void PrepareImpactVoice()
    {
        if (!IsInstanceValid(_impact))
        {
            _impact = new AudioStreamPlayer3D { Name = "BowImpact", MaxDistance = ImpactRangeMeters };
            AddChild(_impact);
        }
        AssignClip(_impact, BowImpactPath);
    }

    private void PrepareScrubVoice()
    {
        if (!IsInstanceValid(_scrub))
        {
            _scrub = new AudioStreamPlayer3D
            {
                Name = "PropellerScrub", Position = BoatPropeller.DiscCenter, MaxDistance = ScrubRangeMeters,
            };
            AddChild(_scrub);
        }
        _scrub.Stream = ScrubLoop();
    }

    private void PrepareSurfVoice()
    {
        if (!IsInstanceValid(_surf))
        {
            _surf = new AudioStreamPlayer3D
            {
                Name = "HullSurfRush", Position = new Vector3(0f, 0.2f, -1.8f), MaxDistance = SurfRangeMeters,
            };
            AddChild(_surf);
        }
        _surf.Stream = SurfLoop();
    }

    internal void Present(float speed, float throttle, float steering, BoatWakeInput wake, float scrub, float delta, float authority)
    {
        TurnWheel(steering * WheelLock, delta);
        PresentWash(wake.WashStrength);
        if (!CanPresentEngine(authority, delta)) return;
        PresentEngine(speed, throttle, wake.PropellerGrip, delta, authority);
        PresentScrub(scrub * authority, delta);
    }

    internal void PresentLever(float throttle) => _throttle.SetDemand(.5f + .5f * throttle);

    internal void PresentMechanical(in BoatTelemetry sample, bool shifted, float leverTremor, BoatWakeInput wake,
        float scrub, float authority, float surfAudio = 0f, float delta = 1f / 60f)
    {
        SetWheelAngle(Mathf.DegToRad(sample.WheelVisualDeg));
        _throttle.PresentPosition(.5f + .5f * sample.LeverPosition, leverTremor);
        if (shifted) _detent.Play();
        PresentWash(wake.WashStrength);
        PresentSurf(surfAudio, delta);
        if (!CanPresentEngine(authority, delta)) return;
        PresentRpm(sample.EngineMode, sample.EngineRpm, sample.ShaftLoad, authority, delta);
        PresentScrub(scrub * authority, delta);
    }

    private bool CanPresentEngine(float authority, float delta)
    {
        if (_engineQuiet)
        {
            FadeOutEngineVoices(delta);
            return false;
        }
        if (authority <= 0f)
        {
            _wasStalled = true;
            _power = 0f;
            FadeOutEngineVoices(delta);
            return false;
        }
        UpdateEngineRoute();
        if (_wasStalled)
        {
            _wasStalled = false;
            PresentStarter(true);
        }
        return true;
    }

    internal void PresentStarter(bool started)
    {
        if (started)
        {
            UpdateEngineRoute();
            if (_audio == null) _starter.Play();
            else _audio.Voices.Play(_starter, AcousticVoiceClass.Focus);
        }
        else StopVoice(_starter);
    }

    internal void BindAudio(StringName bus) =>
        _engine.Bus = _engineLoad.Bus = _starter.Bus = _impact.Bus = _detent.Bus = _helmSettle.Bus = _scrub.Bus = _surf.Bus = bus;

    internal void PlayHelmSettle(Vector3 position)
    {
        if (!AcousticPlayback.Enabled) return;
        _helmSettle.GlobalPosition = position;
        _playedHelmSettle = true;
        if (_audio == null) _helmSettle.Play();
        else
        {
            _helmSettle.Bus = _audio.NearBus;
            _audio.Voices.Play(_helmSettle, AcousticVoiceClass.Focus);
        }
    }

    private void PresentRpm(BoatEngineMode mode, float rpm, float load, float authority, float delta)
    {
        if (mode != BoatEngineMode.Running || rpm <= 0f)
        {
            // During cranking the mastered starter clip carries compression beats before handing off at catch.
            FadeOutEngineCore(delta, mode == BoatEngineMode.Off ? rpm : 0f);
            return;
        }
        float rpmSpan = Mathf.Max(0f, (rpm - BoatEngine.IdleRpm) / (BoatEngine.RatedRpm - BoatEngine.IdleRpm));
        float rpmNorm = Mathf.Min(1f, rpmSpan);
        float overrev = Mathf.Max(0f, rpmSpan - 1f);
        float idleRatio = Mathf.Clamp(rpm / BoatEngine.IdleRpm, 0.005f, 1f);
        float drive = Mathf.Clamp(0.74f * rpmNorm + 0.26f * load, 0f, 1f);
        float response = Mathf.Pow(drive, 0.86f);
        float baseDb = Mathf.Lerp(MechanicalIdleVolumeDb, MechanicalPowerVolumeDb, response)
            + Mathf.Min(OverrevVolumeBoostDb, overrev * 9f) + Mathf.LinearToDb(idleRatio * authority);
        float idleTrimDb = Mathf.Lerp(0f, HighRpmIdleDuckDb, Mathf.SmoothStep(0.35f, 1f, rpmNorm));
        float pitchScale = Mathf.Max(0.45f, idleRatio);
        float targetPitch = Mathf.Min(MaxEnginePitch, Mathf.Lerp(IdlePitch, PowerPitch, rpmNorm) + overrev * OverrevPitchSlope) * pitchScale;
        float targetLoadPitch = Mathf.Min(MaxLoadPitch, Mathf.Lerp(IdleLoadPitch, PowerLoadPitch, rpmNorm) + overrev * OverrevPitchSlope) * pitchScale;
        float loadTarget = Mathf.SmoothStep(0.04f, 0.85f, Mathf.Max(rpmNorm, load * 0.85f));
        DriveEngineLayers(baseDb, idleTrimDb, targetPitch, targetLoadPitch, loadTarget, delta);
    }

    private void DriveEngineLayers(float baseDb, float idleTrimDb, float targetPitch, float targetLoadPitch, float loadTarget, float delta)
    {
        _engineEnvelope = Approach(_engineEnvelope, 1f, delta, EngineFadeInSeconds, EngineFadeOutSeconds);
        _engineLoadEnvelope = Approach(_engineLoadEnvelope, loadTarget * _engineEnvelope, delta, LoadFadeSeconds, LoadFadeSeconds);
        float pitchBlend = 1f - Mathf.Exp(-Mathf.Max(0f, delta) / PitchResponseSeconds);
        _enginePitch = Mathf.Lerp(_enginePitch, targetPitch, pitchBlend);
        _engineLoadPitch = Mathf.Lerp(_engineLoadPitch, targetLoadPitch, pitchBlend);
        float engineGain = Mathf.Max(SilentEnvelope, _engineEnvelope * _engineEnvelope);
        _engine.VolumeDb = baseDb + idleTrimDb + Mathf.LinearToDb(engineGain);
        _engine.PitchScale = _enginePitch;
        PlayLoop(_engine);
        if (_engineLoadEnvelope <= SilentEnvelope)
        {
            if (_engineLoad.Playing) StopVoice(_engineLoad);
            return;
        }
        _engineLoad.VolumeDb = baseDb + LoadLayerOffsetDb + Mathf.LinearToDb(_engineLoadEnvelope * _engineLoadEnvelope);
        _engineLoad.PitchScale = _engineLoadPitch;
        PlayLoop(_engineLoad);
    }

    private void FadeOutEngineVoices(float delta)
    {
        FadeOutEngineCore(delta, 0f);
        PresentScrub(0f, delta);
        PresentSurf(0f, delta);
    }

    private void FadeOutEngineCore(float delta, float shutdownRpm)
    {
        _engineEnvelope = Approach(_engineEnvelope, 0f, delta, EngineFadeInSeconds, EngineFadeOutSeconds);
        _engineLoadEnvelope = Approach(_engineLoadEnvelope, 0f, delta, LoadFadeSeconds, EngineFadeOutSeconds);
        if (_engineEnvelope <= SilentEnvelope)
        {
            _engineEnvelope = _engineLoadEnvelope = 0f;
            _enginePitch = IdlePitch;
            _engineLoadPitch = IdleLoadPitch;
            StopVoice(_engine);
            StopVoice(_engineLoad);
            return;
        }
        float windDownPitch = shutdownRpm > 0f
            ? Mathf.Lerp(ShutdownMinPitch, IdlePitch, Mathf.Clamp(shutdownRpm / BoatEngine.IdleRpm, 0f, 1f))
            : Mathf.Lerp(ShutdownMinPitch, _enginePitch, _engineEnvelope);
        _enginePitch = Mathf.Lerp(_enginePitch, windDownPitch, 1f - Mathf.Exp(-Mathf.Max(0f, delta) / PitchResponseSeconds));
        _engine.PitchScale = _enginePitch;
        _engine.VolumeDb = MechanicalIdleVolumeDb + Mathf.LinearToDb(_engineEnvelope * _engineEnvelope);
        if (_engineLoadEnvelope <= SilentEnvelope) StopVoice(_engineLoad);
        else
        {
            _engineLoad.PitchScale = _enginePitch;
            _engineLoad.VolumeDb = MechanicalIdleVolumeDb + LoadLayerOffsetDb + Mathf.LinearToDb(_engineLoadEnvelope * _engineLoadEnvelope);
        }
    }

    internal KeeperHandContact HelmContact(KeeperHand hand)
    {
        if (hand == KeeperHand.Right) return _throttle.Contact(hand);
        var pose = _wheel.GetGlobalTransformInterpolated();
        var radial = (pose.Basis * PortRimGrip).Normalized();
        var aft = pose.Basis.Z.Normalized();
        var normal = (radial + .35f*aft).Normalized();
        var rimFingers = (.35f*radial - aft).Normalized();
        var palm = new Transform3D(KeeperArmSolver.SurfaceBasis(hand, normal, rimFingers), pose * PortRimGrip);
        return new KeeperHandContact(palm, KeeperGrip.Cylinder, .018f, 0f);
    }

    internal void PlayImpact(Vector3 position, float strength)
    {
        _impact.GlobalPosition = position;
        _impact.VolumeDb = Mathf.Lerp(ImpactMinimumDb, ImpactMaximumDb, strength);
        if (_audio == null) _impact.Play();
        else _audio.Voices.Play(_impact, AcousticVoiceClass.Focus);
        ImpactPlayed?.Invoke(strength);
    }

    private void TurnWheel(float target, float delta)
    {
        // Critical damping keeps angular velocity continuous when the pilot reverses or releases the helm.
        float offset = _wheelAngle - target;
        float response = _wheelSpeed + WheelResponsePerSecond * offset;
        float decay = Mathf.Exp(-WheelResponsePerSecond * delta);
        float nextOffset = (offset + response * delta) * decay;
        _wheelSpeed = (_wheelSpeed - WheelResponsePerSecond * response * delta) * decay;
        if (Mathf.Abs(nextOffset) <= WheelSettledAngle && Mathf.Abs(_wheelSpeed) <= WheelSettledSpeed)
        {
            _wheelSpeed = 0f;
            SetWheelAngle(target);
        }
        else SetWheelAngle(target + nextOffset);
    }

    private void ResetWheel()
    {
        _wheelSpeed = 0f;
        SetWheelAngle(0f);
    }

    private void SetWheelAngle(float angle)
    {
        if (_wheelAngle == angle) return;
        _wheelAngle = angle;
        _wheel.Basis = _wheelAtCenter * new Basis(Vector3.Forward, angle);
    }

    private void PresentEngine(float speed, float throttle, float grip, float delta, float authority)
    {
        float target = Math.Max(Mathf.Abs(throttle), authority * speed / BoatDrive.CruiseMetersPerSecond * SailingEngineGain);
        _power = Mathf.Lerp(_power, Mathf.Min(1f, target), 1f - Mathf.Exp(-EngineResponse * delta));
        float baseDb = Mathf.Lerp(IdleVolumeDb, PowerVolumeDb, _power) + Mathf.LinearToDb(authority);
        float idleTrimDb = Mathf.Lerp(0f, HighRpmIdleDuckDb, Mathf.SmoothStep(0.35f, 1f, _power));
        float ventilation = Mathf.Abs(throttle) * (1f - grip);
        float targetPitch = Mathf.Min(MaxEnginePitch, Mathf.Lerp(IdlePitch, PowerPitch, _power) + ventilation * VentilationPitchGain);
        float targetLoadPitch = Mathf.Min(MaxLoadPitch, Mathf.Lerp(IdleLoadPitch, PowerLoadPitch, _power) + ventilation * VentilationPitchGain);
        DriveEngineLayers(baseDb, idleTrimDb, targetPitch, targetLoadPitch, Mathf.SmoothStep(0.08f, 0.90f, _power), delta);
    }

    private void UpdateEngineRoute()
    {
        if (_audio == null) return;
        var route = _audio.ListenerRoom == AcousticRoom.Wheelhouse ? _audio.NearBus : _audio.WorldEffectsBus;
        if (_engineRoute != route)
        {
            _engineRoute = route;
            SetEngineBuses(route);
        }
    }

    private void PresentSurf(float strength, float delta)
    {
        if (!IsInstanceValid(_surf)) return;
        float target = strength > MinimumAudibleSurf ? Mathf.Clamp(strength, 0f, 1f) : 0f;
        _surfEnvelope = Approach(_surfEnvelope, target, delta, SurfAttackSeconds, SurfReleaseSeconds);
        if (_surfEnvelope <= SilentEnvelope)
        {
            _surfEnvelope = 0f;
            if (_surf.Playing) StopVoice(_surf);
            return;
        }
        UpdateEngineRoute();
        _surf.VolumeDb = Mathf.Lerp(SurfMinimumDb, SurfMaximumDb, _surfEnvelope);
        _surf.PitchScale = Mathf.Lerp(0.86f, 1.32f, _surfEnvelope);
        PlayLoop(_surf);
    }

    private void PresentScrub(float strength, float delta)
    {
        float target = strength > MinimumAudibleScrub ? Mathf.Clamp(strength, 0f, 1f) : 0f;
        _scrubEnvelope = Approach(_scrubEnvelope, target, delta, ScrubAttackSeconds, ScrubReleaseSeconds);
        if (_scrubEnvelope <= SilentEnvelope)
        {
            _scrubEnvelope = 0f;
            if (_scrub.Playing) StopVoice(_scrub);
            return;
        }
        _scrub.VolumeDb = Mathf.Lerp(ScrubMinimumDb, ScrubMaximumDb, _scrubEnvelope);
        PlayLoop(_scrub);
    }

    private static float Approach(float current, float target, float delta, float attack, float release)
    {
        // Bounded linear parameter ramp (squared at gain stage) avoids lingering silent tails occupying voice slots.
        float duration = target >= current ? attack : release;
        return Mathf.MoveToward(current, target, Mathf.Max(0f, delta) / duration);
    }

    private void PlayLoop(AudioStreamPlayer3D voice)
    {
        if (voice.Playing) return;
        if (_audio == null) voice.Play();
        else _audio.Voices.Play(voice, AcousticVoiceClass.Focus, loop: true);
    }

    private void PresentWash(float strength)
    {
        bool active = strength > MinimumVisibleWash;
        if (_wake.Visible != active) _wake.Visible = active;
        if (active) _wash.SetShaderParameter("wash_strength", strength);
    }

    internal void SetEngineQuiet(bool quiet)
    {
        if (_engineQuiet == quiet) return;
        _engineQuiet = quiet;
        if (quiet)
        {
            StopVoice(_starter);
            StopEngineVoices();
        }
    }

    internal void Quiet()
    {
        if (_detent.Playing) _detent.Stop();
        StopVoice(_starter);
        StopHelmSettle();
        StopEngineVoices();
        StopVoice(_impact);
        if (_wake.Visible) _wake.Hide();
        ResetWheel();
        _power = 0f;
        _wasStalled = false;
        _enginePitch = IdlePitch;
        _engineLoadPitch = IdleLoadPitch;
    }

    private void StopEngineVoices()
    {
        _engineEnvelope = _engineLoadEnvelope = _scrubEnvelope = _surfEnvelope = 0f;
        StopVoice(_engine);
        StopVoice(_engineLoad);
        StopVoice(_scrub);
        StopVoice(_surf);
    }

    private void StopVoice(AudioStreamPlayer3D voice)
    {
        if (_audio != null) _audio.Voices.Stop(voice);
        else if (voice.Playing) voice.Stop();
    }

    internal void Relocate() => _wake.ResetPhysicsInterpolation();

    internal void ResetMechanicalWheel()
    {
        StopHelmSettle();
        ResetWheel();
        _wheel.ResetPhysicsInterpolation();
    }

    private void PrepareStarterVoice()
    {
        if (!IsInstanceValid(_starter))
        {
            _starter = new AudioStreamPlayer3D
            {
                Name = "Starter",
                MaxDistance = _engine.MaxDistance,
                UnitSize = _engine.UnitSize,
                AttenuationFilterDb = _engine.AttenuationFilterDb,
                VolumeDb = StarterVolumeDb,
                Position = _engine.Position,
            };
            AddChild(_starter);
        }
        AssignClip(_starter, EngineStarterPath);
    }

    private void PrepareDetentVoice()
    {
        if (IsInstanceValid(_detent)) return;
        _detent = new AudioStreamPlayer3D
        {
            Name = "ShiftDetent",
            MaxDistance = 12f,
            VolumeDb = -17f,
            Position = ToLocal(_throttle.GlobalPosition),
            Stream = ShiftDetentSound(ImpactDurationSeconds * .38f),
        };
        AddChild(_detent);
    }

    private void PrepareHelmSettleVoice()
    {
        if (IsInstanceValid(_helmSettle)) return;
        const float SettleGainDb = -6f;
        _helmSettle = new AudioStreamPlayer3D
        {
            Name = "HelmSettle",
            MaxDistance = _detent.MaxDistance,
            VolumeDb = _detent.VolumeDb + SettleGainDb,
            Stream = _detent.Stream,
        };
        AddChild(_helmSettle);
    }

    private void StopHelmSettle()
    {
        if (!_playedHelmSettle) return;
        _playedHelmSettle = false;
        StopVoice(_helmSettle);
    }

    private static AudioStreamWav ShiftDetentSound(float seconds)
    {
        int samples = Mathf.RoundToInt(seconds * SampleRate);
        byte[] sound = new byte[samples * sizeof(short)];
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / SampleRate;
            float attack = Mathf.SmoothStep(0f, .006f, t);
            float body = Mathf.Exp(-t * 43f) * (.56f * Mathf.Sin(Mathf.Tau * 780f * t) + .33f * Mathf.Sin(Mathf.Tau * 1870f * t));
            WriteSample(sound, i, attack * body);
        }
        return new AudioStreamWav { Data = sound, Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = SampleRate };
    }

    private static void WriteSample(byte[] sound, int index, float amplitude)
    {
        short pulse = (short)(short.MaxValue * amplitude);
        sound[2 * index] = (byte)pulse;
        sound[2 * index + 1] = (byte)(pulse >> 8);
    }

    private static AudioStreamWav ScrubLoop()
    {
        const int SoundSeed = 7169;
        const float FilterGain = 0.32f;
        const float ScrubHz = 134f;
        const float BurstHz = 3f;
        var random = new Random(SoundSeed);
        var sound = new byte[LoopSamples * sizeof(short)];
        float noise = 0f;
        for (int i = 0; i < LoopSamples; i++)
        {
            float seconds = (float)i / SampleRate;
            noise = Mathf.Lerp(noise, (float)random.NextDouble() * 2f - 1f, FilterGain);
            float burst = Mathf.Sin(Mathf.Tau * BurstHz * seconds);
            float rasp = 0.55f * noise + 0.14f * Mathf.Sin(Mathf.Tau * ScrubHz * seconds);
            WriteSample(sound, i, burst * burst * rasp);
        }
        return Loop(sound);
    }

    private static AudioStreamWav SurfLoop()
    {
        const int SoundSeed = 31417;
        var random = new Random(SoundSeed);
        var sound = new byte[LoopSamples * sizeof(short)];
        float low = 0f, mid = 0f;
        for (int i = 0; i < LoopSamples; i++)
        {
            float white = (float)random.NextDouble() * 2f - 1f;
            low = Mathf.Lerp(low, white, 0.055f);
            mid = Mathf.Lerp(mid, white, 0.24f);
            float airy = mid - low;
            float t = (float)i / SampleRate;
            float swell = 0.82f + 0.18f * Mathf.Sin(Mathf.Tau * 2f * t);
            WriteSample(sound, i, Mathf.Clamp((airy * 0.58f + low * 0.30f) * swell, -1f, 1f));
        }
        return Loop(sound);
    }

    private static AudioStreamWav Loop(byte[] sound) => new()
    {
        Data = sound,
        Format = AudioStreamWav.FormatEnum.Format16Bits,
        MixRate = SampleRate,
        LoopMode = AudioStreamWav.LoopModeEnum.Forward,
        LoopEnd = LoopSamples,
    };
}
