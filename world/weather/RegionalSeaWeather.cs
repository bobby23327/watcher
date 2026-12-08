using Godot;
using System;
using Watcher.Domain.Weather;

internal sealed class RegionalSeaWeather
{
    private const float DrivenRainWindMetersPerSecond = 26f, FullRainMillimetersPerHour = 60f;
    private const float CalmStrength = 0.28f, WindStrength = 0.52f, RainStrength = 0.04f, DrivenRainStrength = 0.16f;
    private const float WindResponseExponent = 1.15f;
    private const float StrongDrySea = CalmStrength + WindStrength;
    private const float RiseSecondsToNinetyPercent = 12f, FallSecondsToNinetyPercent = 30f;
    private float _target = CalmStrength;
    private bool _hasRegionalReading;
    internal float Strength { get; private set; } = CalmStrength;
    internal float StormSwellWeight => Mathf.SmoothStep(StrongDrySea, 1f, Strength);

    internal static float Target(float windMetersPerSecond, float rainMillimetersPerHour)
    {
        if (!float.IsFinite(windMetersPerSecond) || windMetersPerSecond is < 0f or > WindReading.MaximumSpeed)
            throw new ArgumentOutOfRangeException(nameof(windMetersPerSecond));
        if (!float.IsFinite(rainMillimetersPerHour) || rainMillimetersPerHour < 0f)
            throw new ArgumentOutOfRangeException(nameof(rainMillimetersPerHour));
        float wind = MathF.Pow(Mathf.Min(windMetersPerSecond / DrivenRainWindMetersPerSecond, 1f), WindResponseExponent);
        float rain = Mathf.SmoothStep(0f, 1f, rainMillimetersPerHour / FullRainMillimetersPerHour);
        float sea = CalmStrength + WindStrength * wind + RainStrength * rain + DrivenRainStrength * wind * rain;
        float extremeWind = Mathf.SmoothStep(DrivenRainWindMetersPerSecond, WindReading.MaximumSpeed, windMetersPerSecond);
        return Mathf.Lerp(sea, 1f, extremeWind);
    }

    internal void SetRegionalReading(AirConditions air, float minimumStrength = 0f)
    {
        if (!float.IsFinite(minimumStrength) || minimumStrength is < 0f or > 1f)
            throw new ArgumentOutOfRangeException(nameof(minimumStrength));
        _target = Mathf.Max(Target(air.WindSpeed, air.RainRate), minimumStrength);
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
