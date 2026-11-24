using Godot;
using System;

[Tool, GlobalClass]
public partial class WeatherRainAreaEffect : WeatherStageEffect
{
    [Export] public Vector2 CenterOffsetMeters { get; set; }
    [Export(PropertyHint.Range, "0.1,10000,0.1,or_greater,suffix:m")]
    public float RadiusMeters { get; set; } = 100;
    [Export(PropertyHint.Range, "0,10000,0.1,or_greater,suffix:m")]
    public float FeatherMeters { get; set; } = 20;
    [Export(PropertyHint.Range, "0,100,0.1,suffix:mm/h")]
    public float RainRate { get; set; } = 24;

    public override void Validate()
    {
        WeatherArea.Circle(CenterOffsetMeters, RadiusMeters, FeatherMeters);
        RainInfluence.AtLeast(RainRate);
    }

    public override IDisposable Activate(Weather weather, double durationSeconds)
    {
        ArgumentNullException.ThrowIfNull(weather);
        var origin = weather.GlobalPosition;
        var area = WeatherArea.Circle(new Vector2(origin.X, origin.Z) + CenterOffsetMeters, RadiusMeters, FeatherMeters);
        return weather.AddInfluence(new WeatherInfluence(area, durationSeconds, rain: RainInfluence.AtLeast(RainRate)));
    }
}
