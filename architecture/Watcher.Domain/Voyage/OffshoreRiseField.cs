using System;

namespace Watcher.Domain.Voyage;

public readonly record struct OffshoreRiseZone(
    float CenterX,
    float CenterZ,
    float CosYaw,
    float SinYaw,
    float HalfExtentX,
    float HalfExtentZ,
    float CornerRadius,
    float BoundingRadius)
{
    public static OffshoreRiseZone Capsule(float centerX, float centerZ, float halfExtentX, float halfExtentZ, float radius)
    {
        if (!float.IsFinite(centerX) || !float.IsFinite(centerZ))
            throw new ArgumentOutOfRangeException(nameof(centerX), "Zone center must be finite.");
        if (!float.IsFinite(halfExtentX) || halfExtentX < 0f || !float.IsFinite(halfExtentZ) || halfExtentZ < 0f)
            throw new ArgumentOutOfRangeException(nameof(halfExtentX), "Capsule half-extents must be finite and nonnegative.");
        if (!float.IsFinite(radius) || radius <= 0f)
            throw new ArgumentOutOfRangeException(nameof(radius), "Zone corner radius must be positive.");
        float bound = MathF.Sqrt(halfExtentX * halfExtentX + halfExtentZ * halfExtentZ) + radius;
        return new(centerX, centerZ, 1f, 0f, halfExtentX, halfExtentZ, radius, bound);
    }

    public static OffshoreRiseZone OrientedBox(float centerX, float centerZ, float yawRadians, float halfSizeX, float halfSizeZ, float guardRadius)
    {
        if (!float.IsFinite(centerX) || !float.IsFinite(centerZ))
            throw new ArgumentOutOfRangeException(nameof(centerX), "Zone center must be finite.");
        if (!float.IsFinite(yawRadians))
            throw new ArgumentOutOfRangeException(nameof(yawRadians), "Zone yaw must be finite.");
        if (!float.IsFinite(halfSizeX) || halfSizeX < 0f || !float.IsFinite(halfSizeZ) || halfSizeZ < 0f)
            throw new ArgumentOutOfRangeException(nameof(halfSizeX), "Box half-sizes must be finite and nonnegative.");
        if (!float.IsFinite(guardRadius) || guardRadius <= 0f)
            throw new ArgumentOutOfRangeException(nameof(guardRadius), "Box guard radius must be positive.");
        float cosYaw = MathF.Cos(yawRadians);
        float sinYaw = MathF.Sin(yawRadians);
        float bound = MathF.Sqrt(halfSizeX * halfSizeX + halfSizeZ * halfSizeZ) + guardRadius;
        return new(centerX, centerZ, cosYaw, sinYaw, halfSizeX, halfSizeZ, guardRadius, bound);
    }
}

public readonly record struct OffshoreRiseSample(float Height, float GradientX, float GradientZ)
{
    public static OffshoreRiseSample Zero => default;
}

/// <summary>
/// Evaluates voyage-wide offshore sea rise with C1-smooth zeroing around islands and megastructures.
/// Transition width expands adaptively with rise height so slope never exceeds <see cref="MaxSlopeDegrees"/>.
/// Keep constants and formulas aligned with world/weather/offshore_rise_surface.gdshaderinc.
/// </summary>
public sealed class OffshoreRiseField
{
    public const float MinTransitionWidthMeters = 90f;
    public const float MaxSlopeDegrees = 9.0f;
    public const float MaxSlopeTan = 0.15838444f; // tan(9 deg)
    public const float PeakQuinticDerivative = 1.875f; // max d/dt [t^3(10 - 15t + 6t^2)] = 15/8
    public const float IslandGuardMeters = 24f;
    public const float StructureGuardMeters = 24f;
    public const float JoinWidthFraction = 0.14f;
    public const float MinJoinMeters = 12f;
    public const float MaxJoinMeters = 40f;

    private readonly OffshoreRiseZone[] _zones;

    public OffshoreRiseField(OffshoreRiseZone[] zones)
    {
        ArgumentNullException.ThrowIfNull(zones);
        _zones = (OffshoreRiseZone[])zones.Clone();
    }

    public ReadOnlySpan<OffshoreRiseZone> Zones => _zones;
    public int ZoneCount => _zones.Length;

    public static float TransitionWidthMeters(float riseMeters)
    {
        if (!float.IsFinite(riseMeters) || riseMeters < 0f)
            throw new ArgumentOutOfRangeException(nameof(riseMeters));
        if (riseMeters <= 0f) return MinTransitionWidthMeters;
        return MathF.Max(MinTransitionWidthMeters, PeakQuinticDerivative * riseMeters / MaxSlopeTan);
    }

