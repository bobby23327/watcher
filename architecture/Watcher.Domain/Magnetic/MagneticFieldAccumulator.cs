using System;
using System.Numerics;

namespace Watcher.Domain.Magnetic;

// Stack-allocated accumulator for zero-allocation 3D magnetic field synthesis.
public struct MagneticFieldAccumulator
{
    private const float VerticalDipDominanceRatio = 0.52f;
    private const float ElectromagneticAnomalyWeight = 0.65f;
    private const float MinDistanceSquared = 1e-6f;
    private const float AuroraMaxYawRadians = 0.14f;
    private const float AuroraMaxTurbulence = 0.22f;
    private const float AuroraMaxDipComponent = 0.11f;
    private const float DeadCalmYawBaseRadians = 0.042f;
    private const float DeadCalmYawWaveRadians = 0.014f;
    private const float DeadCalmTurbulence = 0.09f;

    private Vector3 _field;
    private float _em;
    private float _turbulence;
    private float _spinRate;
    private float _dominantWeight;
    private MagneticAnomalyKind _dominantKind;

    public static MagneticFieldAccumulator CreateEarthBaseline() => new()
    {
        _field = MagneticSample.EarthNorth,
    };

    public void AddGlobalDeadCalm(double timeSeconds)
    {
        MagneticValidation.RequireFinite(timeSeconds, nameof(timeSeconds));
        float angle = DeadCalmYawBaseRadians + DeadCalmYawWaveRadians * MathF.Sin((float)(timeSeconds * 0.42));
        AddGlobalDirectionRotation(angle, 0f, DeadCalmTurbulence, 0f, MagneticAnomalyKind.DeadCalm, 0.12f);
    }

    public void AddGlobalGeomagneticStorm(float substormExcess, double timeSeconds)
    {
        MagneticValidation.RequireUnit(substormExcess, nameof(substormExcess));
        MagneticValidation.RequireFinite(timeSeconds, nameof(timeSeconds));
        if (substormExcess <= 0f) return;

        float sway = 0.62f * MathF.Sin((float)(timeSeconds * 0.37))
            + 0.38f * MathF.Sin((float)(timeSeconds * 0.91 + 1.4));
        float angle = AuroraMaxYawRadians * substormExcess * sway;
        float dip = AuroraMaxDipComponent * substormExcess * (0.55f + 0.45f * MathF.Sin((float)(timeSeconds * 0.53 + 0.7)));
        float turbulence = AuroraMaxTurbulence * substormExcess;
        AddGlobalDirectionRotation(angle, dip, turbulence, substormExcess * 0.18f,
            MagneticAnomalyKind.GeomagneticStorm, substormExcess * 0.45f);
    }

    public void AddSource(Vector3 samplePosition, in MagneticSourceSpec source, double timeSeconds)
    {
        MagneticValidation.RequireFinite(samplePosition, nameof(samplePosition));
        MagneticValidation.RequireFinite(timeSeconds, nameof(timeSeconds));
        source.Validate();

        Vector3 offset = source.Position - samplePosition;
        float weight = SpatialWeight(offset, source.CoreRadius, source.OuterRadius);
        if (weight <= 0f) return;

        ApplySourceContribution(offset, source, weight, timeSeconds);
    }

    public void AddGlobalStoryBias(Vector3 targetDirection, float strength, float turbulence,
        float electromagneticInterference, float spinRateRadiansPerSecond)
    {
        MagneticValidation.RequireFinite(targetDirection, nameof(targetDirection));
        MagneticValidation.RequireFinite(strength, nameof(strength));
        MagneticValidation.RequireUnit(turbulence, nameof(turbulence));
        MagneticValidation.RequireUnit(electromagneticInterference, nameof(electromagneticInterference));
        MagneticValidation.RequireFinite(spinRateRadiansPerSecond, nameof(spinRateRadiansPerSecond));

        float length = targetDirection.Length();
        if (length > 1e-5f && strength != 0f)
            _field += (targetDirection / length) * strength;
        AccumulateDisturbance(turbulence, electromagneticInterference, spinRateRadiansPerSecond,
            MagneticAnomalyKind.StoryOverride, MathF.Max(MathF.Abs(strength), MathF.Max(turbulence, electromagneticInterference)));
    }

    public readonly MagneticSample Resolve()
    {
        Vector3 delta = _field - MagneticSample.EarthNorth;
        float deviation = Math.Clamp(delta.Length(), 0f, 1f);
        float spinFactor = Math.Clamp(MathF.Abs(_spinRate) / 4f, 0f, 1f);
        float anomaly = Math.Clamp(
            MathF.Max(MathF.Max(deviation, _turbulence), MathF.Max(_em * ElectromagneticAnomalyWeight, spinFactor)),
            0f, 1f);
        MagneticAnomalyKind kind = anomaly <= 0.005f ? MagneticAnomalyKind.None : _dominantKind;
        return new(_field, _em, _turbulence, anomaly, kind, _spinRate);
    }

