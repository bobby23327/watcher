using System;

namespace Watcher.Domain.Keeper;

public enum TensionSource { None, Injury, WaterEntry, Story }

public readonly record struct TensionReading(float Level, TensionSource DominantSource);

public sealed class KeeperTension
{
    private const float WaterEntryLevel = .12f;
    private const float WaterRecoveryPerSecond = .06f;
    private float _injury, _water, _story;

    public TensionReading Current
    {
        get
        {
            if (_injury == 0f && _water == 0f && _story == 0f) return default;
            if (_injury >= _story && _injury >= _water) return new(_injury, TensionSource.Injury);
            return _story >= _water ? new(_story, TensionSource.Story) : new(_water, TensionSource.WaterEntry);
        }
    }

    public void EnterWater() => _water = WaterEntryLevel;

    public void SetStoryLevel(float level)
    {
        if (!float.IsFinite(level) || level is < 0f or > 1f) throw new ArgumentOutOfRangeException(nameof(level));
        _story = level;
    }

    public void Advance(float seconds)
    {
        if (!float.IsFinite(seconds) || seconds < 0f) throw new ArgumentOutOfRangeException(nameof(seconds));
        _water = Math.Max(0f, _water - seconds * WaterRecoveryPerSecond);
    }

    internal void SetInjury(float level) => _injury = level;
    internal void Reset() => _water = _story = 0f;
}
