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

    private async Task RunLegacyDepartures(VoyageBuoyRoute route)
    {
        var coast = Runtime.Chart.Coasts.Single(item => item.Id == route.DestinationId);
        var proxy = _streaming.GetChildren().OfType<Node3D>().Single(node => node.SceneFilePath == coast.Proxy);
        for (int cycle = 1; cycle <= LegacyDepartureCycles; cycle++)
        {
            PlaceOutboardOfGate(route, LegacyHandoffEndFromGate);
            await WaitForLegacyNear(coast, proxy);
            await MeasureLegacyDeparture(route, coast, cycle);
            RequireLegacyRetired(coast, proxy);
        }
    }

    private async Task WaitForLegacyNear(VoyageCoastDefinition coast, Node3D proxy)
    {
        long started = Stopwatch.GetTimestamp();
        do
        {
            await NextFrame();
            if (Stopwatch.GetElapsedTime(started).TotalSeconds > LegacyNearReadyTimeoutSeconds)
                throw new TimeoutException($"Legacy near scenery did not take over at {BoatPoint()}.");
        }
        while (!PresentVoyageScene(coast.CollisionAndTerrain) || !PresentVoyageScene(coast.Facilities) || proxy.IsVisibleInTree());
        RequireLegacyTakeover(coast, proxy);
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
            throw new InvalidOperationException("Legacy departure must leave the distant proxy and retire both near scenes.");
    }
}
