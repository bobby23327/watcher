using Godot;
using System;

internal readonly record struct WiperSweep(float Start, float End, bool TowardRight)
{
    internal bool Moving => End > Start;
}

internal sealed class WindscreenSweepHistory
{
    internal const int SectorCount = 48;
    private const float MaximumClearance = 0.98f;
    private const float IdleRefillPerSecond = 0.12f;
    private const float RainRefillPerSecond = 0.72f;
    private readonly float[] _clearance = new float[SectorCount];
    private readonly float[] _arrival = BuildArrivals();
    private bool _hasClearance;
    private bool _changed;

    internal byte[] Samples { get; } = new byte[SectorCount];

    internal void Advance(float rain, float seconds, WiperSweep sweep)
    {
        if (!_hasClearance && !sweep.Moving) return;
        float refill = (IdleRefillPerSecond + RainRefillPerSecond * rain) * seconds;
        _hasClearance = false;
        for (int i = 0; i < SectorCount; i++)
        {
            float arrival = sweep.TowardRight ? 1f - _arrival[i] : _arrival[i];
            float clearance = _clearance[i] - refill;
            if (sweep.Moving && arrival >= sweep.Start && arrival <= sweep.End)
                clearance = MaximumClearance - refill * (sweep.End - arrival) / (sweep.End - sweep.Start);
            _clearance[i] = Mathf.Max(0f, clearance);
            _hasClearance |= _clearance[i] > 0f;
            byte sample = (byte)Mathf.RoundToInt(_clearance[i] * byte.MaxValue);
            _changed |= Samples[i] != sample;
            Samples[i] = sample;
        }
    }

    internal bool ConsumeChange()
    {
        bool changed = _changed;
        _changed = false;
        return changed;
    }

    internal void Reset()
    {
        if (!_hasClearance) return;
        Array.Clear(_clearance);
        Array.Clear(Samples);
        _hasClearance = false;
        _changed = true;
    }

    private static float[] BuildArrivals()
    {
        var arrival = new float[SectorCount];
        for (int i = 0; i < SectorCount; i++)
            arrival[i] = Mathf.Acos(1f - 2f * (i + 0.5f) / SectorCount) / Mathf.Pi;
        return arrival;
    }
}
