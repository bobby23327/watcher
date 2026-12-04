using Godot;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class VoyageRouteReplay
{
    private const float GateArrival = 4.5f;
    private const float BerthTurnRoom = 60f;
    private const float SeawardHeadingDot = 0.20f;
    private const float BerthAlignment = 22f;
    private const float BerthApproach = 10f;
    private const float BuoyReplayAnchorRadius = 2.9f;
    private const float BuoyReplayAnchorSpeed = 0.72f;
    private const float LegacyHandoffStartFromGate = 1_024f;
    private const float LegacyHandoffEndFromGate = 400f;

    private enum GateHeading { Inbound, Outbound }

    private Task RunBakedBuoyRoute()
    {
        bool legacy = HasOption("buoys-legacy");
        if (legacy && HasOption("buoys-kittiwake")) throw new ArgumentException("Select one baked buoy route.");
        bool handoff = HasOption("legacy-handoff");
        bool departure = HasOption("legacy-departure");
        bool overlap = HasOption("legacy-coast-overlap");
        if (!legacy && (handoff || departure || overlap))
            throw new ArgumentException("A legacy streaming probe requires the legacy buoy route.");
        var target = legacy ? "legacy_watch" : "kittiwake";
        var route = Runtime.Chart.BuoyLayout.Routes.Single(item => item.DestinationId == target);
        if (handoff) return RunLegacyHandoff(route);
        if (departure) return RunLegacyDepartures(route);
        if (overlap) return RunLegacyCoastOverlap(route);
        var berth = Runtime.Chart.Berths.Single(item => item.Id == target);
        return HasOption("buoy-dock-probe") ? ApproachFromOutboard(route, berth) : RunBakedSailingPassage(route, berth);
    }

    private async Task RunBakedSailingPassage(VoyageBuoyRoute route, VoyageBerth berth)
    {
        var homeApproach = WatchPierApproach();
        Report($"Baked route {route.Id}, {route.Centerline.Length} open-water points, buoys enabled {!HasOption("without-buoys")}.");
        await RunLeg("watch_channel_out", homeApproach, HarbourArrival);
        await FollowPoints(route.Id + "_out", route.Centerline, GateArrival);
        await AnchorAtRouteEnd(berth);
        if (!HasOption("round-trip")) return;
        Boat.SetAnchor(false);
        await FollowPoints(route.Id + "_return", route.Centerline.Reverse().ToArray(), GateArrival);
        await RunLeg("watch_channel_in", homeApproach, HarbourArrival);
        await AnchorAtRouteEnd(Runtime.Chart.HomeBerth);
    }

    private async Task ApproachFromOutboard(VoyageBuoyRoute route, VoyageBerth berth)
    {
        const float TurningRunIn = 42f;
        PlaceOutboardOfGate(route, TurningRunIn);
        await RunLeg(route.Id + "_gate", route.Centerline[^1], GateArrival);
        await AnchorAtRouteEnd(berth);
    }

    private async Task RunLegacyHandoff(VoyageBuoyRoute route)
    {
        var coast = Runtime.Chart.Coasts.Single(item => item.Id == route.DestinationId);
        PlaceOutboardOfGate(route, LegacyHandoffStartFromGate);
        var proxy = _streaming.GetChildren().OfType<Node3D>().Single(node => node.SceneFilePath == coast.Proxy);
        if (!proxy.IsVisibleInTree() || _streaming.GetChildren().OfType<Node3D>().Any(node => node.SceneFilePath == coast.CollisionAndTerrain))
            throw new InvalidOperationException("Legacy handoff must begin at the offshore proxy.");
        void ObserveTerrain(Node node)
        {
            if (node.SceneFilePath == coast.CollisionAndTerrain)
                GD.Print($"Legacy terrain entered after {_frameMs.Count} samples at {BoatPoint()}.");
        }
        void ObserveProxy() => GD.Print($"Legacy proxy visible={proxy.Visible} after {_frameMs.Count} samples at {BoatPoint()}.");
        _streaming.ChildEnteredTree += ObserveTerrain;
        proxy.VisibilityChanged += ObserveProxy;
        try
        {
            // Keep steering toward the gate so a headwind cannot stall the boat at the sampling boundary.
            await RunLeg(route.Id + "_handoff", route.Centerline[^1], LegacyHandoffEndFromGate, steeringArrival: GateArrival);
        }
        finally
        {
            _streaming.ChildEnteredTree -= ObserveTerrain;
            proxy.VisibilityChanged -= ObserveProxy;
        }
        RequireLegacyTakeover(coast, proxy);
    }

    private void RequireLegacyTakeover(VoyageCoastDefinition coast, Node3D proxy)
    {
        var scenes = _streaming.GetChildren().OfType<Node3D>();
        if (!scenes.Single(node => node.SceneFilePath == coast.CollisionAndTerrain).IsVisibleInTree()
            || !scenes.Single(node => node.SceneFilePath == coast.Facilities).IsVisibleInTree()
            || proxy.IsVisibleInTree() || !_streaming.RequiredReady(BoatPoint()))
            throw new InvalidOperationException("Legacy terrain, facilities and collision must take over from the proxy.");
    }

    private void PlaceOutboardOfGate(VoyageBuoyRoute route, float distance, GateHeading facing = GateHeading.Inbound)
    {
        var gate = route.Centerline[^1];
        var heading = (gate - route.Centerline[^2]).Normalized();
        var start = gate - heading * distance;
        if (facing == GateHeading.Outbound) heading = -heading;
        PlaceReplayBoat(start, heading);
    }

    private void PlaceReplayBoat(Vector2 point, Vector2 heading)
    {
        var start = point - Runtime.Origin;
        float height = _game.Station.SeaHeightAt(start);
        float yaw = Mathf.Atan2(-heading.X, -heading.Y);
        Boat.Place(new(start.X, height, start.Y), yaw, Vector2.Zero, BoatMooring.Free, Vector2.Zero, 0f);
        _game.Player.TakeHelm(Boat.Seat, yaw, -0.10f);
    }

    private Vector2 WatchPierApproach()
    {
        var island = _game.Station.Coast.Island;
        using var islandLayout = island.Get("Layout").AsGodotDictionary();
        var route = islandLayout["boat_route"].AsVector3Array();
        // The first turning point clears the pier before the departure south to the shared offshore gate.
        var point = Runtime.ChartPosition(island.ToGlobal(route[1]));
        return new((float)point.X, (float)point.Z);
    }

    private async Task FollowPoints(string label, Vector2[] points, float tolerance)
    {
        for (int index = 0; index < points.Length; index++)
            await RunLeg($"{label}_{index + 1}", points[index], tolerance);
    }

    private async Task AnchorAtRouteEnd(VoyageBerth berth)
    {
        var point = new Vector2(berth.Boat.X, berth.Boat.Z);
        await AlignForBerth(berth, point);
        await ApproachBerthPoint(berth.Id + "_berth_approach", point, BerthApproach);
        StartSampling();
        float elapsed = 0f;
        while (BoatPoint().DistanceTo(point) > BuoyReplayAnchorRadius || Boat.VelocityXZ.Length() > BuoyReplayAnchorSpeed)
        {
            if (elapsed > DepartureTimeoutSeconds)
            {
                PrintLeg(berth.Id + "_berth_stop_timeout", elapsed);
                throw new TimeoutException($"Cannot slow to anchor off {berth.Id} from {BoatPoint()}.");
            }
            DriveInput(AnchorApproachControl(point));
            await NextFrame();
            elapsed += (float)_game.GetProcessDeltaTime();
            RecordFrame();
        }
        if (_frameMs.Count > 0) PrintLeg(berth.Id + "_berth_stop", elapsed);
        DriveInput(Vector2.Zero);
        VoyagePatrol.LowerAnchorInPlace(Boat);
        Report($"Baked route anchored off {berth.Id} at {BoatPoint()}, approach {elapsed:F1} simulated seconds.");
        await ToSignal(_tree, SceneTree.SignalName.PhysicsFrame);
        await NextFrame();
    }

    private Vector2 AnchorApproachControl(Vector2 point)
    {
        const float LeverRatePerMeter = 0.061f;
        const float MinimumLeverRate = 0.08f, MaximumLeverRate = 0.6f;
        float distance = BoatPoint().DistanceTo(point);
        if (distance <= BuoyReplayAnchorRadius) return new(0f, VoyagePatrol.LeverRate(Boat, 0f));
        var controls = ControlToward(point, BuoyReplayAnchorRadius, SailingTarget.Berth);
        float leverRate = Mathf.Clamp(distance * LeverRatePerMeter, MinimumLeverRate, MaximumLeverRate);
        return new(controls.X, Mathf.Sign(controls.Y) * Mathf.Min(Mathf.Abs(controls.Y), leverRate));
    }

    private async Task AlignForBerth(VoyageBerth berth, Vector2 point)
    {
        var outward = BoatDrive.Forward(berth.Yaw);
        var heading = BoatDrive.Forward(Boat.GlobalRotation.Y);
        // A launch arriving across the pier needs clear water for its turning circle.
        if (BoatPoint().DistanceTo(point) < BerthTurnRoom && heading.Dot(outward) > SeawardHeadingDot)
            await ApproachBerthPoint(berth.Id + "_berth_turn", point + outward * BerthTurnRoom, HarbourArrival);
        await ApproachBerthPoint(berth.Id + "_berth_alignment", point + outward * BerthAlignment, HarbourArrival);
    }

    private Task ApproachBerthPoint(string label, Vector2 point, float arrival) => BoatPoint().DistanceTo(point) <= arrival
        ? Task.CompletedTask : RunLeg(label, point, arrival, DepartureTimeoutSeconds);

    private async Task RunBuoyProbes()
    {
        var layout = Runtime.Chart.BuoyLayout;
        string destination = HasOption("buoys-legacy") ? "legacy_watch" : "kittiwake";
        var route = layout.Routes.Single(item => item.DestinationId == destination);
        bool pair = HasOption("buoy-pair");
        bool[] states = pair ? [false, true, true, false] : [!HasOption("without-buoys")];
        foreach (var kind in Enum.GetValues<VoyageBuoyKind>())
        {
            var mark = layout.Placements.First(item => item.RouteId == route.Id && item.Kind == kind);
            await ProbeBuoy(mark, states);
        }
    }

    private async Task ProbeBuoy(VoyageBuoyPlacement mark, bool[] states)
    {
        const float ViewingDistance = 18f;
        float yaw = mark.Heading + Mathf.Pi / 5f;
        var view = mark.Anchor + new Vector2(Mathf.Sin(yaw), Mathf.Cos(yaw)) * ViewingDistance;
        bool captured = false;
        for (int i = 0; i < states.Length; i++)
        {
            bool on = states[i];
            string label = $"{mark.Kind}_{(on ? "on" : "off")}_{i + 1}";
            Runtime.SetBuoysForReplay(on);
            await SampleStationaryView(label, view, yaw, CostProbeFrames);
            if (on && !captured && HasOption("buoy-capture"))
            {
                CaptureBuoy(mark);
                captured = true;
            }
        }
    }

    private void CaptureBuoy(VoyageBuoyPlacement mark)
    {
        if (DisplayServer.GetName() == "headless") throw new InvalidOperationException("The buoy capture needs a rendering device.");
        string folder = ProjectSettings.GlobalizePath("res://.godot/buoy-verification");
        Directory.CreateDirectory(folder);
        string time = HasOption("night") ? "night" : "day";
        string path = Path.Combine(folder, $"{mark.Id}-{time}.png");
        using var image = Root.GetTexture().GetImage();
        if (image.SavePng(path) != Error.Ok) throw new IOException($"Cannot save buoy image '{path}'.");
        Report($"Captured {path}.");
    }
}
