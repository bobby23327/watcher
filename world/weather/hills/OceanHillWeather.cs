using Godot;
using System;

internal sealed class OceanHillWeather
{
    private const float FullWindMetersPerSecond = 26f, FullRainMillimetersPerHour = 60f;
    private const float CalmStrength = 0.28f, WindStrength = 0.49f, RainStrength = 0.03f, DrivenRainStrength = 0.20f;
    private const float RiseSecondsToNinetyPercent = 12f, FallSecondsToNinetyPercent = 30f;
    private float _target = CalmStrength;
    private bool _hasRegionalReading;
    internal float Strength { get; private set; } = CalmStrength;

    internal static float Target(float windMetersPerSecond, float rainMillimetersPerHour)
    {
        if (!float.IsFinite(windMetersPerSecond) || windMetersPerSecond < 0f)
            throw new ArgumentOutOfRangeException(nameof(windMetersPerSecond));
        if (!float.IsFinite(rainMillimetersPerHour) || rainMillimetersPerHour < 0f)
            throw new ArgumentOutOfRangeException(nameof(rainMillimetersPerHour));
        float wind = Mathf.Min(windMetersPerSecond / FullWindMetersPerSecond, 1f);
        wind *= wind;
        float rain = Mathf.SmoothStep(0f, 1f, rainMillimetersPerHour / FullRainMillimetersPerHour);
        return CalmStrength + WindStrength * wind + RainStrength * rain + DrivenRainStrength * wind * rain;
    }

    internal void SetRegionalReading(AirConditions air)
    {
        _target = Target(air.WindSpeed, air.RainRate);
        if (_hasRegionalReading) return;
        Strength = _target;
        _hasRegionalReading = true;
    }

    internal void Advance(float elapsed)
    {
        if (!float.IsFinite(elapsed) || elapsed < 0f) throw new ArgumentOutOfRangeException(nameof(elapsed));
        if (elapsed == 0f || Strength == _target) return;
        float duration = _target > Strength ? RiseSecondsToNinetyPercent : FallSecondsToNinetyPercent;
        float remaining = Mathf.Exp(-Mathf.Log(10f) * elapsed / duration);
        Strength = _target + (Strength - _target) * remaining;
    }

    internal void Restore(float? strength)
    {
        if (strength is float value && (!float.IsFinite(value) || value is < 0f or > 1f))
            throw new ArgumentOutOfRangeException(nameof(strength));
        Strength = strength ?? _target;
        _hasRegionalReading |= strength.HasValue;
    }
}
