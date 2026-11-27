using Godot;
using System;

public readonly record struct RainInfluence
{
    public enum Mode { AtLeast, Override }
    public Mode Composition { get; }
    public float Rate { get; }

    private RainInfluence(Mode composition, float rate)
    {
        if (!float.IsFinite(rate) || rate < 0 || rate > 100)
            throw new ArgumentOutOfRangeException(nameof(rate));
        Composition = composition;
        Rate = rate;
    }

    public static RainInfluence AtLeast(float rate) => new(Mode.AtLeast, rate);
    public static RainInfluence Override(float rate) => new(Mode.Override, rate);

    internal float Apply(float current, float weight) => Composition == Mode.AtLeast
        ? Mathf.Max(current, Rate * weight) : Mathf.Lerp(current, Rate, weight);
}

/// <summary>Durations use environment seconds. The total lifetime includes both fade intervals.</summary>
public sealed class WeatherInfluence
{
    public WeatherArea Area { get; }
    public double DurationSeconds { get; }
    public HorizontalWind? Wind { get; }
    public RainInfluence? Rain { get; }
    public int Priority { get; }
    public float? Mammatus { get; }
    public double FadeInSeconds { get; }
    public double FadeOutSeconds { get; }

    public WeatherInfluence(WeatherArea area, double durationSeconds, HorizontalWind? wind = null,
        RainInfluence? rain = null, int priority = 0, double fadeInSeconds = 0.5, double fadeOutSeconds = 0.5, float? mammatus = null)
    {
        if (mammatus.HasValue && (!float.IsFinite(mammatus.Value) || mammatus < 0 || mammatus > 1))
            throw new ArgumentOutOfRangeException(nameof(mammatus));
        if (wind == null && rain == null && mammatus == null)
            throw new ArgumentException("A weather influence must affect wind, rain or cloud cover.");
        if (!double.IsFinite(durationSeconds) || durationSeconds <= 0)
            throw new ArgumentOutOfRangeException(nameof(durationSeconds));
        if (!double.IsFinite(fadeInSeconds) || fadeInSeconds < 0)
            throw new ArgumentOutOfRangeException(nameof(fadeInSeconds));
        if (!double.IsFinite(fadeOutSeconds) || fadeOutSeconds < 0)
            throw new ArgumentOutOfRangeException(nameof(fadeOutSeconds));
        (Area, DurationSeconds, Wind, Rain, Priority, FadeInSeconds, FadeOutSeconds, Mammatus) =
            (area, durationSeconds, wind, rain, priority, fadeInSeconds, fadeOutSeconds, mammatus);
    }

    internal AirConditions Apply(AirConditions air, float weight)
    {
        float rain = Rain?.Apply(air.RainRate, weight) ?? air.RainRate;
        if (Wind is not HorizontalWind wind)
            return rain == air.RainRate ? air : new(air.WindFromDegrees, air.WindSpeed, rain);
        var result = BlendWind(air.Wind, wind, weight);
        return new(result.FromDegrees, result.Speed, rain);
    }

    internal static HorizontalWind BlendWind(HorizontalWind baseline, HorizontalWind target, float weight)
    {
        float arc = Mathf.PosMod(target.FromDegrees - baseline.FromDegrees + 180, 360) - 180;
        float bearing = Mathf.PosMod(baseline.FromDegrees + arc * weight, 360);
        return new(bearing, Mathf.Lerp(baseline.Speed, target.Speed, weight));
    }
}
