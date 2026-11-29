using Godot;
using System;

internal sealed class VoyageObstacleWaterGeometry
{
    internal const float WakeReachMeters = 200f;
    private const float WakeStartFadeMeters = 18f;
    private const float ReflectionReachMeters = 62f;
    private const float ShadowEdgeMeters = 12f;
    private const float PillarWakeEdgeMeters = 8f;
    private const float PillarWakeSpread = 0.024f;
    private const float PillarMaximumSpreadMeters = 5f;
    private const float BridgePierSpacingMeters = 92f;
    private const float ReefHeightExponentMeters = 4f;
    private static readonly Vector2[] FortressTwoColumns = [new(-23f, 0f), new(23f, 0f)];
    private static readonly Vector2[] FortressFourColumns = [new(-26f, -19f), new(-26f, 19f), new(26f, -19f), new(26f, 19f)];
    private static readonly Vector2[] PlatformLegs = [new(-32f, -24f), new(-32f, 24f), new(32f, -24f), new(32f, 24f)];
    private readonly VoyageObstacle _obstacle;
    private readonly Vector2 _east, _south;
    private readonly Rect2 _bounds;
    private readonly Vector2[] _columns;
    private readonly float _radius;

    internal bool BlocksWaves => _columns.Length != 0;

    internal VoyageObstacleWaterGeometry(VoyageObstacle obstacle)
    {
        if (!obstacle.Center.IsFinite() || !float.IsFinite(obstacle.Yaw))
            throw new ArgumentException("Obstacle hydrology requires a finite chart transform.", nameof(obstacle));
        _obstacle = obstacle;
        _east = obstacle.DirectionToChart(Vector2.Right);
        _south = obstacle.DirectionToChart(Vector2.Down);
        _bounds = obstacle.Bounds.Grow(ShadowEdgeMeters);
        (_columns, _radius) = obstacle.Kind != VoyageObstacleKind.Fortress ? (Array.Empty<Vector2>(), 0f) : obstacle.Variant switch
        {
            0 => (FortressTwoColumns, 10f),
            1 => (FortressFourColumns, 9.5f),
            _ => throw new ArgumentOutOfRangeException(nameof(obstacle), obstacle.Variant, "Unknown fortress pillar layout."),
        };
    }

    internal Rect2 Bounds(in VoyageObstacleWaterForcing forcing)
    {
        if (_columns.Length == 0 || forcing.WaveBlocking <= 0f) return _bounds;
        var shadow = Sweep(_bounds, forcing.Primary);
        return shadow.Merge(Sweep(_bounds, forcing.Secondary));
    }

    private static Rect2 Sweep(Rect2 bounds, Vector2 heading)
    {
        var downstream = new Rect2(bounds.Position + heading * WakeReachMeters, bounds.Size);
        var upstream = new Rect2(bounds.Position - heading * ReflectionReachMeters, bounds.Size);
        return downstream.Merge(upstream);
    }

    internal Vector2 LocalPoint(Vector2 chart)
    {
        Vector2 point = chart - _obstacle.Center;
        return new(point.Dot(_east), point.Dot(_south));
    }

    internal Vector2 LocalDirection(Vector2 heading) => new(heading.Dot(_east), heading.Dot(_south));

    internal Vector4 Sample(Vector2 local, in VoyageObstacleWaterForcing forcing, Vector2 primary, Vector2 secondary,
        Func<VoyageObstacle, Vector2, float> reefBedElevation)
    {
        if (!_obstacle.IsMegastructure) return ReefWater(local, forcing.WaterElevation, reefBedElevation);
        Vector2 wave = _columns.Length > 0 && forcing.WaveBlocking > 0f
            ? forcing.Combine(PillarWake(local, primary), PillarWake(local, secondary)) : Vector2.Zero;
        return new(wave.X, StructureShadow(local), 0f, wave.Y);
    }

