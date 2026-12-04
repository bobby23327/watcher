using System;
using System.Numerics;

namespace Watcher.Domain.Magnetic;

public enum MagneticAnomalyKind
{
    None = 0,
    Attractor = 1,
    Turbulence = 2,
    VerticalDip = 3,
    GeomagneticStorm = 4,
    DeadCalm = 5,
    StoryOverride = 6,
}

public enum MagneticSourceKind
{
    PointAttractor = 0,
    TurbulenceZone = 1,
    DirectionalBias = 2,
    StoryTarget = 3,
}

public readonly record struct MagneticSample(
    Vector3 FieldVector,
    float ElectromagneticInterference,
    float Turbulence,
    float AnomalyIntensity,
    MagneticAnomalyKind DominantKind,
    float SpinRateRadiansPerSecond)
{
    public static readonly Vector3 EarthNorth = new(0f, 0f, -1f);

    public static MagneticSample Nominal => new(EarthNorth, 0f, 0f, 0f, MagneticAnomalyKind.None, 0f);

    public float HorizontalStrength => MathF.Sqrt(FieldVector.X * FieldVector.X + FieldVector.Z * FieldVector.Z);

    // Clockwise radians from chart north (-Z) toward east (+X), in [0, 2pi).
    public float BearingRadians => MagneticAngles.WrapPositive(MathF.Atan2(FieldVector.X, -FieldVector.Z));

    // Positive tilts the north tip upward toward the glass; negative pulls it down toward the dial.
    public float DipRadians => MathF.Atan2(FieldVector.Y, MathF.Max(HorizontalStrength, 0.05f));

    public void Validate()
    {
        MagneticValidation.RequireFinite(FieldVector, nameof(FieldVector));
        MagneticValidation.RequireUnit(ElectromagneticInterference, nameof(ElectromagneticInterference));
        MagneticValidation.RequireUnit(Turbulence, nameof(Turbulence));
        MagneticValidation.RequireUnit(AnomalyIntensity, nameof(AnomalyIntensity));
        if (!Enum.IsDefined(DominantKind)) throw new ArgumentOutOfRangeException(nameof(DominantKind));
        MagneticValidation.RequireFinite(SpinRateRadiansPerSecond, nameof(SpinRateRadiansPerSecond));
    }
}

public readonly record struct MagneticSourceSpec(
    MagneticSourceKind Kind,
    Vector3 Position,
    float Strength,
    float CoreRadius,
    float OuterRadius,
    float Turbulence,
    float ElectromagneticStrength,
    Vector3 Direction = default,
    float SpinRateRadiansPerSecond = 0f,
    bool IsStory = false)
{
    public void Validate()
    {
        if (!Enum.IsDefined(Kind)) throw new ArgumentOutOfRangeException(nameof(Kind));
        MagneticValidation.RequireFinite(Position, nameof(Position));
        MagneticValidation.RequireFinite(Strength, nameof(Strength));
        if (MathF.Abs(Strength) > 64f) throw new ArgumentOutOfRangeException(nameof(Strength));
        MagneticValidation.RequireFinite(CoreRadius, nameof(CoreRadius));
        MagneticValidation.RequireFinite(OuterRadius, nameof(OuterRadius));
        if (CoreRadius < 0f || OuterRadius <= 0f || CoreRadius > OuterRadius)
            throw new ArgumentOutOfRangeException(nameof(OuterRadius));
        MagneticValidation.RequireUnit(Turbulence, nameof(Turbulence));
        MagneticValidation.RequireUnit(ElectromagneticStrength, nameof(ElectromagneticStrength));
        MagneticValidation.RequireFinite(Direction, nameof(Direction));
        MagneticValidation.RequireFinite(SpinRateRadiansPerSecond, nameof(SpinRateRadiansPerSecond));
    }
}

internal static class MagneticAngles
{
    internal const float Tau = MathF.PI * 2f;

    internal static float WrapPositive(float radians)
    {
        float wrapped = radians % Tau;
        return wrapped < 0f ? wrapped + Tau : wrapped;
    }

    internal static float ShortestDifference(float from, float to)
    {
        float delta = (to - from) % Tau;
        if (delta > MathF.PI) delta -= Tau;
        else if (delta < -MathF.PI) delta += Tau;
        return delta;
    }

    internal static float SmoothStep(float edge0, float edge1, float value)
    {
        if (edge1 <= edge0) return value >= edge1 ? 1f : 0f;
        float t = Math.Clamp((value - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }
}

internal static class MagneticValidation
{
    internal static void RequireFinite(float value, string name)
    {
        if (!float.IsFinite(value)) throw new ArgumentOutOfRangeException(name, value, "Value must be finite.");
    }

    internal static void RequireFinite(double value, string name)
    {
        if (!double.IsFinite(value)) throw new ArgumentOutOfRangeException(name, value, "Value must be finite.");
    }

    internal static void RequireFinite(Vector3 value, string name)
    {
        if (!float.IsFinite(value.X) || !float.IsFinite(value.Y) || !float.IsFinite(value.Z))
            throw new ArgumentOutOfRangeException(name, value, "Vector must be finite.");
    }

    internal static void RequireUnit(float value, string name)
    {
        if (!float.IsFinite(value) || value is < 0f or > 1f)
            throw new ArgumentOutOfRangeException(name, value, "Value must be between 0 and 1.");
    }
}
