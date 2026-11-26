using Godot;
using System;

public partial class BoatFeedback : Node3D
{
    private const int SampleRate = 22050;
    private const int LoopSamples = SampleRate / 2;
    private const float EnginePulseHz = 40f;
    private const float WakeMinimumSpeed = 0.8f;
    private const float WakeFullSpeed = 4.8f;
    private const float EngineResponse = 4.0f;
    private const float IdleVolumeDb = -28f;
    private const float PowerVolumeDb = -17f;
    private const float IdlePitch = 0.77f;
    private const float PowerPitch = 1.55f;
    private const float QuietVolumeDb = -55f;
    private static readonly float WheelLock = Mathf.DegToRad(108f);
    private const float WheelResponsePerSecond = 18f;
    private static readonly float WheelSettledAngle = Mathf.DegToRad(0.1f);
    private static readonly float WheelSettledSpeed = Mathf.DegToRad(1.4f);

    private AudioStreamPlayer3D _engine;
    private MeshInstance3D _wake;
    private ShaderMaterial _wash;
    private float _power;
    private MeshInstance3D _wheel;
    private Basis _wheelAtCenter;
    private float _wheelAngle;
    private float _wheelSpeed;

    public override void _Ready()
    {
        _engine = GetNode<AudioStreamPlayer3D>("Engine");
        _wake = GetNode<MeshInstance3D>("PropellerWash");
        _wash = (ShaderMaterial)_wake.MaterialOverride;
        _wheel = GetNode<MeshInstance3D>("../Launch/SteeringWheel");
        _wheelAtCenter = _wheel.Basis;
        _engine.Stream = EngineLoop();
        _wake.Hide();
    }

    public override void _ExitTree()
    {
        if (IsInstanceValid(_engine))
        {
            _engine.Stop();
            _engine.Stream = null;
        }
        if (IsInstanceValid(_wheel)) ResetWheel();
        RequestReady();
    }

    internal void Present(float speed, float throttle, float steering, float delta)
    {
        TurnWheel(steering * WheelLock, delta);
        PresentEngine(speed, throttle, delta);
        PresentWash(speed);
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

    private void PresentEngine(float speed, float throttle, float delta)
    {
        float target = Math.Max(Mathf.Abs(throttle), speed / BoatDrive.CruiseMetersPerSecond * 0.68f);
        _power = Mathf.Lerp(_power, Mathf.Min(1f, target), 1f - Mathf.Exp(-EngineResponse * delta));
        _engine.VolumeDb = Mathf.Lerp(IdleVolumeDb, PowerVolumeDb, _power);
        _engine.PitchScale = Mathf.Lerp(IdlePitch, PowerPitch, _power);
        if (!_engine.Playing) _engine.Play();
    }

    private void PresentWash(float speed)
    {
        float wake = Mathf.SmoothStep(WakeMinimumSpeed, WakeFullSpeed, speed);
        bool active = wake > 0.01f;
        if (_wake.Visible != active) _wake.Visible = active;
        if (active) _wash.SetShaderParameter("wash_strength", wake);
    }

    internal void Quiet()
    {
        if (_engine.Playing) _engine.Stop();
        if (_wake.Visible) _wake.Hide();
        ResetWheel();
        _power = 0f;
    }

    internal void Relocate() => _wake.ResetPhysicsInterpolation();

    private static AudioStreamWav EngineLoop()
    {
        byte[] sound = new byte[LoopSamples * sizeof(short)];
        for (int i = 0; i < LoopSamples; i++)
        {
            float t = (float)i / SampleRate;
            short pulse = (short)(short.MaxValue * EngineTone(t));
            sound[2 * i] = (byte)pulse;
            sound[2 * i + 1] = (byte)(pulse >> 8);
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