    public static float JoinRadiusMeters(float transitionWidthMeters)
    {
        if (!float.IsFinite(transitionWidthMeters) || transitionWidthMeters <= 0f)
            throw new ArgumentOutOfRangeException(nameof(transitionWidthMeters));
        return Math.Clamp(transitionWidthMeters * JoinWidthFraction, MinJoinMeters, MaxJoinMeters);
    }

    public OffshoreRiseSample SampleHeightAndGradient(float chartX, float chartZ, float riseMeters)
    {
        if (!float.IsFinite(chartX) || !float.IsFinite(chartZ))
            throw new ArgumentOutOfRangeException(nameof(chartX));
        if (!float.IsFinite(riseMeters) || riseMeters < 0f)
            throw new ArgumentOutOfRangeException(nameof(riseMeters));
        if (riseMeters == 0f) return OffshoreRiseSample.Zero;
        if (_zones.Length == 0) return new(riseMeters, 0f, 0f);

        float width = TransitionWidthMeters(riseMeters);
        float join = JoinRadiusMeters(width);
        var (distance, gradX, gradZ) = SampleDistanceAndGradient(chartX, chartZ, width, join);
        if (distance <= 0f) return OffshoreRiseSample.Zero;
        if (distance >= width) return new(riseMeters, 0f, 0f);

        float t = distance / width;
        float weight = QuinticWeight(t);
        float edge = t * (1f - t);
        float dhDd = riseMeters * (30f * edge * edge / width);
        return new(riseMeters * weight, dhDd * gradX, dhDd * gradZ);
    }

    public float SampleHeight(float chartX, float chartZ, float riseMeters) =>
        SampleHeightAndGradient(chartX, chartZ, riseMeters).Height;

    public (float Distance, float GradientX, float GradientZ) SampleDistanceAndGradient(
        float chartX, float chartZ, float reach, float joinMeters)
    {
        if (!float.IsFinite(chartX) || !float.IsFinite(chartZ))
            throw new ArgumentOutOfRangeException(nameof(chartX));
        if (!float.IsFinite(reach) || reach <= 0f)
            throw new ArgumentOutOfRangeException(nameof(reach));
        if (!float.IsFinite(joinMeters) || joinMeters <= 0f)
            throw new ArgumentOutOfRangeException(nameof(joinMeters));

        float bestDist = reach + 2f * joinMeters;
        float bestGradX = 0f;
        float bestGradZ = 0f;

        for (int i = 0; i < _zones.Length; i++)
        {
            ref readonly var zone = ref _zones[i];
            float dx = chartX - zone.CenterX;
            float dz = chartZ - zone.CenterZ;
            float reject = zone.BoundingRadius + bestDist + joinMeters;
            if (dx * dx + dz * dz >= reject * reject) continue;

            // Rotate into zone-local space matching Godot Vector2.Rotated(yaw).
            float localX = dx * zone.CosYaw - dz * zone.SinYaw;
            float localZ = dx * zone.SinYaw + dz * zone.CosYaw;
            float clampedX = Math.Clamp(localX, -zone.HalfExtentX, zone.HalfExtentX);
            float clampedZ = Math.Clamp(localZ, -zone.HalfExtentZ, zone.HalfExtentZ);
            float outX = localX - clampedX;
            float outZ = localZ - clampedZ;
            float outSq = outX * outX + outZ * outZ;
            if (outSq <= zone.CornerRadius * zone.CornerRadius)
                return (0f, 0f, 0f);

            float outLen = MathF.Sqrt(outSq);
            float candDist = outLen - zone.CornerRadius;
            if (candDist >= bestDist + joinMeters) continue;

            float invLen = 1f / outLen;
            float lgx = outX * invLen;
            float lgz = outZ * invLen;
            // Rotate local gradient back to chart space by -yaw.
            float cgx = lgx * zone.CosYaw + lgz * zone.SinYaw;
            float cgz = -lgx * zone.SinYaw + lgz * zone.CosYaw;

            if (candDist <= bestDist - joinMeters)
            {
                bestDist = candDist;
                bestGradX = cgx;
                bestGradZ = cgz;
                continue;
            }

            float blend = Math.Clamp(0.5f + (bestDist - candDist) / (2f * joinMeters), 0f, 1f);
            bestDist = bestDist + (candDist - bestDist) * blend - joinMeters * blend * (1f - blend);
            bestGradX += (cgx - bestGradX) * blend;
            bestGradZ += (cgz - bestGradZ) * blend;
            if (bestDist <= 0f) return (0f, 0f, 0f);
        }

        return bestDist >= reach ? (reach, 0f, 0f) : (bestDist, bestGradX, bestGradZ);
    }

    private static float QuinticWeight(float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        float u = MathF.Min(t, 1f - t);
        float weight = u * u * u * (10f + u * (6f * u - 15f));
        return t <= 0.5f ? weight : 1f - weight;
    }
}
