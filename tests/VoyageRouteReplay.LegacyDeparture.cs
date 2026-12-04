using Godot;
using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

public partial class VoyageRouteReplay
{
    private const float LegacyDepartureStartFromGate = 850f;
    private const int LegacyDepartureCycles = 2;
    private const double LegacyNearReadyTimeoutSeconds = 120d;
    private const float CoastOverlapDistance = 220f;
    private const float OutsideOverlapDistance = 135f;
    private const float OverlapDepartureTimeoutSeconds = 90f;

    private async Task RunLegacyDepartures(VoyageBuoyRoute route)
    {
        var coast = Runtime.Chart.Coasts.Single(item => item.Id == route.DestinationId);
        var proxy = CoastProxy(coast);
        for (int cycle = 1; cycle <= LegacyDepartureCycles; cycle++)
        {
            PlaceOutboardOfGate(route, LegacyHandoffEndFromGate);
            await WaitForLegacyNear(coast, proxy, $"legacy_arrival_{cycle}");
            await MeasureLegacyDeparture(route, coast, cycle);
            RequireLegacyRetired(coast, proxy);
        }
    }

    private async Task RunLegacyCoastOverlap(VoyageBuoyRoute route)
    {
        var legacy = Runtime.Chart.Coasts.Single(item => item.Id == route.DestinationId);
        var lookout = Runtime.Chart.Coasts.Single(item => item.Id == "kittiwake");
        var legacyEdge = legacy.CoastalBounds.End;
        var lookoutEdge = lookout.CoastalBounds.Position;
        var eastbound = (lookoutEdge - legacyEdge).Normalized();
        PlaceReplayBoat(legacyEdge + eastbound * OutsideOverlapDistance, eastbound);
        var legacyProxy = CoastProxy(legacy);
        var lookoutProxy = CoastProxy(lookout);
        await WaitForLegacyNear(legacy, legacyProxy, "legacy_overlap_start");
        await SailAcrossCoastOverlap(legacy, legacyProxy, lookout, lookoutProxy, lookoutEdge, eastbound);
        await SailAcrossCoastOverlap(lookout, lookoutProxy, legacy, legacyProxy, legacyEdge, -eastbound);
    }

    private async Task SailAcrossCoastOverlap(VoyageCoastDefinition departing, Node3D far,
        VoyageCoastDefinition arriving, Node3D arrivalProxy, Vector2 edge, Vector2 heading)
    {
        PlaceReplayBoat(edge - heading * CoastOverlapDistance, heading);
        Boat.SetAnchor(true);
        await WaitForLegacyNear(arriving, arrivalProxy, $"{arriving.Id}_overlap_arrival");
        RequireLegacyTakeover(departing, far);
        GD.Print($"Both {departing.Id} and {arriving.Id} near coasts are visible at {BoatPoint()}.");
        Boat.SetAnchor(false);
        await RunLeg($"{arriving.Id}_alone", edge - heading * OutsideOverlapDistance, OpenSeaArrival,
            OverlapDepartureTimeoutSeconds);
        RequireLegacyRetired(departing, far);
    }

    private Node3D CoastProxy(VoyageCoastDefinition coast) =>
        _streaming.GetChildren().OfType<Node3D>().Single(node => node.SceneFilePath == coast.Proxy);

    private async Task WaitForLegacyNear(VoyageCoastDefinition coast, Node3D proxy, string leg)
    {
        StartSampling();
        long started = Stopwatch.GetTimestamp();
        do
        {
            await NextFrame();
            RecordFrame();
            if (Stopwatch.GetElapsedTime(started).TotalSeconds > LegacyNearReadyTimeoutSeconds)
                throw new TimeoutException($"{coast.Id} near scenery did not take over at {BoatPoint()}.");
        }
        while (!PresentVoyageScene(coast.CollisionAndTerrain) || !PresentVoyageScene(coast.Facilities) || proxy.IsVisibleInTree());
        RequireLegacyTakeover(coast, proxy);
        // Visibility can change before the first frame that uses the newly installed materials.
        await NextFrame();
        RecordFrame();
        PrintLeg(leg, (float)Stopwatch.GetElapsedTime(started).TotalSeconds, "wall-seconds");
    }

    private bool PresentVoyageScene(string path) =>
        _streaming.GetChildren().OfType<Node3D>().Any(node => node.SceneFilePath == path && node.IsVisibleInTree());

    private async Task MeasureLegacyDeparture(VoyageBuoyRoute route, VoyageCoastDefinition coast, int cycle)
    {
        PlaceOutboardOfGate(route, LegacyDepartureStartFromGate, GateHeading.Outbound);
        var gate = route.Centerline[^1];
        var outbound = (route.Centerline[^2] - gate).Normalized();
        void ObserveExit(Node node)
        {
            if (node.SceneFilePath != coast.Facilities && node.SceneFilePath != coast.CollisionAndTerrain) return;
            GD.Print($"Legacy retired cycle={cycle} path={node.SceneFilePath} samples={_frameMs.Count} " +
                $"qpc={Stopwatch.GetTimestamp()} unix_ms={DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}.");
        }
        _streaming.ChildExitingTree += ObserveExit;
        try
        {
            await RunLeg($"legacy_departure_{cycle}", gate + outbound * LegacyHandoffStartFromGate, OpenSeaArrival);
        }
        finally { _streaming.ChildExitingTree -= ObserveExit; }
    }

    private void RequireLegacyRetired(VoyageCoastDefinition coast, Node3D proxy)
    {
        var scenes = _streaming.GetChildren().OfType<Node3D>();
        if (!proxy.IsVisibleInTree() || scenes.Any(scene => scene.SceneFilePath == coast.CollisionAndTerrain ||
            scene.SceneFilePath == coast.Facilities))
            throw new InvalidOperationException($"Departure from {coast.Id} must leave its distant proxy and retire both near scenes.");
    }
}
