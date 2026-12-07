using System;

namespace Watcher.Domain.Voyage;

public struct HazardLifecycle
{
    private const float InitialAgeSeconds = 0.05f;
    private readonly float _spinUpSeconds;
    private readonly float _decayStartSeconds;
    private readonly float _endSeconds;
    private float _ageSeconds;
    private float _decayScale;

    public HazardLifecycle(float spinUpSeconds, float sustainSeconds, float spinDownSeconds, float initialStrength)
    {
        if (!float.IsFinite(spinUpSeconds) || spinUpSeconds <= 0f) throw new ArgumentOutOfRangeException(nameof(spinUpSeconds));
        if (!float.IsFinite(sustainSeconds) || sustainSeconds < 0f) throw new ArgumentOutOfRangeException(nameof(sustainSeconds));
        if (!float.IsFinite(spinDownSeconds) || spinDownSeconds <= 0f) throw new ArgumentOutOfRangeException(nameof(spinDownSeconds));
        if (initialStrength is < 0f or > 1f || !float.IsFinite(initialStrength))
            throw new ArgumentOutOfRangeException(nameof(initialStrength));
        _spinUpSeconds = spinUpSeconds;
        _decayStartSeconds = spinUpSeconds + sustainSeconds;
        _endSeconds = _decayStartSeconds + spinDownSeconds;
        _ageSeconds = InitialAgeSeconds;
        _decayScale = 1f;
        Strength = initialStrength;
    }

    public float Strength { get; private set; }
    public bool IsRetiring { get; private set; }
    public readonly bool IsFinished => _ageSeconds >= _endSeconds;

    public void RetireEarly()
    {
        if (IsRetiring) return;
        IsRetiring = true;
        if (_ageSeconds >= _decayStartSeconds) return;
        _ageSeconds = _decayStartSeconds;
        _decayScale = Strength;
    }

    public void Advance(float seconds)
    {
        if (!float.IsFinite(seconds) || seconds < 0f) throw new ArgumentOutOfRangeException(nameof(seconds));
        _ageSeconds += seconds;
        Strength = _decayScale * SampleEnvelope(_ageSeconds, _spinUpSeconds, _decayStartSeconds, _endSeconds);
    }

    internal static float SampleEnvelope(float age, float spinUp, float decayStart, float end)
    {
        if (age <= 0f) return 0f;
        if (age < spinUp) return Smooth01(age / spinUp);
        if (age <= decayStart) return 1f;
        if (age >= end) return 0f;
        return 1f - Smooth01((age - decayStart) / (end - decayStart));
    }

    private static float Smooth01(float t) => t * t * (3f - 2f * t);
}
