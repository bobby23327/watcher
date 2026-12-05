using Godot;
using System;
using Watcher.Domain.Voyage;

internal sealed class RogueWavePlacement
{
    private const float ChartEdgeMarginMeters = 55f;

    private readonly VoyageChart _chart;
    private readonly Func<Vector2, float> _depthAtChart;

    internal RogueWavePlacement(VoyageChart chart, Func<Vector2, float> depthAtChart)
    {
        _chart = chart ?? throw new ArgumentNullException(nameof(chart));
        _depthAtChart = depthAtChart ?? throw new ArgumentNullException(nameof(depthAtChart));
    }

    internal bool IsClear(Vector2 center, Vector2 dir, float halfLength, float minDepthMeters,
        in RogueWaveSettings settings, out string reason)
    {
        if (!center.IsFinite() || !dir.IsFinite() || halfLength <= 0f)
            throw new ArgumentOutOfRangeException(nameof(center));

        if (!_chart.Bounds.Grow(-(halfLength + ChartEdgeMarginMeters)).HasPoint(center))
        {
            reason = "靠近海图边界";
            return false;
        }
        Vector2 trans = new(-dir.Y, dir.X);
        float probeSpan = halfLength * 0.55f;
        Vector2[] probes = [center, center + trans * probeSpan, center - trans * probeSpan, center + dir * 24f];

        for (int i = 0; i < probes.Length; i++)
        {
            Vector2 p = probes[i];
            if (TouchesBerth(p, settings.BerthClearanceMeters))
            {
                reason = "靠近码头泊位";
                return false;
            }
            if (TouchesShoreline(p, settings.ShorelineClearanceMeters))
            {
                reason = "靠近岛屿岸线";
                return false;
            }
            if (TouchesObstacle(p, settings.ObstacleClearanceMeters))
            {
                reason = "靠近巨构或礁石";
                return false;
            }
            float depth = _depthAtChart(p);
            if (!float.IsFinite(depth) || depth < minDepthMeters)
            {
                reason = $"水深不足（需 ≥ {minDepthMeters:0} m）";
                return false;
            }
        }
        reason = "";
        return true;
    }

    internal bool IsSafeTravelPosition(Vector2 center, Vector2 dir, float minDepthMeters, in RogueWaveSettings settings)
    {
        if (!_chart.Bounds.Grow(-ChartEdgeMarginMeters).HasPoint(center)) return false;
        if (TouchesBerth(center, settings.BerthClearanceMeters * 0.72f)) return false;
        if (TouchesShoreline(center, settings.ShorelineClearanceMeters * 0.65f)) return false;
        float depth = _depthAtChart(center + dir * 18f);
        return float.IsFinite(depth) && depth >= minDepthMeters * 0.72f;
    }

    private bool TouchesBerth(Vector2 point, float clearance)
    {
        float sq = clearance * clearance;
        foreach (var berth in _chart.Berths)
        {
            if (point.DistanceSquaredTo(new(berth.Boat.X, berth.Boat.Z)) < sq) return true;
            if (point.DistanceSquaredTo(new(berth.Land.X, berth.Land.Z)) < sq) return true;
        }
        return false;
    }

    private bool TouchesShoreline(Vector2 point, float clearance)
    {
        float sq = clearance * clearance;
        foreach (var contour in _chart.Shorelines)
        {
            if (Geometry2D.IsPointInPolygon(point, contour)) return true;
            for (int i = 0; i < contour.Length; i++)
            {
                Vector2 a = contour[i];
                Vector2 b = contour[(i + 1) % contour.Length];
                if (SegmentDistanceSquared(point, a, b) < sq) return true;
            }
        }
        return false;
    }

    private bool TouchesObstacle(Vector2 point, float clearance)
    {
        foreach (var obstacle in _chart.ObstacleIndex.CellAt(point))
            if (obstacle.DistanceTo(point) < clearance) return true;
        return false;
    }

    private static float SegmentDistanceSquared(Vector2 point, Vector2 from, Vector2 to)
    {
        Vector2 segment = to - from;
        float lenSq = segment.LengthSquared();
        if (lenSq <= 0f) return point.DistanceSquaredTo(from);
        float t = Mathf.Clamp((point - from).Dot(segment) / lenSq, 0f, 1f);
        return point.DistanceSquaredTo(from + segment * t);
    }
}
