using Godot;
using System;

internal sealed class VoyageObstacleWaterGeometry
{
    private const float ShadowEdgeMeters = 6f;
    private const float MaximumStructureShadow = 0.86f;
    private const float SolidEdgeInsetMeters = 0.30f;
    private const float SolidInteriorMeters = 1.6f;
    private const float ReefHeightExponentMeters = 4f;
    private readonly VoyageObstacle _obstacle;
    private readonly Vector2 _east, _south;
    private readonly Rect2 _bounds;
    internal VoyageWaterline Waterline { get; }
    internal bool BlocksWaves => Waterline != null;

    internal VoyageObstacleWaterGeometry(VoyageObstacle obstacle)
    {
        if (!obstacle.Center.IsFinite() || !float.IsFinite(obstacle.Yaw))
            throw new ArgumentException("Obstacle hydrology requires a finite chart transform.", nameof(obstacle));
        _obstacle = obstacle;
        _east = obstacle.DirectionToChart(Vector2.Right);
        _south = obstacle.DirectionToChart(Vector2.Down);
        _bounds = obstacle.Bounds.Grow(ShadowEdgeMeters);
        if (obstacle.IsMegastructure) Waterline = new(obstacle, _bounds);
    }

    internal VoyageObstacleWaterGeometry(VoyageWaterline waterline) =>
        Waterline = waterline ?? throw new ArgumentNullException(nameof(waterline));

    internal bool Represents(VoyageObstacle obstacle) => _obstacle == obstacle && Waterline is { IsShore: false };

    internal Rect2 Bounds(in VoyageObstacleWaterForcing forcing) =>
        Waterline is { } section ? section.InfluenceBounds(forcing) : _bounds;

    internal Vector2 LocalPoint(Vector2 chart)
    {
        if (Waterline is { } section) return section.ToLocal(chart);
        Vector2 point = chart - _obstacle.Center;
        return new(point.Dot(_east), point.Dot(_south));
    }

    internal Vector4 Sample(Vector2 local, in VoyageObstacleWaterForcing forcing,
        Func<VoyageObstacle, Vector2, float> reefBedElevation)
    {
        if (Waterline == null) return ReefWater(local, forcing.WaterElevation, reefBedElevation);
        Vector2 wave = Waterline.SampleMotion(local, forcing);
        var section = Waterline.Section;
        float distance = section.SignedAt(local, forcing.WaterElevation);
        float solid = Mathf.SmoothStep(SolidEdgeInsetMeters, SolidInteriorMeters, -distance);
        float shadow = Waterline.IsShore ? 0f : MaximumStructureShadow * (1f - Mathf.SmoothStep(0f, ShadowEdgeMeters, distance));
        return new(wave.X, shadow, -solid, wave.Y);
    }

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
