using Godot;
using System;
using Watcher.Domain.Acoustics;

public partial class BoatFeedback : Node3D
{
    private const int SampleRate = 22050;
    private const int LoopSamples = SampleRate / 2;
    private const float EnginePulseHz = 40f;
    private const float EngineResponse = 4.0f;
    private const float SailingEngineGain = 0.68f;
    private const float VentilationPitchGain = 0.44f;
    private const float IdleVolumeDb = -28f;
    private const float PowerVolumeDb = -17f;
    private const float IdlePitch = 0.77f;
    private const float PowerPitch = 1.55f;
    private const float MinimumVisibleWash = 0.01f;
    private const float ImpactDurationSeconds = 0.34f;
    private const float ImpactRangeMeters = 27f;
    private const float ImpactMinimumDb = -27f;
    private const float ImpactMaximumDb = -13f;
    private static readonly float WheelLock = Mathf.DegToRad(108f);
    private static readonly Vector3 PortRimGrip = new Vector3(-.88f, .475f, 0).Normalized() * .184f;
    private const float WheelResponsePerSecond = 18f;
    private static readonly float WheelSettledAngle = Mathf.DegToRad(0.1f);
    private static readonly float WheelSettledSpeed = Mathf.DegToRad(1.4f);

    private AudioStreamPlayer3D _engine;
    private AudioStreamPlayer3D _impact;
    private AudioStreamPlayer3D _detent;
    private AudioStreamPlayer3D _starter;
    private MeshInstance3D _wake;
    private ShaderMaterial _wash;
    private float _power;
    private MeshInstance3D _wheel;
    private HandControl _throttle;
    private Basis _wheelAtCenter;
    private float _wheelAngle;
    private float _wheelSpeed;
    private ImmersionAudio _audio;
    private StringName _engineRoute;

    internal void BindAudio(ImmersionAudio audio)
    {
        _audio = audio;
        _engine.Bus = _engineRoute = audio.WorldEffectsBus;
        _impact.Bus = audio.WorldEffectsBus;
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
        _engine.Stream = EngineLoop();
        PrepareImpactVoice();
        _detent = PrepareMechanicalVoice(_detent, "ShiftDetent", ImpactDurationSeconds * .38f, false);
        _starter = PrepareMechanicalVoice(_starter, "Starter", 0.45f, true);
        _wake.Hide();
    }

    public override void _ExitTree()
    {
        if (IsInstanceValid(_engine))
        {
            _engine.Stop();
            _engine.Stream = null;
        }
        if (IsInstanceValid(_impact))
        {
            _impact.Stop();
            _impact.Stream = null;
        }
        if (IsInstanceValid(_detent)) _detent.Stop();
        if (IsInstanceValid(_starter)) _starter.Stop();
        if (IsInstanceValid(_wheel)) ResetWheel();
        RequestReady();
    }

    private void PrepareImpactVoice()
    {
        if (!IsInstanceValid(_impact))
        {
            _impact = new AudioStreamPlayer3D { Name = "BowImpact", MaxDistance = ImpactRangeMeters };
            AddChild(_impact);
        }
        _impact.Stream = ImpactSound();
    }

    internal void Present(float speed, float throttle, float steering, BoatWakeInput wake, float delta)
    {
        TurnWheel(steering * WheelLock, delta);
        PresentEngine(speed, throttle, wake.PropellerGrip, delta);
        PresentWash(wake.WashStrength);
    }

    internal void PresentLever(float throttle) => _throttle.SetDemand(.5f + .5f * throttle);

    internal void PresentMechanical(in BoatTelemetry sample, bool shifted, float leverTremor, BoatWakeInput wake)
    {
        SetWheelAngle(sample.Steering * WheelLock);
        _throttle.PresentPosition(.5f + .5f * sample.LeverPosition, leverTremor);
        if (shifted) _detent.Play();
        PresentRpm(sample.EngineRpm, sample.ShaftLoad);
        PresentWash(wake.WashStrength);
    }

    internal void PresentStarter(bool started)
    {
        if (started) _starter.Play();
        else _starter.Stop();
    }

