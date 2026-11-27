using Godot;

internal readonly record struct StormOutflow(Vector2 Velocity, float Tendency)
{
    internal StormOutflow Add(StormOutflow other) =>
        new(Velocity + other.Velocity, Tendency + other.Tendency);

    internal AirConditions Apply(AirConditions air)
    {
        if (Velocity == Vector2.Zero) return air;
        var wind = Apply(air.Wind);
        return new(wind.FromDegrees, wind.Speed, air.RainRate);
    }

    internal HorizontalWind Apply(HorizontalWind baseline)
    {
        if (Velocity == Vector2.Zero) return baseline;
        Vector2 wind = (baseline.Velocity + Velocity).LimitLength(40f);
        float speed = wind.Length();
        float bearing = speed > 0.001f ? Mathf.PosMod(Mathf.RadToDeg(Mathf.Atan2(-wind.X, wind.Y)), 360f) : baseline.FromDegrees;
        return new(bearing, speed);
    }
}
