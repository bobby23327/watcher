using Godot;
using Watcher.Domain.Weather;

internal readonly record struct StormOutflow(Vector2 Velocity, float Tendency)
{
    internal StormOutflow Add(StormOutflow other) =>
        new(Velocity + other.Velocity, Tendency + other.Tendency);

    internal HorizontalWind Apply(HorizontalWind baseline)
    {
        if (Velocity == Vector2.Zero) return baseline;
        Vector2 wind = baseline.Velocity + Velocity;
        float speed = Mathf.Min(wind.Length(), WindReading.MaximumSpeed);
        float bearing = speed > 0.001f ? Mathf.PosMod(Mathf.RadToDeg(Mathf.Atan2(-wind.X, wind.Y)), 360f) : baseline.FromDegrees;
        return new(bearing, speed);
    }
}
