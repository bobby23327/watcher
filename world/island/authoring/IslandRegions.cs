using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

internal static class IslandRegions
{
    internal readonly record struct Paving(string Marker, string OutputName, int Seed);

    internal static IReadOnlyList<Paving> MainlandPaving { get; } = Array.AsReadOnly<Paving>(
    [
        new("HarbourServiceYard", "harbour_service_yard", 19329),
        new("EastStoneTerrace", "east_stone_terrace", 60355),
    ]);

    private static readonly RegionSiteSurvey MainSites = new("res://world/island/regions/main_device_sites.tscn",
        MainlandPaving.Select(surface => surface.Marker));
    private static readonly RegionSiteSurvey SatelliteSites = new("res://world/island/regions/satellite_device_sites.tscn", []);

    internal static readonly Vector3[] HarbourSteps =
    [
        new(3.68f, 2.04f, 21), new(4.65f, 3.06f, 21.16f),
        new(5.65f, 4.10f, 21.20f), new(6.8f, 5.30f, 21.20f)
    ];

    internal static readonly Vector3[] EastLoop =
    [
        CoastalLayout.BeachAccess[0], .. HarbourSteps, MainSites.Point("HarbourServiceYard"),
        new(15.3f, 5.3f, 21), new(17.55f, 6.9f, 19.75f), new(20, 9.8f, 17.8f),
        new(25, 13.2f, 13.8f), new(28.5f, 16.45f, 9.4f),
        MainSites.Point("EastStoneTerrace"),
        new(30.7f, 16.8f, 1.2f), new(29.7f, 18.1f, -8), new(25.8f, 19.2f, -14),
        new(21.8f, 20.0f, -19.5f), new(17.9f, 20.9f, -22), MainSites.Point("NorthWindCape"),
        new(10.5f, 20.9f, -20.5f), new(9.5f, 20.2f, -17), new(9, 19.2f, -10),
        new(8.5f, 20.1f, -4.5f), new(7.5f, 21.6f, 1.5f), new(5.6f, 21.88f, 2.7f), new(3.1f, 21.95f, 4.75f)
    ];

    internal static readonly Vector3[] BerthConnector =
    [
        new(-6.2f, 1.10f, 28.2f), new(-6.7f, 2.75f, 26.0f),
        new(-7.75f, 5.01f, 24.15f), new(-8.15f, 5.05f, 22.58f)
    ];

    internal static readonly Vector3[] WestLoop =
    [
        new(-3.5f, 18.2f, 12.5f), new(-7.45f, 18.83f, 12.75f), MainSites.Point("WestSaddle"),
        new(-15.35f, 19.05f, 10.8f), new(-15.15f, 18.7f, 8.6f), new(-14.93f, 18, 6.01f)
    ];

    internal static readonly Vector3[] MainOverhang =
    [
        new(-17.99f, 16.42f, 9.39f), new(-19.10f, 16.42f, 8.61f), MainSites.Point("BridgeOverhang")
    ];

    internal static readonly Vector3[] SatellitePass =
    [
        CoastalLayout.SatelliteClimb[1], new(10.85f, 15f, -3.55f), new(9, 13.6f, -0.5f),
        new(7, 12.85f, 2.4f), SatelliteSites.Point("RockToothGully"), new(1, 12.85f, 5),
        new(-3.5f, 13.4f, 6.6f), new(-7.3f, 14.7f, 7.8f), new(-11, 15.8f, 6.25f),
        SatelliteSites.Point("OuterSaltLedge")
    ];

    internal static readonly Vector3[] SatelliteReturn =
    [
        SatelliteSites.Point("OuterSaltLedge"), new(-15.8f, 15.8f, -2.20f), new(-15.2f, 17.05f, -4.55f),
        new(-12.55f, 18.5f, -5.25f), new(-8.0f, 19f, -5.40f), new(-4.5f, 19f, -4.2f),
        new(-3.55f, 19f, -1.0f), .. CoastalLayout.SatelliteClimb[^3..]
    ];

    internal static readonly Vector3[] SatelliteTide =
    [
        SatelliteSites.Point("RockToothGully"), new(7.6f, 12.85f, 6.6f), new(8.6f, 10f, 10.2f),
        new(6.4f, 8.45f, 12.9f), new(2, 6.65f, 13.6f), new(-2, 4.8f, 13.7f),
        new(-6.2f, 3f, 13.5f), new(-6.82f, 2.99f, 13.52f), new(-9.4f, 1.4f, 13.55f),
        new(-11.65f, -0.50f, 12.3f),
        new(-14.9f, -0.55f, 11.9f), new(-16.35f, 0.63f, 12.70f),
        new(-18.1f, 1.62f, 12.1f), SatelliteSites.Point("LowTideReef")
    ];

