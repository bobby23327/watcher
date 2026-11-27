using Godot;
using System;

public partial class CoastalLayout : RefCounted
{
    public static readonly Vector3 SatelliteOrigin = new Vector3(-48, 0, 36);
    public static readonly Vector3 MainLanding = new Vector3(-20, 15, 12);
    public static readonly Vector3 SatelliteLanding = new Vector3(12, 15, -7);
    public static readonly Vector3 Lookout = new Vector3(-7.4f, 20.7f, 5.1f);
    public const float LandingRadius = 2.0f;
    public const float ChannelClearance = 4.6f;
    public static Vector3[] MainApproach => SurveyedPaths.MainApproach;
    public static Vector3[] BeachAccess => SurveyedPaths.BeachAccess;

    public static readonly Vector3[] SatelliteClimb = new Vector3[]
    {
        SatelliteLanding,
        new Vector3(10.2f, 15, -5.6f),
        new Vector3(7.9f, 15.65f, -4),
        new Vector3(4.7f, 16.7f, -3.3f),
        new Vector3(1, 17.9f, -1.8f),
        new Vector3(-2.5f, 19, 0.2f),
        new Vector3(-5.45f, 20.7f, 3.26f),
        Lookout
    };
    // Resource defaults can read the island coordinates before Godot restores the route catalog on reload.
    private static class SurveyedPaths
    {
        internal static readonly Vector3[] MainApproach =
        [
            RouteProfile.LocalPoint(SiteLayout.Junctions.Locate(new("bridge_approach"))),
            new Vector3(-16.75f, 18, 7.0f),
            new Vector3(-17.5f, 16.95f, 8.7f),
            new Vector3(-18.7f, 15.65f, 10.4f),
            new Vector3(-19.4f, 15, 11.4f),
            MainLanding
        ];

        internal static readonly Vector3[] BeachAccess =
        [
            RouteProfile.LocalPoint(SiteLayout.Junctions.Locate(new("beach_entry"))),
            RouteProfile.LocalPoint(SiteLayout.Junctions.Locate(new("beach_exit"))),
            new Vector3(-3, 1.6f, 25),
            new Vector3(-8, 0.7f, 30),
            new Vector3(-12, -0.3f, 35)
        ];
    }

    public static Vector2 Horizontal(Vector3 point)
    {
        return new Vector2(point.X, point.Z);
    }

    public static Vector2 RouteGrade(Vector2 point, Vector3[] route)
    {
        if (!(route.Length >= 2))
            throw new ArgumentException("A coastal route needs at least two surveyed points.", nameof(route));
        var best = new Vector2(float.PositiveInfinity, 0);
        for (int i = 0; i < route.Length - 1; i++)
        {
            var a = Horizontal(route[i]);
            var b = Horizontal(route[i + 1]);
            var t = Mathf.Clamp((point - a).Dot(b - a) / a.DistanceSquaredTo(b), 0.0f, 1.0f);
            var distance = point.DistanceTo(a.Lerp(b, t));
            if (distance < best.X)
            {
                best = new Vector2(distance, Mathf.Lerp(route[i].Y, route[i + 1].Y, t));
            }
        }
        return best;
    }

    public static float Ridge(Vector2 point, Vector2 centre, Vector2 radius, float heading)
    {
        var scaled = (point - centre).Rotated(-heading) / radius;
        return 1.0f - Mathf.SmoothStep(0.0f, 1.0f, scaled.Length());
    }

    public static float HeadlandRelief(Vector2 point)
    {
        var basaltSpine = 10.1f * Ridge(point, new Vector2(-20.0f, -7.5f), new Vector2(10.5f, 5.0f), -0.5f);
        basaltSpine += 8.8f * Ridge(point, new Vector2(14, -9.8f), new Vector2(8.9f, 5.2f), 0.55f);
        var saddle = 9.6f * Ridge(point, new Vector2(5.8f, -6.3f), new Vector2(7.4f, 5.2f), -0.62f);
        var southFissure = 6.2f * Ridge(point, new Vector2(-10.4f, 12.1f), new Vector2(6.4f, 3.6f), 0.47f);
        var westernTooth = 5.0f * Ridge(point, new Vector2(-16.6f, 12.7f), new Vector2(2.9f, 4.1f), -0.32f);
        return basaltSpine + westernTooth - saddle - southFissure;
    }

    public static bool InBridgeGap(Vector2 worldXz)
    {
        var a = Horizontal(MainLanding);
        var b = Horizontal(SatelliteLanding + SatelliteOrigin);
        var direction = (b - a).Normalized();
        var along = (worldXz - a).Dot(direction);
        var span = a.DistanceTo(b);
        var offAxis = Mathf.Abs((worldXz - a).Cross(direction));
        return along > 0.85f && along < span - 0.85f && offAxis < ChannelClearance;
    }

    public static float ShoreCut(Vector2 point, float top)
    {
        var access = RouteGrade(point, BeachAccess);
        var shore = Mathf.SmoothStep(22.0f, 24.1f, point.Y);
        shore *= (Mathf.SmoothStep(-20.3f, -17.5f, point.X) * (1.0f - Mathf.SmoothStep(1.2f, 3.2f, point.X)));
        var cleared = Mathf.Lerp(top, Mathf.Min(top, -1.15f), shore);
        var gangway = 1.0f - Mathf.SmoothStep(1.45f, 2.5f, access.X);
        return Mathf.Lerp(cleared, Mathf.Min(cleared, access.Y - 0.3f), gangway);
    }

    public static float FeatherRoute(Vector2 point, float top, Vector3[] route)
    {
        var grade = RouteGrade(point, route);
        return Mathf.Lerp(grade.Y - 0.78f, top, Mathf.SmoothStep(1.65f, 3.0f, grade.X));
    }

    public static float LevelLanding(Vector2 point, float top, Vector3 landing)
    {
        var distance = point.DistanceTo(Horizontal(landing));
        return Mathf.Lerp(landing.Y - 0.19f, top, Mathf.SmoothStep(LandingRadius, LandingRadius + 1.1f, distance));
    }
}
