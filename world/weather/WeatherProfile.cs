using Godot;
using System;
using SeaState = WatchStation.SeaState;

public enum WeatherPreset { SeaBreeze = 0, Squall = 1, DeadCalm = 2, Supercell = 3, Mammatus = 4, Thundershower = 5 }

internal static class WeatherPresets
{
    internal static WeatherPreset ToPreset(this SeaState state) => state switch
    {
        SeaState.BlueHour => WeatherPreset.SeaBreeze,
        SeaState.Squall => WeatherPreset.Squall,
        SeaState.DeadCalm => WeatherPreset.DeadCalm,
        _ => throw new ArgumentOutOfRangeException(nameof(state))
    };

    internal static SeaState InitialSea(this WeatherPreset preset) => preset switch
    {
        WeatherPreset.Squall => SeaState.Squall,
        WeatherPreset.DeadCalm => SeaState.DeadCalm,
        WeatherPreset.SeaBreeze or WeatherPreset.Supercell or WeatherPreset.Mammatus or WeatherPreset.Thundershower
            => SeaState.BlueHour,
        _ => throw new ArgumentOutOfRangeException(nameof(preset))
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
    public const float DefaultBearing = 234;
    public const float FairSpeed = 4;
    public const float GaleSpeed = 18;
    public static readonly Vector2 DefaultHeading = Vector2.Down.Rotated(Mathf.DegToRad(DefaultBearing));
    public float WindFromDegrees { get; }
    public float WindSpeed { get; }
    public float RainRate { get; }

    public AirConditions(float windFromDegrees, float windSpeed, float rainRate)
    {
        if (!float.IsFinite(windFromDegrees) || windFromDegrees < 0 || windFromDegrees > 360)
            throw new ArgumentOutOfRangeException(nameof(windFromDegrees));
        if (!float.IsFinite(windSpeed) || windSpeed < 0 || windSpeed > 40)
            throw new ArgumentOutOfRangeException(nameof(windSpeed));
        if (!float.IsFinite(rainRate) || rainRate < 0 || rainRate > 100)
            throw new ArgumentOutOfRangeException(nameof(rainRate));
        WindFromDegrees = windFromDegrees % 360;
        WindSpeed = windSpeed;
        RainRate = rainRate;
    }

    // A northerly blows toward world +Z (south).
    public Vector2 Heading => Vector2.Down.Rotated(Mathf.DegToRad(WindFromDegrees));
    public Vector2 Velocity => Heading * WindSpeed;

    internal AirConditions BlendTo(AirConditions target, float weight)
    {
        float arc = Mathf.PosMod(target.WindFromDegrees - WindFromDegrees + 180, 360) - 180;
        return new(Mathf.PosMod(WindFromDegrees + arc * weight, 360),
            Mathf.Lerp(WindSpeed, target.WindSpeed, weight), Mathf.Lerp(RainRate, target.RainRate, weight));
    }
}
