using Godot;
using System;
using Watcher.Domain.Weather;
using SeaState = WatchStation.SeaState;

public enum WeatherPreset { SeaBreeze = 0, Squall = 1, DeadCalm = 2, Supercell = 3, Mammatus = 4, Thundershower = 5 }

internal static class WeatherPresets
{
    internal static HorizontalWind DefaultWind(this SeaState state) => new(AirConditions.DefaultBearing, state switch
    {
        SeaState.BlueHour => AirConditions.FairSpeed,
        SeaState.Squall => AirConditions.GaleSpeed,
        SeaState.DeadCalm => 0,
        _ => throw new ArgumentOutOfRangeException(nameof(state))
    });

    internal static WeatherPreset ToPreset(this SeaState state) => state switch
    {
        SeaState.BlueHour => WeatherPreset.SeaBreeze,
        SeaState.Squall => WeatherPreset.Squall,
        SeaState.DeadCalm => WeatherPreset.DeadCalm,
        _ => throw new ArgumentOutOfRangeException(nameof(state))
    };

}

[Tool, GlobalClass]
public partial class WeatherProfile : Resource
{
    [Export(PropertyHint.Range, "0,360,1,degrees")]
    public float WindFromDegrees { get; set; } = AirConditions.DefaultBearing;
    [Export(PropertyHint.Range, "0,40,0.1,suffix:m/s")]
    public float WindSpeed { get; set; } = AirConditions.FairSpeed;
    [Export(PropertyHint.Range, "0,100,0.1,suffix:mm/h")]
    public float RainRate { get; set; }

    internal AirConditions Read() => new(WindFromDegrees, WindSpeed, RainRate);
}

public readonly record struct AirConditions
{
    public const float DefaultBearing = HorizontalWind.DefaultBearing;
    public const float FairSpeed = HorizontalWind.FairSpeed;
    public const float GaleSpeed = HorizontalWind.GaleSpeed;
    public static readonly Vector2 DefaultHeading = HorizontalWind.SeaBreeze.Heading;
    public HorizontalWind Wind { get; }
    public float WindFromDegrees => Wind.FromDegrees;
    public float WindSpeed => Wind.Speed;
    public float RainRate { get; }

    public AirConditions(float windFromDegrees, float windSpeed, float rainRate)
    {
        Wind = new HorizontalWind(windFromDegrees, windSpeed);
        if (!float.IsFinite(rainRate) || rainRate < 0 || rainRate > 100)
            throw new ArgumentOutOfRangeException(nameof(rainRate));
        RainRate = rainRate;
    }

    public Vector2 Heading => Wind.Heading;
    public Vector2 Velocity => Wind.Velocity;

    internal AirReading Reading => new(new WindReading(WindFromDegrees, WindSpeed), RainRate);
    internal AirConditions(AirReading reading) : this(reading.Wind.FromDegrees, reading.Wind.Speed, reading.RainRate) { }

    internal AirConditions BlendTo(AirConditions target, float weight) => new(Reading.BlendTo(target.Reading, weight));
}
