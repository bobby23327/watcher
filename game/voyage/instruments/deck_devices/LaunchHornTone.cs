using Godot;
using System;
using System.Buffers.Binary;

internal static class LaunchHornTone
{
    private const int SampleRate = 24000;
    private const float Duration = 0.50f;
    private const float EchoCutoff = 630f;

    internal static (AudioStreamWav Direct, AudioStreamWav Reflected) Build()
    {
        var pcm = new byte[(int)(Duration * SampleRate) * sizeof(short)];
        var echo = new byte[pcm.Length];
        float phase = 0;
        float filtered = 0;
        float coefficient = 1 - Mathf.Exp(-Mathf.Tau * EchoCutoff / SampleRate);
        for (int i = 0; i < pcm.Length / sizeof(short); i++)
        {
            float t = i / (float)SampleRate;
            phase += Mathf.Tau * Frequency(t) / SampleRate;
            float sample = Reed(phase) * Envelope(t);
            filtered += (sample - filtered) * coefficient;
            Write(pcm, i, sample);
            Write(echo, i, filtered);
        }
        return (Stream(pcm), Stream(echo));
    }

    private static float Frequency(float time) =>
        164f + 16f * Mathf.SmoothStep(0, 0.055f, time) - 10f * Mathf.SmoothStep(0.28f, Duration, time)
        + 1.45f * Mathf.Sin(Mathf.Tau * 13f * time);

    private static float Reed(float phase) =>
        0.61f * Mathf.Sin(phase) + 0.23f * Mathf.Sin(phase * 2 + 0.87f) + 0.11f * Mathf.Sin(phase * 3 + 0.31f)
        + 0.066f * Mathf.Sin(phase * 4) + 0.04f * Mathf.Sin(phase * 5 + 0.6f);

    private static float Envelope(float time) => 0.86f * Mathf.SmoothStep(0, 0.04f, time)
        * (1 - Mathf.SmoothStep(0.33f, Duration, time)) * (0.92f + 0.08f * Mathf.Cos(Mathf.Tau * 25f * time));

    private static void Write(byte[] data, int index, float sample) =>
        BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(index * sizeof(short)),
            (short)(short.MaxValue * Mathf.Clamp(sample, -1, 1)));

    private static AudioStreamWav Stream(byte[] data) => new() { Format = AudioStreamWav.FormatEnum.Format16Bits,
        MixRate = SampleRate, Data = data };
}