    internal void BindAudio(StringName bus) => _engine.Bus = _starter.Bus = _impact.Bus = _detent.Bus = bus;

    private void PresentRpm(float rpm, float load)
    {
        if (rpm <= 0f)
        {
            if (_engine.Playing) _engine.Stop();
            return;
        }
        float power = Mathf.Max(0f, (rpm - BoatEngine.IdleRpm) / (BoatEngine.RatedRpm - BoatEngine.IdleRpm));
        _engine.VolumeDb = Mathf.Lerp(IdleVolumeDb, PowerVolumeDb, Mathf.Clamp(.45f * power + .55f * load, 0f, 1f))
            + Mathf.LinearToDb(Mathf.Clamp(rpm / BoatEngine.IdleRpm, .005f, 1f));
        _engine.PitchScale = Mathf.Lerp(IdlePitch, PowerPitch, power) * Mathf.Max(.30f, Mathf.Min(1f, rpm / BoatEngine.IdleRpm));
        if (!_engine.Playing) _engine.Play();
    }

    internal KeeperHandContact HelmContact(KeeperHand hand)
    {
        if (hand == KeeperHand.Right) return _throttle.Contact(hand);
        var pose = _wheel.GetGlobalTransformInterpolated();
        var normal = (pose.Basis * PortRimGrip).Normalized();
        var fingers = -pose.Basis.Z.Normalized();
        var palm = new Transform3D(KeeperArmSolver.SurfaceBasis(hand, normal, fingers), pose * PortRimGrip);
        return new KeeperHandContact(palm, KeeperGrip.Cylinder, .018f, 0f);
    }

    internal void PlayImpact(BoatSlam impact)
    {
        _impact.GlobalPosition = impact.Position;
        _impact.VolumeDb = Mathf.Lerp(ImpactMinimumDb, ImpactMaximumDb, impact.Strength);
        if (_audio == null) _impact.Play();
        else _audio.Voices.Play(_impact, AcousticVoiceClass.Focus);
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

    private void PresentEngine(float speed, float throttle, float grip, float delta)
    {
        float target = Math.Max(Mathf.Abs(throttle), speed / BoatDrive.CruiseMetersPerSecond * SailingEngineGain);
        _power = Mathf.Lerp(_power, Mathf.Min(1f, target), 1f - Mathf.Exp(-EngineResponse * delta));
        _engine.VolumeDb = Mathf.Lerp(IdleVolumeDb, PowerVolumeDb, _power);
        float ventilation = Mathf.Abs(throttle) * (1f - grip);
        _engine.PitchScale = Mathf.Lerp(IdlePitch, PowerPitch, _power) + ventilation * VentilationPitchGain;
        if (_audio != null)
        {
            var route = _audio.ListenerRoom == AcousticRoom.Wheelhouse ? _audio.NearBus : _audio.WorldEffectsBus;
            if (_engineRoute != route) _engine.Bus = _engineRoute = route;
        }
        if (_engine.Playing) return;
        if (_audio == null) _engine.Play();
        else _audio.Voices.Play(_engine, AcousticVoiceClass.Focus, loop: true);
    }

    private void PresentWash(float strength)
    {
        bool active = strength > MinimumVisibleWash;
        if (_wake.Visible != active) _wake.Visible = active;
        if (active) _wash.SetShaderParameter("wash_strength", strength);
    }

    internal void Quiet()
    {
        if (_audio == null)
        {
            if (_engine.Playing) _engine.Stop();
            if (_impact.Playing) _impact.Stop();
        }
        else
        {
            _audio.Voices.Stop(_engine);
            _audio.Voices.Stop(_impact);
        }
        if (_detent.Playing) _detent.Stop();
        if (_starter.Playing) _starter.Stop();
        if (_wake.Visible) _wake.Hide();
        ResetWheel();
        _power = 0f;
    }

    internal void Relocate() => _wake.ResetPhysicsInterpolation();

    private AudioStreamPlayer3D PrepareMechanicalVoice(AudioStreamPlayer3D voice, string name, float length, bool starter)
    {
        if (IsInstanceValid(voice)) return voice;
        voice = new AudioStreamPlayer3D
        {
            Name = name, MaxDistance = 12f, VolumeDb = starter ? -16f : -17f,
            Position = starter ? _engine.Position : ToLocal(_throttle.GlobalPosition),
            Stream = MechanicalSound(length, starter),
        };
        AddChild(voice);
        return voice;
    }

    private static AudioStreamWav MechanicalSound(float seconds, bool starter)
    {
        int samples = Mathf.RoundToInt(seconds * SampleRate);
        byte[] sound = new byte[samples * sizeof(short)];
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / SampleRate;
            float attack = Mathf.SmoothStep(0f, .006f, t);
            float body = starter
                ? (.55f * Mathf.Sin(Mathf.Tau * (52f + 25f * t) * t) + .18f * Mathf.Sin(Mathf.Tau * 123f * t))
                    * (1f - Mathf.SmoothStep(seconds - .06f, seconds, t))
                : Mathf.Exp(-t * 43f) * (.56f * Mathf.Sin(Mathf.Tau * 780f * t) + .33f * Mathf.Sin(Mathf.Tau * 1870f * t));
            WriteSample(sound, i, attack * body);
        }
        return new AudioStreamWav { Data = sound, Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = SampleRate };
    }

