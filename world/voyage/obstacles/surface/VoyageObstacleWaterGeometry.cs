using Godot;
using System;

internal sealed class VoyageObstacleWaterGeometry
{
    private const float ShadowEdgeMeters = 6f;
    private const float MaximumStructureShadow = 0.86f;
    private const float WaveSurveyTideStep = 0.25f;
    private const float ReefHeightExponentMeters = 4f;
    private readonly VoyageObstacle _obstacle;
    private readonly Vector2 _east, _south;
    private readonly Rect2 _bounds;
    private VoyageStructureWaterline _section;
    private VoyageStructureWaveLanes _primary, _secondary;

    internal VoyageObstacle Obstacle => _obstacle;
    internal bool BlocksWaves => _obstacle.IsMegastructure;

    internal VoyageObstacleWaterGeometry(VoyageObstacle obstacle)
    {
        if (!obstacle.Center.IsFinite() || !float.IsFinite(obstacle.Yaw))
            throw new ArgumentException("Obstacle hydrology requires a finite chart transform.", nameof(obstacle));
        _obstacle = obstacle;
        _east = obstacle.DirectionToChart(Vector2.Right);
        _south = obstacle.DirectionToChart(Vector2.Down);
        _bounds = obstacle.Bounds.Grow(ShadowEdgeMeters);
    }

    internal VoyageStructureWaterline Section() => _section ??= VoyageStructureWaterline.Load(_obstacle);

    internal Rect2 Bounds(in VoyageObstacleWaterForcing forcing)
    {
        if (!BlocksWaves || forcing.WaveBlocking <= 0f) return _bounds;
        var shadow = Sweep(_bounds, forcing.Primary);
        return shadow.Merge(Sweep(_bounds, forcing.Secondary));
    }

    private static Rect2 Sweep(Rect2 bounds, Vector2 heading)
    {
        var downstream = new Rect2(bounds.Position + heading * VoyageStructureWaveLanes.WakeReachMeters, bounds.Size);
        var upstream = new Rect2(bounds.Position - heading * VoyageStructureWaveLanes.ReturnReachMeters, bounds.Size);
        return downstream.Merge(upstream);
    }

    internal Vector2 LocalPoint(Vector2 chart)
    {
        Vector2 point = chart - _obstacle.Center;
        return new(point.Dot(_east), point.Dot(_south));
    }

    internal void Prepare(in VoyageObstacleWaterForcing forcing)
    {
        if (!BlocksWaves) return;
        _ = Section();
        float level = Mathf.Snapped(forcing.WaterElevation, WaveSurveyTideStep);
        _primary = PrepareLanes(_primary, forcing.Primary, level);
        _secondary = PrepareLanes(_secondary, forcing.Secondary, level);
    }

    private VoyageStructureWaveLanes PrepareLanes(VoyageStructureWaveLanes previous, Vector2 direction, float level)
    {
        if (direction == Vector2.Zero) return null;
        Vector2 heading = new(direction.Dot(_east), direction.Dot(_south));
        return previous?.Heading == heading && previous.Elevation == level
            ? previous : new VoyageStructureWaveLanes(Section(), heading, level);
    }

    internal Vector4 Sample(Vector2 local, in VoyageObstacleWaterForcing forcing,
        Func<VoyageObstacle, Vector2, float> reefBedElevation)
    {
        if (!BlocksWaves) return ReefWater(local, forcing.WaterElevation, reefBedElevation);
        Vector2 wave = forcing.Combine(_primary?.Sample(local) ?? Vector2.Zero, _secondary?.Sample(local) ?? Vector2.Zero);
        float distance = _section.DistanceAt(local, forcing.WaterElevation);
        float shadow = MaximumStructureShadow * (1f - Mathf.SmoothStep(0f, ShadowEdgeMeters, distance));
        return new(wave.X, shadow, 0f, wave.Y);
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
