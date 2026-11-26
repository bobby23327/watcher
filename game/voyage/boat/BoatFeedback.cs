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

    private AudioStreamPlayer3D _engine;
    private MeshInstance3D _wake;
    private ShaderMaterial _wash;
    private float _power;

    public override void _Ready()
    {
        _engine = GetNode<AudioStreamPlayer3D>("Engine");
        _wake = GetNode<MeshInstance3D>("PropellerWash");
        _wash = (ShaderMaterial)_wake.MaterialOverride;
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
        RequestReady();
    }

    internal void Present(float speed, float throttle, float delta)
    {
        float target = Math.Max(Mathf.Abs(throttle), speed / BoatDrive.CruiseMetersPerSecond * 0.68f);
        _power = Mathf.Lerp(_power, Mathf.Min(1f, target), 1f - Mathf.Exp(-EngineResponse * delta));
        _engine.VolumeDb = Mathf.Lerp(IdleVolumeDb, PowerVolumeDb, _power);
        _engine.PitchScale = Mathf.Lerp(IdlePitch, PowerPitch, _power);
        if (!_engine.Playing) _engine.Play();
        float wake = Mathf.SmoothStep(WakeMinimumSpeed, WakeFullSpeed, speed);
        bool active = wake > 0.01f;
        if (_wake.Visible != active) _wake.Visible = active;
        if (active) _wash.SetShaderParameter("wash_strength", wake);
    }

    internal void Quiet()
    {
        if (_engine.Playing) _engine.Stop();
        if (_wake.Visible) _wake.Hide();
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
