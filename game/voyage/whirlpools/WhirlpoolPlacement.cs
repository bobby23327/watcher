using Godot;
using System;
using Watcher.Domain.Voyage;

internal sealed class WhirlpoolPlacement
{
    private const float ChartEdgeMarginMeters = 40f;
    private const float DepthRimProbeFraction = 0.65f;
    private static readonly Vector2[] DepthProbeOffsets =
    [
        Vector2.Zero,
        new(DepthRimProbeFraction, 0f),
        new(-DepthRimProbeFraction, 0f),
        new(0f, DepthRimProbeFraction),
        new(0f, -DepthRimProbeFraction),
    ];

    private readonly VoyageChart _chart;
    private readonly Func<Vector2, float> _depthAtChart;

    internal WhirlpoolPlacement(VoyageChart chart, Func<Vector2, float> depthAtChart)
    {
        _chart = chart ?? throw new ArgumentNullException(nameof(chart));
        _depthAtChart = depthAtChart ?? throw new ArgumentNullException(nameof(depthAtChart));
    }

    internal bool IsClear(Vector2 chartPos, float outerRadius, float minDepthMeters, in WhirlpoolSettings settings,
        ReadOnlySpan<WhirlpoolSlot> existing, Vector2 playerChart, Vector2 boatChart, bool checkStandoff, out string reason)
    {
        if (!chartPos.IsFinite() || !float.IsFinite(outerRadius) || outerRadius <= 0f)
            throw new ArgumentOutOfRangeException(nameof(chartPos));

        float margin = outerRadius + ChartEdgeMarginMeters;
        if (!_chart.Bounds.Grow(-margin).HasPoint(chartPos))
        {
            reason = "靠近海图边界";
            return false;
        }
        if (checkStandoff && TooCloseToObserver(chartPos, outerRadius + settings.PlayerStandoffMeters, playerChart, boatChart))
        {
            reason = "距玩家或小艇过近";
            return false;
        }
        if (TouchesBerth(chartPos, outerRadius + settings.BerthClearanceMeters))
        {
            reason = "靠近码头泊位";
            return false;
        }
        if (TouchesShoreline(chartPos, outerRadius + settings.ShorelineClearanceMeters))
        {
            reason = "靠近岛屿岸线";
            return false;
        }
        if (TouchesObstacle(chartPos, outerRadius + settings.ObstacleClearanceMeters))
        {
            reason = "靠近巨构或礁石";
            return false;
        }
        if (!HasSufficientDepth(chartPos, outerRadius, minDepthMeters))
        {
            reason = $"水深不足（需 ≥ {minDepthMeters:0} m）";
            return false;
        }
        if (WhirlpoolField.OverlapsAny(existing, chartPos.X, chartPos.Y, outerRadius, settings.PairSeparationMeters))
        {
            reason = "与已有漩涡重叠";
            return false;
        }
        reason = "";
        return true;
    }

    internal bool IsSafeDriftPosition(Vector2 chartPos, float outerRadius, float minDepthMeters, in WhirlpoolSettings settings)
    {
        if (!_chart.Bounds.Grow(-(outerRadius + ChartEdgeMarginMeters * 0.5f)).HasPoint(chartPos)) return false;
        if (TouchesBerth(chartPos, outerRadius + settings.BerthClearanceMeters * 0.75f)) return false;
        if (TouchesShoreline(chartPos, outerRadius + settings.ShorelineClearanceMeters * 0.75f)) return false;
        if (TouchesObstacle(chartPos, outerRadius + settings.ObstacleClearanceMeters * 0.75f)) return false;
        return _depthAtChart(chartPos) >= minDepthMeters * 0.88f;
    }

    private static bool TooCloseToObserver(Vector2 point, float standoff, Vector2 player, Vector2 boat)
    {
        float sq = standoff * standoff;
        return point.DistanceSquaredTo(player) < sq || point.DistanceSquaredTo(boat) < sq;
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

    private bool HasSufficientDepth(Vector2 center, float outerRadius, float minDepthMeters)
    {
        for (int i = 0; i < DepthProbeOffsets.Length; i++)
        {
            float depth = _depthAtChart(center + DepthProbeOffsets[i] * outerRadius);
            if (!float.IsFinite(depth) || depth < minDepthMeters) return false;
        }
        return true;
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
