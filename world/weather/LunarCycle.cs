using Godot;
using System;

public enum LunarCycleMode
{
    LockedFullMoon,
    Synodic,
}

public readonly record struct LunarObservation(Vector3 Direction, float IlluminatedFraction, float Brightness, bool IsSynodic);

internal static class LunarCycle
{
    internal const double SynodicMonthDays = 29.53059;
    private const double PlaybackSecondsPerMonth = SynodicMonthDays * IslandClock.DaySeconds;
    private static readonly double Obliquity = Mathf.DegToRad(23.44);
    private static readonly double AutumnSolarLongitude = Math.PI - Math.Asin(Math.Sin(IslandClock.AutumnDeclination) / Math.Sin(Obliquity));
    private static readonly double SolarRightAscension = RightAscension(AutumnSolarLongitude);

    internal static double PhaseAt(double playbackSeconds) =>
        (Math.PI + Math.Tau * ((playbackSeconds % PlaybackSecondsPerMonth) / PlaybackSecondsPerMonth)) % Math.Tau;

    internal static LunarObservation Observe(double hour, double phase, Vector3 solarDirection)
    {
        // The solar season is fixed, so the circular lunar orbit follows the same ecliptic year-round.
        double longitude = AutumnSolarLongitude + phase;
        float declination = (float)Math.Asin(Math.Sin(Obliquity) * Math.Sin(longitude));
        float rightAscensionOffset = (float)(RightAscension(longitude) - SolarRightAscension);
        var direction = IslandClock.CelestialDirection(hour, declination, rightAscensionOffset);
        var cosPhaseAngle = Mathf.Clamp(-solarDirection.Dot(direction), -1f, 1f);
        float phaseAngle = Mathf.Acos(cosPhaseAngle);
        float illuminatedFraction = (1f + cosPhaseAngle) * 0.5f;
        float brightness = (Mathf.Sin(phaseAngle) + (Mathf.Pi - phaseAngle) * cosPhaseAngle) / Mathf.Pi;
        return new(direction, illuminatedFraction, Mathf.Clamp(brightness, 0f, 1f), true);
    }

    private static double RightAscension(double longitude) =>
        Math.Atan2(Math.Cos(Obliquity) * Math.Sin(longitude), Math.Cos(longitude));
}
