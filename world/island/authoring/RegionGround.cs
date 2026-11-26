using Godot;
using System;
using System.Collections.Generic;

internal sealed class RegionGround(RegionSiteSurvey sites, Vector3[][] paths,
    Func<Vector2, float, float> meetPaving, Func<Vector2, RegionGround.Grade, RegionGround.Grade> relief = null)
{
    private const float TrailHalfWidth = 1.2f;
    private const float TrailBlendEdge = 2.75f;
    private const float PlatformBlend = 2.35f;
    private const float LevelMargin = 0.82f;
    private const float UnderPaving = 0.23f;
    private const float FloorClearance = 0.10f;
    private const float BareRockMargin = 0.22f;

    internal readonly record struct Grade(float Height, float Influence)
    {
        internal float Shape(float rock) => Mathf.Lerp(rock, Height, Influence);

        internal Grade Blend(float height, float weight)
        {
            float carried = Influence * (1 - weight);
            float combined = carried + weight;
            return new Grade((Height * carried + height * weight) / combined, combined);
        }
    }

    internal RegionSiteSurvey Sites => sites;

    internal Grade At(Vector2 point)
    {
        var trail = ClosestTrail(point);
        var floor = new Grade(trail.Y, 1.0f - Mathf.SmoothStep(TrailHalfWidth, TrailBlendEdge, trail.X));
        floor = FitPlatform(point, floor);
        if (relief != null) floor = relief(point, floor);
        return floor.Influence > 0 ? floor with { Height = meetPaving(point, floor.Height) } : floor;
    }

    private Grade FitPlatform(Vector2 point, Grade grade)
    {
        float nearest = PlatformBlend;
        float height = 0;
        foreach (var site in sites.Platforms)
        {
            float distance = site.EdgeDistance(point);
            if (distance >= nearest) continue;
            nearest = distance;
            height = PlatformHeight(site, distance);
        }
        float weight = 1.0f - Mathf.SmoothStep(LevelMargin, PlatformBlend, nearest);
        return weight > 0 ? grade.Blend(height, weight) : grade;
    }

    internal bool Reserved(Vector2 point) =>
        ClosestTrail(point).X <= TrailHalfWidth + BareRockMargin || OnPlatform(point, BareRockMargin);

    internal bool SupportsGround(Vector2 point) =>
        ClosestTrail(point).X <= TrailHalfWidth + LevelMargin || OnPlatform(point, LevelMargin);

    private bool OnPlatform(Vector2 point, float margin)
    {
        foreach (var site in sites.Platforms)
            if (site.EdgeDistance(point) <= margin)
                return true;
        return false;
    }

    private Vector2 ClosestTrail(Vector2 point)
    {
        var closest = new Vector2(float.PositiveInfinity, 0);
        foreach (var path in paths)
        {
            var grade = CoastalLayout.RouteGrade(point, path);
            if (grade.X < closest.X)
                closest = grade;
        }
        return closest;
    }

    private static float PlatformHeight(RegionSiteSurvey.Site site, float edge)
    {
        if (site.Finish == DeviceSite.GroundFinish.Bedrock) return site.Frame.Origin.Y;
        float bedding = Mathf.Lerp(UnderPaving, FloorClearance, Mathf.SmoothStep(-1.1f, 0.18f, edge));
        return site.Frame.Origin.Y - bedding;
    }

    internal static float FitFlight(Vector2 point, float height, Vector3[] survey)
    {
        Vector2 start = CoastalLayout.Horizontal(survey[0]), end = CoastalLayout.Horizontal(survey[^1]);
        float fromStart = (point - start).Dot((CoastalLayout.Horizontal(survey[1]) - start).Normalized());
        float fromEnd = (point - end).Dot((CoastalLayout.Horizontal(survey[^2]) - end).Normalized());
        var grade = CoastalLayout.RouteGrade(point, survey);
        float width = 1f - Mathf.SmoothStep(SiteLayout.PathHalfWidth, SiteLayout.PathHalfWidth + 0.58f, grade.X);
        float ends = Mathf.SmoothStep(-0.18f, 0.33f, Mathf.Min(fromStart, fromEnd));
        return Mathf.Lerp(height, Mathf.Min(height, grade.Y - UnderPaving), width * ends);
    }

    internal static float MeetPaving(float elevation, Vector2 grade, float halfWidth)
    {
        float weight = 1.0f - Mathf.SmoothStep(halfWidth, halfWidth + 0.7f, grade.X);
        return Mathf.Lerp(elevation, Mathf.Min(elevation, grade.Y - FloorClearance), weight);
    }
}
