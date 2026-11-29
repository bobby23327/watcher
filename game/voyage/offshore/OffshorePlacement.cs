using Godot;
using System;
using System.Collections.Generic;
using System.IO;

internal sealed class OffshorePlacement
{
    private const float RouteClearance = 80f;
    private const float MarkClearance = 100f;
    private const float LowestSounding = 3f;
    private const float MaximumDrift = 28f;
    private const int DriftSamples = 4;
    private const float RockSampleStep = 5f;
    private const float RockSiteSpacing = 28f;
    private const int RockSiteLimit = 16;
    internal const string ChartBuoyId = "watch-kittiwake-mooring";
    private readonly VoyageChart _chart;
    private readonly WorldHydrographyMap _map;
    private Vector2[] _sealSites;

    internal OffshorePlacement(VoyageChart chart)
    {
        _chart = chart;
        _map = chart.Hydrography ?? throw new InvalidDataException("North Reach requires its hydrography map.");
        foreach (var mark in chart.BuoyLayout.Placements)
            if (mark.Id == ChartBuoyId && mark.Kind == VoyageBuoyKind.MooringDrum) return;
        throw new InvalidDataException($"The recovered chart requires a sea mooring named '{ChartBuoyId}'.");
    }

    internal IReadOnlyList<Vector2> SealSites => _sealSites ??= FindSealSites();
    internal IReadOnlyList<WorldHydrographyArea> Areas => _map.Areas;

    internal bool TryArea(SeaHabitat habitat, Vector2 at, out WorldHydrographyArea result)
    {
        foreach (var area in _map.Areas)
        {
            if (!area.Supports(habitat, at)) continue;
            result = area;
            return true;
        }
        result = null;
        return false;
    }

    internal bool CanDrift(WorldHydrographyArea area, Vector2 center, float radius)
    {
        const float spacing = MaximumDrift / DriftSamples;
        Vector2 step = area.Transport.Normalized() * spacing;
        // Overlap the clearance samples along the swept path.
        float clearance = radius + step.Length() * 0.5f;
        for (int sample = 0; sample <= DriftSamples; sample++)
            if (!ClearWater(center + step * sample, clearance)) return false;
        return true;
    }

    internal Vector2 FlotsamPosition(Vector2 anchor, WorldHydrographyArea area, double age)
    {
        float speed = area.Transport.Length();
        if (speed == 0f || age <= 0d) return anchor;
        float travel = MaximumDrift * (1f - (float)Math.Exp(-speed * age / MaximumDrift));
        return anchor + area.Transport / speed * travel;
    }

    internal float SealHeightAt(Vector2 at)
    {
        float depth = _chart.DepthAt(at);
        return depth is >= -1.45f and <= -0.12f ? -depth : float.NaN;
    }

    internal float PhenomenonSuitability(SeaHabitat habitat, Vector2 center, float radius)
    {
        if (!TryArea(habitat, center, out var area)) return 0f;
        if (habitat == SeaHabitat.Seal) return float.IsFinite(SealHeightAt(center)) ? area.Density : 0f;
        if (habitat == SeaHabitat.Whale && _chart.DepthAt(center) is not (> 60f and < float.PositiveInfinity)) return 0f;
        return ClearWater(center, radius) ? area.Density : 0f;
    }

    private bool ClearWater(Vector2 center, float radius)
    {
        if (!_chart.Bounds.Grow(-radius).HasPoint(center) || !ClearRoute(center, radius)) return false;
        foreach (var obstacle in _chart.ObstacleIndex.CellAt(center))
            if (obstacle.IsMegastructure && obstacle.DistanceTo(center) <= radius) return false;
        float depth = _chart.DepthAt(center);
        if (depth < LowestSounding) return false;
        foreach (var contour in _chart.Shorelines)
            if (TouchesLand(contour, center, radius + LowestSounding)) return false;
        return true;
    }

    private bool ClearRoute(Vector2 center, float radius)
    {
        foreach (var route in _chart.BuoyLayout.Routes)
            if (NearSegments(route.Centerline, center, radius + RouteClearance)) return false;
        foreach (var mark in _chart.BuoyLayout.Placements)
            if (center.DistanceSquaredTo(mark.Anchor) < Mathf.Pow(radius + MarkClearance, 2f)) return false;
        foreach (var berth in _chart.Berths)
            if (center.DistanceSquaredTo(new(berth.Boat.X, berth.Boat.Z)) < Mathf.Pow(radius + MarkClearance, 2f)) return false;
        return true;
    }

    private static bool TouchesLand(Vector2[] contour, Vector2 point, float radius)
    {
        if (Geometry2D.IsPointInPolygon(point, contour)) return true;
        return NearSegments(contour, point, radius) ||
            SegmentDistanceSquared(point, contour[^1], contour[0]) < radius * radius;
    }

    private static bool NearSegments(Vector2[] points, Vector2 center, float clearance)
    {
        for (int i = 1; i < points.Length; i++)
            if (SegmentDistanceSquared(center, points[i - 1], points[i]) < clearance * clearance) return true;
        return false;
    }

    private static float SegmentDistanceSquared(Vector2 point, Vector2 from, Vector2 to)
    {
        Vector2 segment = to - from;
        float lengthSquared = segment.LengthSquared();
        if (lengthSquared == 0f) return point.DistanceSquaredTo(from);
        float along = Mathf.Clamp((point - from).Dot(segment) / lengthSquared, 0f, 1f);
        return point.DistanceSquaredTo(from + segment * along);
    }

    private Vector2[] FindSealSites()
    {
        var sites = new List<Vector2>(RockSiteLimit);
        foreach (var coast in _chart.Coasts)
        {
            if (coast.Id != "legacy_watch") continue;
            SampleRocks(coast.Shoreline, coast.Center, sites);
            SampleRocks(coast.SecondaryShoreline, coast.Center, sites);
        }
        return sites.ToArray();
    }

    private void SampleRocks(Vector2[] contour, Vector2 center, List<Vector2> sites)
    {
        for (int i = 0; i < contour.Length && sites.Count < RockSiteLimit; i++)
        {
            Vector2 a = center + contour[i];
            Vector2 b = center + contour[(i + 1) % contour.Length];
            int steps = Mathf.Max(1, Mathf.CeilToInt(a.DistanceTo(b) / RockSampleStep));
            for (int n = 0; n < steps && sites.Count < RockSiteLimit; n++)
                ConsiderRock(a.Lerp(b, (float)n / steps), sites);
        }
    }

    private void ConsiderRock(Vector2 edge, List<Vector2> sites)
    {
        for (int n = 0; n < 8; n++)
        {
            Vector2 at = edge + Vector2.Right.Rotated(n * Mathf.Tau / 8f) * 2.5f;
            if (PhenomenonSuitability(SeaHabitat.Seal, at, 0f) == 0f || TooCloseToRock(at, sites)) continue;
            sites.Add(at);
            return;
        }
    }

    private static bool TooCloseToRock(Vector2 at, List<Vector2> sites)
    {
        foreach (Vector2 site in sites)
            if (site.DistanceSquaredTo(at) < RockSiteSpacing * RockSiteSpacing) return true;
        return false;
    }
}
