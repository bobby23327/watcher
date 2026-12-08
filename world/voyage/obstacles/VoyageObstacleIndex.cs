using Godot;
using System.Collections.Generic;
using Watcher.Domain.Magnetic;
using NumVec3 = System.Numerics.Vector3;

internal sealed class VoyageObstacleIndex
{
    internal const float MagneticRange = 100f;
    private const float MagneticCore = 35f;
    private const float MagnetiteSubseaElevationMeters = -6.5f;
    private const float MagnetiteFieldStrength = 2.6f;
    private const float MagnetiteTurbulence = 0.58f;
    private const float MagnetiteElectromagnetic = 1.0f;
    private const float MaximumEffectRange = 250f;
    private static readonly VoyageObstacle[] EmptySector = [];
    private readonly Dictionary<Vector2I, VoyageObstacle[]> _sectors = new();

    internal VoyageObstacleIndex(VoyageObstacle[] obstacles)
    {
        var sectors = new Dictionary<Vector2I, List<VoyageObstacle>>();
        foreach (var obstacle in obstacles) Register(sectors, obstacle);
        foreach (var entry in sectors) _sectors.Add(entry.Key, entry.Value.ToArray());
    }

    private static void Register(Dictionary<Vector2I, List<VoyageObstacle>> sectors, VoyageObstacle obstacle)
    {
        var bounds = obstacle.Bounds.Grow(MaximumEffectRange);
        var min = VoyageChartIndex.Cell(bounds.Position);
        var max = VoyageChartIndex.Cell(bounds.End);
        for (int z = min.Y; z <= max.Y; ++z)
        for (int x = min.X; x <= max.X; ++x)
        {
            var key = new Vector2I(x, z);
            if (!sectors.TryGetValue(key, out var entries)) sectors.Add(key, entries = new());
            entries.Add(obstacle);
        }
    }

    internal VoyageObstacle[] CellAt(Vector2 chartPoint) =>
        _sectors.GetValueOrDefault(VoyageChartIndex.Cell(chartPoint), EmptySector);

    internal float ReefElevationAt(Vector2 chartPoint, bool breathingOnly = false)
    {
        float height = float.NegativeInfinity;
        foreach (var obstacle in CellAt(chartPoint))
        {
            if (obstacle.IsMegastructure || (breathingOnly && obstacle.Kind != VoyageObstacleKind.BreathingReef))
                continue;
            Vector2 local = obstacle.ToLocal(chartPoint);
            Vector2 half = obstacle.HalfSize;
            if (Mathf.Abs(local.X) > half.X || Mathf.Abs(local.Y) > half.Y) continue;
            height = Mathf.Max(height, VoyageReefKit.BedElevation(obstacle, local));
        }
        return height;
    }

    internal float InterferenceAt(Vector2 chartPoint)
    {
        float strength = 0f;
        foreach (var obstacle in CellAt(chartPoint))
        {
            if (obstacle.Kind != VoyageObstacleKind.Magnetite) continue;
            Vector3 anchor = VoyageReefKit.EffectAnchor(obstacle);
            float distance = obstacle.ToLocal(chartPoint).DistanceTo(new(anchor.X, anchor.Z));
            strength = Mathf.Max(strength, 1f - Mathf.SmoothStep(MagneticCore, MagneticRange, distance));
        }
        return strength;
    }

    internal void AccumulateMagnetic(Vector3 chartPosition, double timeSeconds, ref MagneticFieldAccumulator accumulator)
    {
        var chartXZ = new Vector2(chartPosition.X, chartPosition.Z);
        var sample = new NumVec3(chartPosition.X, chartPosition.Y, chartPosition.Z);
        foreach (var obstacle in CellAt(chartXZ))
        {
            if (obstacle.Kind != VoyageObstacleKind.Magnetite) continue;
            Vector3 anchor = VoyageReefKit.EffectAnchor(obstacle);
            Vector2 coreChart = obstacle.ToChart(new(anchor.X, anchor.Z));
            var spec = new MagneticSourceSpec(
                MagneticSourceKind.PointAttractor,
                new NumVec3(coreChart.X, MagnetiteSubseaElevationMeters, coreChart.Y),
                MagnetiteFieldStrength,
                MagneticCore,
                MagneticRange,
                MagnetiteTurbulence,
                MagnetiteElectromagnetic);
            accumulator.AddSource(sample, spec, timeSeconds);
        }
    }
}
