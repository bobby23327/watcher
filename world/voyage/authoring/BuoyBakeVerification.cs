#if TOOLS
using Godot;
using System;
using System.IO;
using System.Linq;

internal static class BuoyBakeVerification
{
    internal static void Run(BuoyBakeWater water, BuoyRoute[] routes, BakedBuoy[] marks, string revision)
    {
        var readback = VoyageChart.Load().BuoyLayout;
        Require(readback.Revision == revision && readback.Placements.Length == marks.Length
            && readback.Placements.Select(mark => mark.Id).SequenceEqual(marks.Select(item => item.Mark.Id)),
            "The chart did not load the generated layout.");
        Require(readback.Routes.Length == routes.Length && readback.Routes.Zip(routes).All(pair =>
            pair.First.Id == pair.Second.Id && pair.First.DestinationId == pair.Second.To.Coast
            && pair.First.Centerline.SequenceEqual(pair.Second.Track)), "The chart did not load the baked centerlines.");
        foreach (var route in routes) VerifyRoute(route, marks);
        VerifyDepths(water, marks);
        VerifyObstacleRouting();
        VerifyOverlap();
        VerifyBounds(water.Bounds);
    }

    private static void VerifyRoute(BuoyRoute route, BakedBuoy[] marks)
    {
        int moorings = marks.Count(item => item.Mark.RouteId == route.Id && item.Mark.Kind == VoyageBuoyKind.MooringDrum);
        Require(moorings == (route.Length > BuoyBakePlacement.LongRoute ? 1 : 0), $"Wrong mooring count for '{route.Id}'.");
    }

    private static void VerifyDepths(BuoyBakeWater water, BakedBuoy[] marks)
    {
        foreach (var mark in marks)
        {
            float depth = water.MinimumLowDepth(mark.Mark.Anchor, mark.Mark.Anchor, mark.Radius);
            Require(depth == mark.MinimumLowDepth, $"'{mark.Mark.Id}' has stale low-water depth.");
            if (mark.Mark.Kind == VoyageBuoyKind.WhistleSpar) Require(depth >= 4.6f, $"'{mark.Mark.Id}' can ground at low water.");
        }
    }

    private static void VerifyObstacleRouting()
    {
        var bounds = new Rect2(-160f, -160f, 320f, 320f);
        var start = new Vector2(-120f, -5f);
        var finish = new Vector2(120f, 18f);
        const float ObstacleReach = 52f;
        bool Water(Vector2 a, Vector2 b) =>
            bounds.HasPoint(a) && bounds.HasPoint(b)
            && BuoyBakeWater.DistanceSquared(Vector2.Zero, a, b) > ObstacleReach * ObstacleReach;
        var finder = new BuoyBakePathfinder(bounds, Water);
        Vector2[] route = finder.Find(start, finish);
        Require(route.Length > 2 && route[0] == start && route[^1] == finish, "Grid routing skipped the blocked segment.");
        for (int i = 1; i < route.Length; i++) Require(Water(route[i - 1], route[i]), "Smoothing cut across a blocked segment.");
        Require(route.SequenceEqual(finder.Find(start, finish)), "Grid routing changed its tie-breaking.");
    }

    private static void VerifyOverlap()
    {
        var start = new BuoyPort("watch-outlet", "watch_station", new(-25f, 120f), new(-25f, 120f));
        var north = ProbeRoute(start, "north", [start.Gate, start.Gate + new Vector2(0f, -1200f)]);
        var northwest = ProbeRoute(start, "northwest",
            [start.Gate, start.Gate + new Vector2(0f, -720f), start.Gate + new Vector2(-630f, -720f)]);
        var southeast = ProbeRoute(start, "southeast", [start.Gate, start.Gate + new Vector2(720f, 960f)]);
        var groups = BuoyBakePlacement.GroupStations(new[] { north, northwest, southeast }
            .SelectMany(BuoyBakePlacement.Stations).ToList()).ToArray();
        Require(groups.Count(group => group.Length == 3) == 1 && groups.Count(group => group.Length == 2) == 2,
            "A future spoke bearing or overlapping leg produced duplicate stations.");
    }

    private static BuoyRoute ProbeRoute(BuoyPort start, string id, Vector2[] track) =>
        new(id, new(id, "ffffff", 1, 6f), start, new(id, id, track[^1], track[^1]), track);

    private static void VerifyBounds(Rect2 bounds)
    {
        var placement = new VoyageBuoyPlacement
        {
            Id = "out-of-bounds", RouteId = "test", Label = "TEST", Kind = VoyageBuoyKind.BellLight,
            Anchor = bounds.End - Vector2.One * 0.5f, Depth = 48f, DriftRadius = 1f, SignalColor = Colors.White,
            FlashCount = 1, FlashPeriod = 6f
        };
        try { placement.Validate(bounds); }
        catch (InvalidDataException) { return; }
        throw new InvalidDataException("A buoy drift envelope outside the chart was accepted.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException(message);
    }
}
#endif
