using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class WatchWindowPatrol : WatchStartupTest
{
    private const string IslandPath = "res://world/island/window_station/window_island.tscn";
    private const string Forward = "survey_forward";
    private const float HorizontalArrival = 0.30f, VerticalArrival = 0.84f, MinimumProgress = 0.12f;
    private const float StallSeconds = 3f, MaximumAirborneSeconds = 0.65f;
    private const float LowTide = -0.9f, HighTide = 0.9f;
    private readonly record struct Stop(string Operator, string Fixture, string Control, bool Indoors = false);
    private enum FloorSurvey { FollowElevation, FollowInteriorRamp }
    private Godot.Collections.Dictionary _layout;
    private Node3D _island;
    private RouteCameraEvidence _routeEvidence;
    private int _ticks, _airborne, _longestAirborne;

    protected override async Task RunTest()
    {
        var args = OS.GetCmdlineUserArgs();
        Require(args.Length == 1 && args[0] is "tower" or "stations" or "cave", "Choose tower, stations or cave.");
        await OpenFromStartup();
        try
        {
            await CheckArrival();
            using var evidence = RouteCameraEvidence.Open(Game);
            _routeEvidence = evidence;
            await CaptureRoute("harbour-start");
            if (args[0] == "tower") await WalkToLantern();
            else await WalkAcross(args[0] == "stations");
            await CaptureRoute(args[0] + "-end");
            GD.Print($"F5 {args[0]} passed from {Game.Start.GlobalPosition} to {Player.GlobalPosition}, " +
                $"{Seconds(_ticks):F2}s walked, longest unsupported {Seconds(_longestAirborne):F3}s.");
        }
        finally
        {
            Input.ActionRelease(Forward);
            await ClosePatrol();
        }
        Quit();
    }

    private async Task CheckArrival()
    {
        _island = Station.Coast.Island;
        Require(_island.SceneFilePath == IslandPath, $"WATCH loaded {_island.SceneFilePath}.");
        _layout = _island.Get("Layout").AsGodotDictionary();
        Require(_layout.ContainsKey("summit_route"), "The production island has no surveyed walking route.");
        Require(Station.SetWeatherPreset(WeatherPreset.DeadCalm) == Error.Ok, "Cannot select calm weather for walking.");
        Station.Ocean.Sea.SetTideLevel(LowTide);
        for (int i = 0; i < Engine.PhysicsTicksPerSecond && !Player.IsOnFloor(); i++)
            await ToSignal(this, SignalName.PhysicsFrame);
        var dock = Game.Voyage.Chart.HomeBerth;
        Require(Player.IsOnFloor() && Player.GlobalPosition.DistanceTo(dock.Land) < 2f,
            $"New patrol did not spawn safely at the interior harbour: {Player.GlobalPosition}, berth {dock.Land}.");
        var afloat = VoyageOpeningPlan.LaunchWaterPosition(dock);
        Require(Game.Voyage.Boat.Mooring == BoatMooring.Anchored && XzDistance(Game.Voyage.Boat.GlobalPosition, afloat) < 1f,
            "The voyage launch is missing from the WATCH opening water.");
    }

    private async Task WalkToLantern()
    {
        var main = Route("route");
        var mountain = Route("summit_route");
        var structures = _island.GetNode<Node3D>("StationStructures");
        var stairs = structures.GetMeta("lighthouse_route").AsVector3Array();
        Require(stairs.Length > mountain.Length && mountain.SequenceEqual(stairs.Take(mountain.Length)),
            "The lantern route must include the complete mountain approach.");
        int fork = Array.FindIndex(main, waypoint => waypoint.IsEqualApprox(mountain[0]));
        Require(fork >= 0, "The mountain route has no junction on the port road.");
        foreach (var point in main.Take(fork + 1)) await WalkTo(_island.ToGlobal(point));
        for (int i = 0; i < stairs.Length; i++)
        {
            await WalkTo(_island.ToGlobal(stairs[i]), i < mountain.Length ? FloorSurvey.FollowElevation : FloorSurvey.FollowInteriorRamp);
            if (i == mountain.Length - 1) await CaptureRoute("tower-approach");
        }
        var room = Station.GetNode<Node3D>("LighthouseSite/Quarters/LanternControls");
        var beacon = Station.RequireFixture<LighthouseBeacon>("lighthouse_beacon");
        var feet = room.ToLocal(Player.GlobalPosition);
        Require(XzDistance(feet, Vector3.Zero) <= 3.3f && Mathf.Abs(feet.Y) < 0.85f && Player.IsOnFloor(),
            $"Patrol missed the physical lantern room at {room.GlobalPosition}, actual feet {Player.GlobalPosition}.");
        Require(Station.RequireFixture("lighthouse_entrance").GlobalPosition.Y > 95f &&
            XzDistance(beacon.GlobalPosition, room.GlobalPosition) < 1f, "The beacon and working lighthouse are separated.");
        GD.Print($"Official lantern floor {room.GlobalPosition.Y:F2}m, light {beacon.GlobalPosition}, room-local feet {feet}.");
    }

    private async Task WalkAcross(bool inspectStations)
    {
        var main = Route("route");
        int bridge = _layout["bridge_index"].AsInt32();
        for (int i = 0; i < main.Length; i++)
        {
            await WalkTo(_island.ToGlobal(main[i]));
            if (i == bridge || i == bridge + 1) await CaptureRoute(i == bridge ? "bridge-entry" : "bridge-exit");
            if (inspectStations) await InspectFrom(i, main[i]);
        }
        if (!inspectStations) await WalkCave();
    }

    private async Task WalkCave()
    {
        var cave = Route("cave_route");
        var lowest = cave.MinBy(waypoint => waypoint.Y);
        foreach (var point in cave)
        {
            await WalkTo(_island.ToGlobal(point));
            if (point == lowest) await CaptureRoute("cave-low-tide");
        }
        Input.ActionRelease(Forward);
        var sill = _island.ToGlobal(lowest);
        float low = Station.SeaHeightAt(new(sill.X, sill.Z));
        Require(low < sill.Y, $"The cave sill at {sill.Y:F2}m is underwater at low tide, sea {low:F2}m.");
        Station.Ocean.Sea.SetTideLevel(HighTide);
        Require(Station.SetWeatherPreset(WeatherPreset.Squall) == Error.Ok, "Cannot change production weather to squall.");
        await ToSignal(this, SignalName.PhysicsFrame);
        float high = Station.SeaHeightAt(new(sill.X, sill.Z));
        Require(high > sill.Y && Station.Ocean.Sea.TideLevel >= HighTide && Station.Ocean.Preset == WeatherPreset.Squall,
            $"Squall/high tide left the sill dry at {sill}, sea {high:F2}m.");
        Require(Player.IsOnFloor() && Player.GlobalPosition.Y > HighTide, "High water flooded the tidal refuge.");
        GD.Print($"Tidal cave sill {sill.Y:F2}m, low/high sea {low:F2}/{high:F2}m, refuge {Player.GlobalPosition.Y:F2}m.");
    }

    private async Task InspectFrom(int waypoint, Vector3 junction)
    {
        Stop[] stops = waypoint switch
        {
            2 => [new("Harbour/HydrophoneCantilever/Operator", "hydrophone_winch", "Harbour/HydrophoneCantilever/HydrophoneWinch/Checkout")],
            3 => [new("Harbour/DieselStation/Operator", "diesel_engine", "Harbour/DieselStation/Powerhouse/ServiceDoor/Checkout")],
            6 => [new("Instruments/AcousticOperator", "acoustic_probe", "Instruments/PickupTest")],
            _ when waypoint == Route("route").Length - 1 => [new("Instruments/MastOperator", "mast_power", "Instruments/CalibrationTest"),
                new("Instruments/WeatherShelter/Operator", "oscilloscope", "Instruments/WeatherShelter/ScopeWindow/RecorderTest", true)],
            _ => [],
        };
        foreach (var stop in stops)
        {
            var operatorPoint = Station.GetNode<Marker3D>(stop.Operator).GlobalPosition;
            if (stop.Indoors) await RecorderApproach(false);
            await WalkTo(operatorPoint);
            await OperateBench(stop);
            if (stop.Indoors) await RecorderApproach(true);
            await WalkTo(_island.ToGlobal(junction));
        }
    }

    private async Task RecorderApproach(bool leaving)
    {
        Vector3[] passage = [new(39.9f, 35.78f, -49.23f), new(39.9f, 36, -52.77f), new(38.35f, 36, -52.77f),
            new(38.35f, 36, -53.88f), new(37.3f, 36, -53.88f)];
        if (leaving) Array.Reverse(passage);
        foreach (var point in passage) await WalkTo(_island.ToGlobal(point));
    }

    private async Task OperateBench(Stop stop)
    {
        Input.ActionRelease(Forward);
        var fixture = Station.RequireFixture(stop.Fixture);
        var bench = Station.GetNode<Marker3D>(stop.Control);
        var readout = bench.GetChildren().OfType<Label3D>().Single();
        await AimAt(bench.GlobalPosition);
        Require(readout.Visible, $"Patrol cannot reach the {stop.Fixture} controls from {Player.GlobalPosition}.");
        string initial = readout.Text;
        await TapBenchKey();
        Require(readout.Visible && readout.Text != initial, $"F delivered no response at {stop.Fixture}.");
        await CaptureRoute(stop.Fixture);
        GD.Print($"Operated {stop.Fixture} from {Player.GlobalPosition}: {readout.Text}, fixture {fixture.GlobalPosition}.");
    }

    private async Task TapBenchKey()
    {
        foreach (bool pressed in new[] { true, false })
        {
            using var input = new InputEventKey { PhysicalKeycode = Key.F, Keycode = Key.F, Pressed = pressed };
            Input.ParseInputEvent(input);
            Input.FlushBufferedEvents();
            await ToSignal(this, SignalName.PhysicsFrame);
            await ToSignal(this, SignalName.PhysicsFrame);
        }
    }

    private Vector3[] Route(string name) => _layout[name].AsVector3Array();
    private Task CaptureRoute(string label)
    {
        if (_routeEvidence == null) return Task.CompletedTask;
        Input.ActionRelease(Forward);
        return _routeEvidence.Checkpoint(label);
    }

    private static float XzDistance(Vector3 a, Vector3 b) => (a - b).Slide(Vector3.Up).Length();
    private static float Seconds(int ticks) => (float)ticks / Engine.PhysicsTicksPerSecond;

    private async Task WalkTo(Vector3 target, FloorSurvey survey = FloorSurvey.FollowElevation)
    {
        int lastProgress = _ticks;
        float best = DistanceToWaypoint(target, survey);
        while (XzDistance(target, Player.GlobalPosition) > HorizontalArrival ||
            (survey == FloorSurvey.FollowElevation && Mathf.Abs(target.Y - Player.GlobalPosition.Y) > VerticalArrival))
        {
            var delta = target - Player.GlobalPosition;
            Player.GlobalRotation = Vector3.Up * Mathf.Atan2(-delta.X, -delta.Z);
            Input.ActionPress(Forward);
            await ToSignal(this, SignalName.PhysicsFrame);
            _ticks++;
            _airborne = Player.IsOnFloor() ? 0 : _airborne + 1;
            _longestAirborne = Math.Max(_airborne, _longestAirborne);
            if (Seconds(_ticks - lastProgress) > StallSeconds || Seconds(_airborne) > MaximumAirborneSeconds)
                throw new InvalidOperationException($"Foot patrol blocked at {Player.GlobalPosition} towards {target}, contacts {Contacts()}.");
            float distance = DistanceToWaypoint(target, survey);
            if (best - distance < MinimumProgress) continue;
            best = distance;
            lastProgress = _ticks;
        }
    }

    private float DistanceToWaypoint(Vector3 target, FloorSurvey survey) => survey == FloorSurvey.FollowInteriorRamp
        ? XzDistance(target, Player.GlobalPosition) : target.DistanceTo(Player.GlobalPosition);

    private string Contacts() => string.Join(", ", Enumerable.Range(0, Player.GetSlideCollisionCount())
        .Select(i => (Player.GetSlideCollision(i).GetCollider() as Node)?.GetPath().ToString()));
}
