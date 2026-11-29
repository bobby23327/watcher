#if TOOLS
using Godot;
using System.IO;
using System.Linq;

internal static class ObstacleBakeVerification
{
    internal static void VerifyNavigation(VoyageBuoyLayout layout, VoyageChart chart, BuoyBakeWater water,
        BuoyRoute[] routes, BakedBuoy[] buoys)
    {
        Require(layout != null, "The chart requires the published buoy layout.");
        layout.Validate(chart.Bounds);
        Require(layout.Revision == BuoyBakeOutput.Revision(chart, water, routes, buoys), "Stale buoy layout revision.");
        Require(layout.Routes.Length == routes.Length && layout.Routes.Zip(routes).All(pair =>
            pair.First.Id == pair.Second.Id && pair.First.DestinationId == pair.Second.To.Coast
            && pair.First.Centerline.SequenceEqual(pair.Second.Track)), "Published buoy routes differ from their low-water survey.");
        Require(layout.Placements.Length == buoys.Length && layout.Placements.Zip(buoys).All(pair =>
            SameBuoy(pair.First, pair.Second.Mark)), "Published buoy anchors differ from their checked activity areas.");
    }

    private static bool SameBuoy(VoyageBuoyPlacement first, VoyageBuoyPlacement second) =>
        first.Id == second.Id && first.RouteId == second.RouteId && first.Kind == second.Kind
        && first.Anchor == second.Anchor && first.DriftRadius == second.DriftRadius && first.Depth == second.Depth;

    internal static void VerifyLayout(ObstacleBakeNavigation navigation, ObstacleBakeSite[] sites)
    {
        VerifyKinds(sites);
        var grid = new ObstacleBakeGrid(navigation.Chart.Bounds, ObstacleBakeTrial.MacroCellMeters);
        var structures = sites.Where(site => site.Obstacle.IsMegastructure).ToArray();
        Require(structures.Select(site => grid.Cell(site.Obstacle.Center)).Distinct().Count() == structures.Length,
            "Megastructures share a macro cell.");
        var meso = new ObstacleBakeGrid(navigation.Chart.Bounds, ObstacleBakeTrial.ReefCellMeters);
        var reefs = sites.Where(site => !site.Obstacle.IsMegastructure).ToArray();
        Require(reefs.Select(site => meso.Cell(site.Obstacle.Center)).Distinct().Count() == reefs.Length,
            "Reefs share a meso cell.");
        for (int i = 0; i < sites.Length; i++)
        {
            var rejection = navigation.Check(sites[i], sites[..i]);
            Require(rejection == ObstacleRejection.None, $"'{sites[i].Obstacle.Id}' failed clearance with {rejection}.");
        }
        foreach (var site in structures) VerifySightline(navigation, site);
    }

    private static void VerifyKinds(ObstacleBakeSite[] sites)
    {
        int structureCount = ObstacleBakeTrial.Structures.Length * ObstacleBakeTrial.StructureVariants;
        int reefCount = ObstacleBakeTrial.Reefs.Length * ObstacleBakeTrial.RockVariants;
        Require(sites.Length == structureCount + reefCount
            && sites.Select(site => site.Obstacle.Id).Distinct().Count() == sites.Length, "Wrong count or duplicate obstacle ID.");
        foreach (var kind in ObstacleBakeTrial.Structures) VerifyVariants(sites, kind, ObstacleBakeTrial.StructureVariants);
        foreach (var kind in ObstacleBakeTrial.Reefs) VerifyVariants(sites, kind, ObstacleBakeTrial.RockVariants);
    }

    private static void VerifyVariants(ObstacleBakeSite[] sites, VoyageObstacleKind kind, int variants) =>
        Require(sites.Where(site => site.Obstacle.Kind == kind).Select(site => site.Obstacle.Variant)
            .Order().SequenceEqual(Enumerable.Range(0, variants)), $"Wrong variants for {kind}.");

    private static void VerifySightline(ObstacleBakeNavigation navigation, ObstacleBakeSite site)
    {
        var obstacle = site.Obstacle;
        string routeId = ObstacleBakeTrial.LandmarkRoute(obstacle.Kind, obstacle.Variant);
        if (routeId == null)
            Require(navigation.Routes.All(route => ObstacleBakeNavigation.DistanceToTrack(site, route)
                > ObstacleBakeNavigation.OffshoreSeparation), $"'{obstacle.Id}' is too close to a shipping route.");
        else
            Require(navigation.Routes.Any(route => route.Id == routeId && navigation.Observe(site, route) != null),
                $"'{obstacle.Id}' has no clear outbound sightline from '{routeId}'.");
    }

    internal static void CompareTrials(ObstacleBakeResult[] first, ObstacleBakeResult[] second)
    {
        Require(first.Length == second.Length, "The two passes tested different seed counts.");
        foreach (var (one, two) in first.Zip(second))
            Require(one.Seed == two.Seed && one.Failure == two.Failure && one.Rejections.SequenceEqual(two.Rejections)
                && one.Sites.Select(site => site.Obstacle).SequenceEqual(two.Sites.Select(site => site.Obstacle)),
                $"Seed {one.Seed} produced different results between passes.");
    }

    internal static void VerifyResource(Rect2 bounds, VoyageObstacle[] obstacles, string revision)
    {
        var layout = ResourceLoader.Load<VoyageObstacleLayout>(ObstacleBakeOutput.LayoutPath,
            cacheMode: ResourceLoader.CacheMode.IgnoreDeep);
        Require(layout != null && layout.Revision == revision && layout.Resolve(bounds).SequenceEqual(obstacles),
            "The obstacle resource did not round-trip its revision and placements.");
    }

    internal static void CheckClearanceCases()
    {
        var edge = new Vector2(ObstacleBakeTrial.MacroCellMeters, 1000f);
        var bridge = new ObstacleBakeSite(new("bridge", VoyageObstacleKind.Bridge, 0, edge - Vector2.Right * 15f, 0f, 1));
        var wreck = new ObstacleBakeSite(new("wreck", VoyageObstacleKind.Wreck, 0, edge + Vector2.Right * 15f, 0f, 2));
        Require(ObstacleBakeNavigation.Touches(bridge, wreck), "Adjacent macro cells hid a footprint conflict.");
        var arch = new ObstacleBakeSite(new("arch", VoyageObstacleKind.BasaltArch, 0, Vector2.Zero, Mathf.Pi / 4f, 3));
        var offset = arch.Obstacle.DirectionToChart(Vector2.Down) * (arch.Obstacle.HalfSize.Y * 2f + 1f);
        var parallel = new ObstacleBakeSite(arch.Obstacle with { Center = offset });
        Require(arch.Envelope.Intersects(parallel.Envelope) && !ObstacleBakeNavigation.Touches(arch, parallel),
            "Rotated reef clearance used unrotated bounds.");
        var channel = new ObstacleBakeNavigation.Channel(new(-150f, 0f), new(150f, 0f), BuoyBakeWater.ChannelHalfWidth,
            ObstacleRejection.Channel);
        foreach (var kind in new[] { VoyageObstacleKind.Magnetite, VoyageObstacleKind.Blowhole })
        {
            var hazard = new VoyageObstacle("hazard", kind, 0, new Vector2(0f, 131f), 0f, 4);
            Require(channel.Touches(new(hazard)) && !channel.Touches(new(hazard with { Center = new Vector2(0f, 133f) })),
                $"{kind} influence used the wrong channel exclusion.");
        }
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidDataException(message);
    }
}
#endif
