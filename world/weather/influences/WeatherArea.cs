using Godot;
using System;

/// <summary>A horizontal footprint in world metres, independent of the observer and altitude.</summary>
public readonly record struct WeatherArea
{
    public static WeatherArea Global => default;
    public Vector2 Center { get; }
    public float Radius { get; }
    public float Feather { get; }
    public bool IsGlobal => Radius == 0;

    private WeatherArea(Vector2 center, float radius, float feather) =>
        (Center, Radius, Feather) = (center, radius, feather);

    public static WeatherArea Circle(Vector2 centerXZ, float radiusMeters, float featherMeters)
    {
        if (!centerXZ.IsFinite()) throw new ArgumentOutOfRangeException(nameof(centerXZ));
        if (!float.IsFinite(radiusMeters) || radiusMeters <= 0)
            throw new ArgumentOutOfRangeException(nameof(radiusMeters));
        if (!float.IsFinite(featherMeters) || featherMeters < 0 || featherMeters > radiusMeters)
            throw new ArgumentOutOfRangeException(nameof(featherMeters));
        return new(centerXZ, radiusMeters, featherMeters);
    }

    internal float Weight(Vector3 point)
    {
        if (IsGlobal) return 1;
        float distance = Center.DistanceTo(new Vector2(point.X, point.Z));
        if (distance >= Radius) return 0;
        if (distance <= Radius - Feather) return 1;
        return 1 - Mathf.SmoothStep(Radius - Feather, Radius, distance);
    }
}
