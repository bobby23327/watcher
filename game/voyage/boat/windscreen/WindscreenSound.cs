using Godot;
using System;
using System.Buffers.Binary;

internal sealed class WindscreenSound
{
    private const int SampleRate = 22050;
    private readonly AudioStreamPlayer3D _friction;
    private readonly AudioStreamPlayer3D _relay;

    internal WindscreenSound(AudioStreamPlayer3D friction, AudioStreamPlayer3D relay)
    {
        (_friction, _relay) = (friction, relay);
        _friction.Stream = FrictionLoop();
        _relay.Stream = RelayClick();
    }

    internal void Present(bool nearby, float speed, float dryLoad)
    {
        if (!nearby || speed < 0.01f)
        {
            if (_friction.Playing) _friction.Stop();
            if (!nearby && _relay.Playing) _relay.Stop();
            return;
        }
        _friction.VolumeDb = Mathf.Lerp(-41f, -27f, dryLoad) + Mathf.LinearToDb(speed);
        _friction.PitchScale = Mathf.Lerp(0.76f, 1.20f, speed) * Mathf.Lerp(0.87f, 1.06f, dryLoad);
        if (!_friction.Playing) _friction.Play();
    }

    internal void Reverse() => _relay.Play();

    internal void Stop()
    {
        _friction.Stop();
        _relay.Stop();
    }

    internal void Release()
    {
        _friction.Stream = null;
        _relay.Stream = null;
    }

    private static AudioStreamWav FrictionLoop()
    {
        const int LoopSamples = SampleRate / 2;
        var noise = new Random(34509);
        var data = new byte[LoopSamples * sizeof(short)];
        float grain = 0f;
        for (int i = 0; i < LoopSamples; i++)
        {
            float phase = Mathf.Tau * i / LoopSamples;
            grain = Mathf.Lerp(grain, noise.NextSingle() * 2f - 1f, 0.36f);
            float body = Mathf.Sin(18f * phase) * (0.66f + 0.22f * Mathf.Cos(3f * phase)) * 0.10f;
            float brush = grain * 0.64f * Mathf.SmoothStep(0f, 0.055f, Mathf.Sin(phase * 0.5f));
            Write(data, i, body + brush);
        }
        return new() { Data = data, Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = SampleRate,
            LoopMode = AudioStreamWav.LoopModeEnum.Forward, LoopEnd = LoopSamples };
    }

    private static AudioStreamWav RelayClick()
    {
        const float RelaySeconds = 0.072f;
        const int TotalSamples = (int)(RelaySeconds * SampleRate);
        var noise = new Random(47131);
        var data = new byte[TotalSamples * sizeof(short)];
        for (int i = 0; i < TotalSamples; i++)
        {
            float t = (float)i / SampleRate;
            float impulse = Mathf.Exp(-95f * t) * Mathf.SmoothStep(0f, 0.002f, t);
            float mechanism = 0.40f * Mathf.Sin(Mathf.Tau * 330f * t) + 0.23f * Mathf.Sin(Mathf.Tau * 815f * t);
            Write(data, i, impulse * (mechanism + (noise.NextSingle() * 2f - 1f) * 0.30f));
        }
        return new() { Data = data, Format = AudioStreamWav.FormatEnum.Format16Bits, MixRate = SampleRate };
    }

    private static void Write(byte[] data, int index, float sample) =>
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(index * sizeof(short), sizeof(short)), (short)(sample * short.MaxValue));
}