    internal static readonly Vector3[] ReefSteps = SatelliteTide[2..7];
    private static readonly Vector3[] TidalTrack = SatelliteTide[7..^1];

    private static readonly Vector3[] TidalRunoff =
    [
        new(-13.25f, -0.53f, 12.1f), new(-13.3f, -0.65f, 13.0f),
        new(-13.7f, -1.05f, 14.1f), new(-14.0f, -2.4f, 16.2f)
    ];

    private static readonly Vector3 SatelliteFork = new(10.73f, 15.16f, -4.59f);
    private static readonly Vector2 SatelliteForkOutward = new(0.55f, 0.835f);

    internal static readonly RegionGround Main = new(MainSites,
        [EastLoop, BerthConnector, WestLoop, MainOverhang], MainPavingClearance, MainlandRelief);
    internal static readonly RegionGround Satellite = new(SatelliteSites,
        [SatellitePass, SatelliteReturn, SatelliteTide, TidalRunoff], SatellitePavingClearance, TideTrackGrade);

    internal static bool ReservedGround(Vector2 point) =>
        Main.Reserved(point) || Satellite.Reserved(point - CoastalLayout.Horizontal(CoastalLayout.SatelliteOrigin));

    private static RegionGround.Grade MainlandRelief(Vector2 point, RegionGround.Grade grade)
    {
        float shore = BerthConnector[0].Z;
        // The sand keeps a continuous surf-to-dock approach under the toe of the new branch.
        float aboveSand = 1f - Mathf.SmoothStep(shore, shore + 0.75f, point.Y);
        grade = grade with { Influence = grade.Influence * aboveSand };
        var centre = new Vector2(-11.55f, 8.16f);
        var offset = (point - centre) / new Vector2(2.25f, 0.84f);
        float weight = 1f - Mathf.SmoothStep(0.39f, 1.05f, offset.Length());
        return weight > 0 ? grade.Blend(23.5f, weight) : grade;
    }

    private static RegionGround.Grade TideTrackGrade(Vector2 point, RegionGround.Grade grade)
    {
        var track = CoastalLayout.RouteGrade(point, TidalTrack);
        float wetLane = 1f - Mathf.SmoothStep(1.05f, 1.95f, track.X);
        float beyondPad = Mathf.SmoothStep(-0.08f, 0.65f, SatelliteSites["LowTideReef"].EdgeDistance(point));
        float weight = wetLane * beyondPad;
        return weight > 0 ? grade.Blend(track.Y, weight) : grade;
    }

    private static float MainPavingClearance(Vector2 point, float elevation)
    {
        elevation = RegionGround.MeetPaving(elevation, SiteLayout.ClosestRouteGrade(point), SiteLayout.PathHalfWidth);
        elevation = RegionGround.FitFlight(point, elevation, HarbourSteps);
        var approach = CoastalLayout.RouteGrade(point, CoastalLayout.MainApproach);
        elevation = RegionGround.MeetPaving(elevation, approach, SiteLayout.PathHalfWidth);
        return RegionGround.MeetPaving(elevation, new Vector2(point.Length(), TowerCourt.DeckLevel), TowerCourt.ApronRadius);
    }

    private static float SatellitePavingClearance(Vector2 point, float elevation)
    {
        elevation = RegionGround.FitFlight(point, elevation, ReefSteps);
        var trail = CoastalLayout.RouteGrade(point, CoastalLayout.SatelliteClimb);
        elevation = RegionGround.MeetPaving(elevation, trail, SiteLayout.PathHalfWidth);
        float radial = point.DistanceTo(CoastalLayout.Horizontal(CoastalLayout.Lookout));
        elevation = RegionGround.MeetPaving(elevation, new Vector2(radial, CoastalLayout.Lookout.Y), CoastalSteps.LookoutRadius);
        return FitSatelliteFork(point, elevation);
    }

    private static float FitSatelliteFork(Vector2 point, float elevation)
    {
        var offset = point - CoastalLayout.Horizontal(SatelliteFork);
        float across = offset.Dot(SatelliteForkOutward);
        float along = SatelliteForkOutward.Cross(offset);
        // Bring the shoulder up to the side of the sloped flight while leaving bedding below the stone.
        float merge = (1f - Mathf.SmoothStep(0.94f, 2.0f, offset.Length())) * Mathf.SmoothStep(-0.81f, -0.03f, across);
        float shoulder = SatelliteFork.Y - 0.012f + along * 0.18f;
        return Mathf.Lerp(elevation, shoulder, merge);
    }
}
