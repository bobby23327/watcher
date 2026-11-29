using System;

internal enum BoatElectricalLoad
{
    Starter,
    Wiper,
    Bilge,
    Searchlight,
}

internal sealed class BoatElectrical
{
    private const float RecoverySeconds = 0.15f;
    private const float MinimumVoltageScale = 0.62f;
    private static readonly float[] PeakDrops = [0.28f, 0.08f, 0.12f, 0.10f];
    private readonly float[] _recoveryRemaining = new float[PeakDrops.Length];

    internal float VoltageScale
    {
        get
        {
            float drop = 0f;
            for (int i = 0; i < _recoveryRemaining.Length; i++)
            {
                float level = _recoveryRemaining[i] / RecoverySeconds;
                drop += PeakDrops[i] * level * level * (3f - 2f * level);
            }
            return Math.Max(MinimumVoltageScale, 1f - drop);
        }
    }

    internal void Trigger(BoatElectricalLoad load)
    {
        int index = (int)load;
        if ((uint)index >= (uint)_recoveryRemaining.Length) throw new ArgumentOutOfRangeException(nameof(load));
        _recoveryRemaining[index] = RecoverySeconds;
    }

    internal void Advance(float delta)
    {
        if (!float.IsFinite(delta) || delta < 0f) throw new ArgumentOutOfRangeException(nameof(delta));
        for (int i = 0; i < _recoveryRemaining.Length; i++)
            _recoveryRemaining[i] = Math.Max(0f, _recoveryRemaining[i] - delta);
    }

    internal void Reset() => Array.Clear(_recoveryRemaining);
}