    private void ApplySourceContribution(Vector3 offset, in MagneticSourceSpec source, float weight, double timeSeconds)
    {
        float turbulence = source.Turbulence * weight;
        float em = source.ElectromagneticStrength * weight;
        float spin = source.SpinRateRadiansPerSecond * weight;
        Vector3 delta = SourceVectorDelta(offset, source, weight, timeSeconds);
        _field += delta;

        MagneticAnomalyKind kind = ClassifySource(source, delta, turbulence);
        float importance = MathF.Max(delta.Length(), MathF.Max(turbulence, em));
        AccumulateDisturbance(turbulence, em, spin, kind, importance);
    }

    private static Vector3 SourceVectorDelta(Vector3 offset, in MagneticSourceSpec source, float weight, double timeSeconds)
    {
        return source.Kind switch
        {
            MagneticSourceKind.PointAttractor or MagneticSourceKind.StoryTarget =>
                AttractionVector(offset, source.Strength * weight),
            MagneticSourceKind.DirectionalBias =>
                DirectionalVector(source.Direction, source.Strength * weight),
            MagneticSourceKind.TurbulenceZone =>
                TurbulentSwirlVector(source.Strength * weight, timeSeconds),
            _ => Vector3.Zero,
        };
    }

    private static Vector3 AttractionVector(Vector3 offset, float magnitude)
    {
        float lengthSquared = offset.LengthSquared();
        if (lengthSquared <= MinDistanceSquared || magnitude == 0f) return Vector3.Zero;
        return (offset / MathF.Sqrt(lengthSquared)) * magnitude;
    }

    private static Vector3 DirectionalVector(Vector3 direction, float magnitude)
    {
        float lengthSquared = direction.LengthSquared();
        if (lengthSquared <= MinDistanceSquared || magnitude == 0f) return Vector3.Zero;
        return (direction / MathF.Sqrt(lengthSquared)) * magnitude;
    }

    private static Vector3 TurbulentSwirlVector(float magnitude, double timeSeconds)
    {
        if (magnitude == 0f) return Vector3.Zero;
        float angle = (float)(timeSeconds * 2.35 + 0.65 * Math.Sin(timeSeconds * 4.9));
        float vertical = 0.25f * MathF.Sin((float)(timeSeconds * 3.7 + 0.8));
        return new Vector3(MathF.Sin(angle), vertical, -MathF.Cos(angle)) * magnitude;
    }

    private static MagneticAnomalyKind ClassifySource(in MagneticSourceSpec source, Vector3 delta, float turbulence)
    {
        if (source.IsStory || source.Kind == MagneticSourceKind.StoryTarget)
            return MagneticAnomalyKind.StoryOverride;
        if (source.Kind == MagneticSourceKind.TurbulenceZone)
            return MagneticAnomalyKind.Turbulence;
        float horizontal = MathF.Sqrt(delta.X * delta.X + delta.Z * delta.Z);
        if (MathF.Abs(delta.Y) > horizontal * VerticalDipDominanceRatio && MathF.Abs(delta.Y) > 0.18f)
            return MagneticAnomalyKind.VerticalDip;
        return turbulence > delta.Length() ? MagneticAnomalyKind.Turbulence : MagneticAnomalyKind.Attractor;
    }

    private void AddGlobalDirectionRotation(float clockwiseYaw, float dipComponent, float turbulence,
        float em, MagneticAnomalyKind kind, float importance)
    {
        Vector3 rotated = new(MathF.Sin(clockwiseYaw), dipComponent, -MathF.Cos(clockwiseYaw));
        _field += rotated - MagneticSample.EarthNorth;
        AccumulateDisturbance(turbulence, em, 0f, kind, importance);
    }

    private void AccumulateDisturbance(float turbulence, float em, float spinRate,
        MagneticAnomalyKind kind, float importance)
    {
        _turbulence = 1f - (1f - _turbulence) * (1f - turbulence);
        _em = MathF.Max(_em, em);
        _spinRate += spinRate;
        if (importance > _dominantWeight)
        {
            _dominantWeight = importance;
            _dominantKind = kind;
        }
    }

    private static float SpatialWeight(Vector3 offset, float coreRadius, float outerRadius)
    {
        float distanceSquared = offset.LengthSquared();
        if (distanceSquared >= outerRadius * outerRadius) return 0f;
        float distance = MathF.Sqrt(distanceSquared);
        return 1f - MagneticAngles.SmoothStep(coreRadius, outerRadius, distance);
    }
}