    private Vector2 PillarWake(Vector2 point, Vector2 heading)
    {
        if (heading == Vector2.Zero) return Vector2.Zero;
        Vector2 result = Vector2.Zero;
        foreach (Vector2 column in _columns)
        {
            Vector2 delta = point - column;
            float along = delta.Dot(heading), cross = Mathf.Abs(heading.Cross(delta));
            float wakeRange = along - _radius;
            float reflectedRange = -along - _radius;
            float spread = Mathf.Clamp(wakeRange * PillarWakeSpread, 0f, PillarMaximumSpreadMeters);
            float width = _radius + spread;
            float wake = Mathf.SmoothStep(-_radius * 0.45f, _radius, along) *
                (1f - Mathf.SmoothStep(WakeStartFadeMeters, WakeReachMeters, wakeRange)) *
                (1f - Mathf.SmoothStep(width * 0.62f, width + PillarWakeEdgeMeters, cross));
            float reflected = Mathf.SmoothStep(_radius * 0.3f, _radius * 1.2f, -along) *
                (1f - Mathf.SmoothStep(_radius, ReflectionReachMeters, reflectedRange)) *
                (1f - Mathf.SmoothStep(_radius * 0.75f, _radius + 0.12f * Mathf.Max(0f, reflectedRange) + ShadowEdgeMeters, cross));
            result = result.Max(new Vector2(wake, reflected));
        }
        return result;
    }

    private float StructureShadow(Vector2 local) => _obstacle.Kind switch
    {
        VoyageObstacleKind.Platform => 0.84f * ColumnShadow(local, PlatformLegs, 8f),
        VoyageObstacleKind.Fortress => Mathf.Max(0.86f * ColumnShadow(local, _columns, _radius),
            0.23f * EllipseShadow(local, new Vector2(44f, 31f))),
        VoyageObstacleKind.Bridge => 0.83f * EllipseShadow(BridgePierOffset(local), new Vector2(9f, 13f)),
        VoyageObstacleKind.Dam => 0.82f * EllipseShadow(local, new Vector2(206f, 26f)),
        VoyageObstacleKind.Wreck => 0.87f * EllipseShadow(local, new Vector2(111f, 37f)),
        _ => throw new ArgumentOutOfRangeException(nameof(_obstacle)),
    };

    private static Vector2 BridgePierOffset(Vector2 local) => new(
        local.X - Mathf.Clamp(Mathf.Round(local.X / BridgePierSpacingMeters), -2f, 2f) * BridgePierSpacingMeters, local.Y);

    private static float ColumnShadow(Vector2 point, Vector2[] columns, float radius)
    {
        float nearest = float.PositiveInfinity;
        foreach (var column in columns) nearest = Mathf.Min(nearest, point.DistanceSquaredTo(column));
        return 1f - Mathf.SmoothStep(radius * 0.80f, radius + ShadowEdgeMeters, Mathf.Sqrt(nearest));
    }

    private static float EllipseShadow(Vector2 point, Vector2 radii) =>
        1f - Mathf.SmoothStep(0.63f, 1.02f, (point / radii).Length());

    private Vector4 ReefWater(Vector2 local, float waterElevation, Func<VoyageObstacle, Vector2, float> reefBedElevation)
    {
        Vector2 half = _obstacle.HalfSize;
        if (Mathf.Abs(local.X) > half.X || Mathf.Abs(local.Y) > half.Y) return Vector4.Zero;
        float bed = reefBedElevation(_obstacle, local);
        if (float.IsNegativeInfinity(bed)) return Vector4.Zero;
        if (!float.IsFinite(bed)) throw new InvalidOperationException($"Invalid bed elevation at {_obstacle.Id} {local}.");
        // Exponential height leaves zero for uncovered water and softens the edge over a deep bed.
        float encoded = MathF.Pow(2f, bed / ReefHeightExponentMeters);
        if (!Half.IsFinite((Half)encoded)) throw new InvalidOperationException($"Bed elevation exceeds the atlas at {_obstacle.Id} {local}.");
        float shadow = 0.67f * (1f - Mathf.SmoothStep(1f, 26f, waterElevation - bed));
        return new(0f, shadow, encoded, 0f);
    }

    internal static float ReefElevation(float encoded) => encoded > 0f
        ? ReefHeightExponentMeters * MathF.Log2(encoded) : float.NegativeInfinity;
}
