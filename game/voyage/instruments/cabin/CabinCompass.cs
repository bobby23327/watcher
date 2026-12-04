using Godot;
using Watcher.Domain.Magnetic;
using NumVec3 = System.Numerics.Vector3;

internal struct CabinCompass
{
    private const float BoatSeedOffset = 1.73f;
    private CompassNeedleState _needle;
    private CompassGimbalState _gimbal;

    internal float NeedleYaw { get; private set; }
    internal float NeedleDip { get; private set; }
    internal Vector2 GimbalTilt { get; private set; }
    internal float GimbalStopImpact { get; private set; }
    internal float GlassContactImpact { get; private set; }
    internal float AnomalyIntensity { get; private set; }

    internal void Follow(in BoatInstrumentReading reading, float delta)
    {
        var sample = ResolveSample(reading);
        var basis = reading.BoatBasis?.Orthonormalized() ?? new Basis(Vector3.Up, -reading.Heading);
        Follow(sample, basis, reading.ApparentGravity, delta);
    }

    internal void Follow(in MagneticSample sample, Basis boatBasis, Vector3 apparentGravity, float delta)
    {
        var right = boatBasis.X;
        var forward = -boatBasis.Z;
        var output = _needle.Step(sample, ToNum(right), ToNum(forward), CompassNeedleProfile.BoatLiquid, delta, BoatSeedOffset);
        var gimbal = _gimbal.Step(ToNum(apparentGravity), delta);

        NeedleYaw = output.YawRadians;
        NeedleDip = output.DipRadians;
        GlassContactImpact = output.GlassContactImpulse;
        AnomalyIntensity = output.AnomalyIntensity;
        GimbalTilt = new(gimbal.PitchRadians, gimbal.RollRadians);
        GimbalStopImpact = gimbal.StopImpactSpeed;
    }

    private static MagneticSample ResolveSample(in BoatInstrumentReading reading)
    {
        if (reading.Magnetic is { } sample) return sample;
        float offset = reading.CompassOffset;
        if (Mathf.IsZeroApprox(offset)) return MagneticSample.Nominal;
        var dir = new NumVec3(Mathf.Sin(offset), 0f, -Mathf.Cos(offset));
        float anomaly = Mathf.Clamp(Mathf.Abs(Mathf.Wrap(offset, -Mathf.Pi, Mathf.Pi)) / 0.65f, 0f, 1f);
        return new(dir, 0f, 0f, anomaly, MagneticAnomalyKind.Attractor, 0f);
    }

    private static NumVec3 ToNum(Vector3 v) => new(v.X, v.Y, v.Z);
}
