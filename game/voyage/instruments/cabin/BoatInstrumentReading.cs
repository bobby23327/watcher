using Godot;
using System;
using Watcher.Domain.Magnetic;

public readonly record struct BoatInstrumentReading(float Heading, float CompassOffset, float WaterSpeedMps,
    float EngineRpm, float VoltageScale, float FuelFraction, float OilTemperatureC, Vector3 ApparentGravity,
    Vector3 RelativeWind, MagneticSample? Magnetic = null, Basis? BoatBasis = null)
{
    internal void Validate()
    {
        AssertFinite(Heading, nameof(Heading));
        AssertFinite(CompassOffset, nameof(CompassOffset));
        AssertFinite(WaterSpeedMps, nameof(WaterSpeedMps));
        AssertNonnegative(EngineRpm, nameof(EngineRpm));
        AssertNonnegative(VoltageScale, nameof(VoltageScale));
        if (!float.IsFinite(FuelFraction) || FuelFraction < 0f || FuelFraction > 1f)
            throw new ArgumentOutOfRangeException(nameof(FuelFraction));
        AssertFinite(OilTemperatureC, nameof(OilTemperatureC));
        if (!ApparentGravity.IsFinite()) throw new ArgumentOutOfRangeException(nameof(ApparentGravity));
        if (!RelativeWind.IsFinite()) throw new ArgumentOutOfRangeException(nameof(RelativeWind));
        if (Magnetic is { } sample) sample.Validate();
    }

    private static void AssertFinite(float value, string name)
    {
        if (!float.IsFinite(value)) throw new ArgumentOutOfRangeException(name);
    }

    private static void AssertNonnegative(float value, string name)
    {
        if (!float.IsFinite(value) || value < 0f) throw new ArgumentOutOfRangeException(name);
    }
}
