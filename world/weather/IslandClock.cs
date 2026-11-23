using Godot;
using System;

[Tool]
[GlobalClass]
public partial class IslandClock : Node
{
    public enum Rate
    {
        Half,
        Standard,
        Double,
    }

    [Signal]
    public delegate void MinuteChangedEventHandler(int minuteOfDay);

    [Signal]
    public delegate void RateChangedEventHandler(Rate rate);

    public const float HoursPerDay = 24.0f;
    public const int MinutesPerHour = 60;
    public const float DaySeconds = 20.0f * 60.0f;
    public static readonly Godot.Collections.Array<float> RateMultipliers = new() { 0.5f, 1.0f, 2.0f };
    public static readonly float Latitude = Mathf.DegToRad(61.0f);
    public static readonly float AutumnDeclination = Mathf.DegToRad(-8.0f);
    [Export(PropertyHint.Range, "0.0,23.99,0.01")]
    public float ArrivalHour { get; set; } = 12.0f;
    public float Hour = 12.0f;
    public Rate CurrentRate = Rate.Standard;
    public int MinuteOfDay
    {
        get => Mathf.FloorToInt(Hour * MinutesPerHour);
    }

    public override void _Ready()
    {
        var status = SetHour(ArrivalHour);
        if (status != Error.Ok)
            throw new InvalidOperationException("Arrival hour must be within the solar day.");
        SetProcess(!Engine.IsEditorHint());
    }

    public Error SetHour(float value)
    {
        if (!float.IsFinite(value) || value < 0.0f || value >= HoursPerDay)
            return Error.InvalidParameter;
        var previous = MinuteOfDay;
        Hour = value;
        if (MinuteOfDay != previous)
        {
            EmitSignal(SignalName.MinuteChanged, MinuteOfDay);
        }
        return Error.Ok;
    }

    public Error SetRate(Rate value)
    {
        if (!Enum.IsDefined(typeof(Rate), value))
            return Error.InvalidParameter;
        CurrentRate = value;
        EmitSignal(SignalName.RateChanged, (int)CurrentRate);
        return Error.Ok;
    }

    public override void _Process(double deltaSeconds)
    {
        float delta = (float)deltaSeconds;
        var elapsed = delta * HoursPerDay / DaySeconds * (float)RateMultipliers[(int)CurrentRate];
        SetHour(Mathf.PosMod(Hour + elapsed, HoursPerDay));
    }

    public Vector3 SunDirection()
    {
        var angle = Mathf.Tau * (Hour / HoursPerDay - 0.5f);
        var meridian = Mathf.Cos(AutumnDeclination) * Mathf.Cos(angle);
        var northPole = Mathf.Sin(AutumnDeclination);
        return new Vector3(-Mathf.Cos(AutumnDeclination) * Mathf.Sin(angle), meridian * Mathf.Cos(Latitude) + northPole * Mathf.Sin(Latitude), meridian * Mathf.Sin(Latitude) - northPole * Mathf.Cos(Latitude));
    }
}