    private static AudioStreamWav ImpactSound()
    {
        const float FilterGain = 0.07f;
        const int SoundSeed = 91219;
        int samples = Mathf.RoundToInt(ImpactDurationSeconds * SampleRate);
        byte[] sound = new byte[samples * sizeof(short)];
        var random = new Random(SoundSeed);
        float noise = 0f;
        for (int i = 0; i < samples; i++)
        {
            noise = Mathf.Lerp(noise, (float)random.NextDouble() * 2f - 1f, FilterGain);
            WriteSample(sound, i, ImpactTone((float)i / SampleRate, noise));
        }
        return new AudioStreamWav { Data = sound, Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = SampleRate };
    }

    private static float ImpactTone(float seconds, float noise)
    {
        const float AttackSeconds = 0.008f;
        const float TailStartSeconds = 0.07f;
        const float LowBodyHz = 57f;
        const float PitchFallHzPerSecond = 38f;
        float attack = Mathf.SmoothStep(0f, AttackSeconds, seconds);
        float tail = 1f - Mathf.SmoothStep(TailStartSeconds, ImpactDurationSeconds, seconds);
        float body = Mathf.Sin(Mathf.Tau * seconds * (LowBodyHz - PitchFallHzPerSecond * seconds));
        return attack * tail * (0.50f * body + 0.45f * noise);
    }

    private static void WriteSample(byte[] sound, int index, float amplitude)
    {
        short pulse = (short)(short.MaxValue * amplitude);
        sound[2 * index] = (byte)pulse;
        sound[2 * index + 1] = (byte)(pulse >> 8);
    }

    private static AudioStreamWav EngineLoop()
    {
        byte[] sound = new byte[LoopSamples * sizeof(short)];
        for (int i = 0; i < LoopSamples; i++)
        {
            float t = (float)i / SampleRate;
            WriteSample(sound, i, EngineTone(t));
        }
        return new AudioStreamWav
        {
            Data = sound,
            Format = AudioStreamWav.FormatEnum.Format16Bits,
            MixRate = SampleRate,
            LoopMode = AudioStreamWav.LoopModeEnum.Forward,
            LoopEnd = LoopSamples,
        };
    }

    private static float EngineTone(float seconds)
    {
        float phase = Mathf.Tau * EnginePulseHz * seconds;
        float throb = 0.76f + 0.24f * Mathf.Sin(phase * 0.15f);
        return throb * (0.32f * Mathf.Sin(phase) + 0.18f * Mathf.Sin(phase * 2 + 0.7f)
            + 0.08f * Mathf.Sin(phase * 3) + 0.04f * Mathf.Sin(phase * 6 - 0.9f));
    }
}
