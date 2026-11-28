using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class IslandRegionsTest : AsyncSceneTest
{
    internal readonly record struct Site(string Name, float Width, bool Offshore = false)
    {
        internal string Path => $"BasaltIsland/{(Offshore ? "Satellite/" : "")}DeviceSites/{Name}";
    }

    internal static readonly Site[] Sites =
    [
        new("HarbourServiceYard", 5), new("NorthWindCape", 3), new("WestSaddle", 3),
        new("EastStoneTerrace", 3), new("BridgeOverhang", 2),
        new("OuterSaltLedge", 5, true), new("RockToothGully", 3, true), new("LowTideReef", 2, true),
    ];

    private const float Headroom = 2.4f, FloorTolerance = 0.15f, GeometryTolerance = 0.10f;
    private const float SampleSpacing = 0.35f, ProbeDistance = 0.45f, SampleBorder = 0.015f;
    private const float ElevationArrival = 0.65f, Arrival = 0.22f;
    private const float LegTimeoutSeconds = 22f, UnsupportedLimit = 0.65f, SettleSeconds = 0.22f;
    private const float LowWater = -0.9f, HighWater = 0.9f, DryAllowance = 0.04f;
    private const float NorthWind = 20f, RainRate = 16f, MinimumWindDifference = 0.5f;
    private const float ClimateProbeHeight = 1.55f, MinimumPassageTime = 55f, MaximumPassageTime = 70f;
    private const uint VisualLayer = 1u << 30;
    private static readonly StringName WalkForward = "survey_forward";
    private Main _game;
    private PatrolPlayer Player => _game.Player;
    private WatchStation Station => _game.Station;
    private Node3D Satellite => Station.GetNode<Node3D>("BasaltIsland/Satellite");
    private PhysicsDirectSpaceState3D Space => Root.World3D.DirectSpaceState;
    private CoastalRopeBridge Bridge => Station.RequireFixture<CoastalRopeBridge>("coastal_rope_bridge");
    private float StepTime => 1f / Engine.PhysicsTicksPerSecond;
    private int _steps;
    private float _unsupported;

    protected override async Task RunTest()
    {
        string mode = OS.GetCmdlineUserArgs() switch
        {
            [] => "all",
            [string subset] when subset is "geometry" or "passage" or "loops" or "satellite" or "tide" or "exposure" => subset,
            _ => throw new ArgumentException("Pass one of geometry, passage, loops, satellite, tide or exposure."),
        };
        try
        {
            await LoadPatrol();
            if (mode is "all" or "geometry")
            {
                CheckSiteSurvey();
                CheckSouthRailing();
                await CheckSites();
            }
            if (mode is "all" or "passage") await CheckPassage();
            if (mode is "all" or "loops") await CheckMainlandLoops();
            if (mode is "all" or "loops" or "satellite") await CheckSatelliteLoop();
            if (mode is "all" or "tide") await CheckTide();
            if (mode is "all" or "exposure") await CheckExposure();
            GD.Print($"Twin-island validation passed ({mode}).");
        }
        finally
        {
            Input.ActionRelease(WalkForward);
            if (IsInstanceValid(_game)) _game.QueueFree();
            await ToSignal(this, SignalName.ProcessFrame);
        }
        Quit();
    }

    private async Task LoadPatrol()
    {
        _game = FormerWatchStation.Patrol();
        var station = _game.GetNode<WatchStation>("WatchStation");
        Require(station.SetWeatherPreset(WeatherPreset.DeadCalm) == Error.Ok, "Could not stage a calm sea.");
        Root.AddChild(_game);
        await ToSignal(this, SignalName.PhysicsFrame);
    }

    private static void CheckSiteSurvey()
    {
        var frame = new Transform3D(new Basis(Vector3.Up, Mathf.Pi * 0.5f), new Vector3(11, 4, -8));
        var site = MakeSiteSurvey(frame, DeviceSite.GroundFinish.Masonry, ["TestTerrace"])["TestTerrace"];
        Require(site.Frame.Origin.IsEqualApprox(new Vector3(6, 7, -10)) && site.Frame.Basis.IsEqualApprox(frame.Basis),
            "Bake must use the inherited device site translation and heading.");
        Require(site.Finish == DeviceSite.GroundFinish.Masonry && site.Span.IsEqualApprox(Vector2.One * 5.4f),
            "Bake lost the supported finish or the clearance around the device site.");
        RequireFinishRejected(DeviceSite.GroundFinish.Masonry, []);
        RequireFinishRejected(DeviceSite.GroundFinish.Bedrock, ["TestTerrace"]);
    }

    private static RegionSiteSurvey MakeSiteSurvey(Transform3D frame, DeviceSite.GroundFinish finish, string[] paving)
    {
        var root = new Node3D { Name = "SurveyFrame", Transform = frame };
        try
        {
            var site = new DeviceSite { Name = "TestTerrace", Position = new(2, 3, -5), Footprint = new(3, 3), Finish = finish };
            root.AddChild(site);
            site.Owner = root;
            using var scene = new PackedScene();
            Require(scene.Pack(root) == Error.Ok, "Could not pack the moved device site fixture.");
            return new RegionSiteSurvey(scene, paving);
        }
        finally
        {
            root.Free();
        }
    }

    private static void RequireFinishRejected(DeviceSite.GroundFinish finish, string[] paving)
    {
        try
        {
            MakeSiteSurvey(Transform3D.Identity, finish, paving);
        }
        catch (InvalidOperationException error) when (error.Message.Contains("baked surfaces require", StringComparison.Ordinal))
        {
            return;
        }
        throw new InvalidOperationException("Bake accepted a finish that disagrees with the configured paving surfaces.");
    }

    private static void CheckSouthRailing()
    {
        var post = new Vector2(-2.1631f, 10.0935f);
        const float PostRadius = 0.18f;
        var route = GD.Load<PackedScene>("res://world/island/routes/south.tscn").Instantiate<Node3D>();
        try
        {
            var ironwork = route.GetNode<MeshInstance3D>("IronBollardsAndChain");
            var guard = ironwork.GetNode<CollisionShape3D>("ChainAndBollardCollision/ForgedBarrier");
            var shape = (ConcavePolygonShape3D)guard.Shape;
            Require(ironwork.Mesh.GetFaces().Any(point => Xz(point).DistanceTo(post) < PostRadius),
                "The West Saddle gate cut away the visible South Circuit post outside its approach.");
            Require(shape.GetFaces().Any(point => Xz(point).DistanceTo(post) < PostRadius),
                "The restored South Circuit post has no baked player collision.");
        }
        finally
        {
            route.Free();
        }
    }

    private async Task CheckSites()
    {
        var geometry = new Node3D { Name = "VisibleSurfaceProbes" };
        Root.AddChild(geometry);
        foreach (string group in new[] { "detail_basalt", "detail_steps", "detail_apron" })
            AddVisualProbes(geometry, group);
        await ToSignal(this, SignalName.PhysicsFrame);
        await ToSignal(this, SignalName.PhysicsFrame);
        foreach (var site in Sites)
            CheckSite(site);
        geometry.QueueFree();
        await ToSignal(this, SignalName.PhysicsFrame);
    }

    private void AddVisualProbes(Node parent, string group)
    {
        foreach (var mesh in GetNodesInGroup(group).OfType<MeshInstance3D>())
        {
            if (!Station.IsAncestorOf(mesh) || !mesh.IsVisibleInTree()) continue;
            var shape = mesh.Mesh?.CreateTrimeshShape()
                ?? throw new InvalidOperationException($"{mesh.GetPath()} has no visible mesh.");
            var body = new StaticBody3D { CollisionLayer = VisualLayer, CollisionMask = 0 };
            parent.AddChild(body);
            body.GlobalTransform = mesh.GlobalTransform;
            body.AddChild(new CollisionShape3D { Shape = shape });
        }
    }

    private void CheckSite(Site site)
    {
        var marker = Station.GetNode<DeviceSite>(site.Path);
        var expected = Vector2.One * site.Width;
        Require(marker.Footprint.IsEqualApprox(expected), $"{site.Name} footprint is {marker.Footprint}, expected {expected} m.");
        Require(marker.GlobalBasis.Y.IsEqualApprox(Vector3.Up), $"{site.Name} marker is not level.");
        var operating = new Vector2(expected.X, DeviceSite.OperationClearance);
        var approach = Vector2.Up * (expected.Y + operating.Y) / 2;
        CheckPatch(marker, Vector2.Zero, expected);
        CheckPatch(marker, approach, operating);
        GD.Print($"{site.Name}: {expected.X:F1} by {expected.Y:F1} m, floor and approach supported.");
    }

    private void CheckPatch(Marker3D marker, Vector2 offset, Vector2 size)
    {
        var count = new Vector2I(Mathf.CeilToInt(size.X / SampleSpacing), Mathf.CeilToInt(size.Y / SampleSpacing));
        for (int z = 0; z <= count.Y; z++)
        for (int x = 0; x <= count.X; x++)
        {
            var part = new Vector2((float)x / count.X, (float)z / count.Y) - Vector2.One / 2f;
            var local = offset + part * (size - Vector2.One * SampleBorder * 2f);
            var probe = marker.ToGlobal(new(local.X, 0, local.Y));
            float floor = FloorAt(probe, Player.CollisionMask);
            float geometry = FloorAt(probe, VisualLayer);
            Require(Mathf.Abs(floor - probe.Y) <= FloorTolerance,
                $"{marker.Name} lacks level support at {probe}; collision floor {floor:F3} m.");
            Require(Mathf.Abs(floor - geometry) <= GeometryTolerance,
                $"{marker.Name} has a mesh/collision gap at {probe}: mesh {geometry:F3}, floor {floor:F3} m.");
        }
        RequireAirVolume(marker, offset, size);
    }

    private void RequireAirVolume(Marker3D marker, Vector2 center, Vector2 size)
    {
        float height = Headroom - FloorTolerance;
        using var box = new BoxShape3D { Size = new(size.X - SampleBorder, height, size.Y - SampleBorder) };
        using var query = new PhysicsShapeQueryParameters3D
        {
            Shape = box,
            Transform = marker.GlobalTransform * new Transform3D(Basis.Identity,
                new(center.X, FloorTolerance + height / 2f, center.Y)),
            CollisionMask = Player.CollisionMask | VisualLayer,
        };
        Require(Space.IntersectShape(query, 1).Count == 0,
            $"{marker.Name} has an obstruction in the {Headroom:F1} m height envelope above {center}.");
    }

    private float FloorAt(Vector3 nominal, uint mask)
    {
        using var query = PhysicsRayQueryParameters3D.Create(
            nominal + Vector3.Up * ProbeDistance, nominal - Vector3.Up * ProbeDistance, mask);
        using var hit = Space.IntersectRay(query);
        return hit.Count == 0 ? float.NegativeInfinity : hit["position"].AsVector3().Y;
    }

    private async Task CheckPassage()
    {
        Station.Ocean.Sea.SetTideLevel(LowWater);
        await Place(Station.GetNode<Marker3D>(FormerWatchStation.Landing).GlobalPosition);
        int start = _steps;
        await Follow("landing ramp and shore connection", LandingApproach());
        await Follow("south stairs", RouteThrough("dock", IslandRegions.BerthConnector[^1]).Reverse()
            .Concat(Route("south").Take(12).Reverse()));
        await Follow("tower to bridge", TakeWestApproach());
        await Cross(false);
        await Follow("outer passage", Outer(CoastalLayout.SatelliteClimb.Skip(1).Take(1).Concat(IslandRegions.SatellitePass)));
        float seconds = (_steps - start) * StepTime;
        GD.Print($"Home landing via the lighthouse and suspension bridge to OuterSaltLedge: {seconds:F2} s at walk speed.");
        Require(seconds is >= MinimumPassageTime and <= MaximumPassageTime,
            $"Main passage needs {MinimumPassageTime:F0}–{MaximumPassageTime:F0} seconds, measured {seconds:F2}.");
    }

    private static Vector3[] LandingApproach() =>
    [
        new(-6.2f, 1.45f, 33.4f), new(-6.2f, 1.0f, 28.3f),
        .. IslandRegions.BerthConnector,
    ];

    private static IEnumerable<Vector3> TakeWestApproach() => Route("north").Take(4)
        .Concat(Route("west").Take(5)).Concat(CoastalLayout.MainApproach);

    private async Task CheckMainlandLoops()
    {
        Station.Ocean.Sea.SetTideLevel(HighWater);
        await RoundTrip("east coast loop", IslandRegions.EastLoop
            .Concat(Route("south").Take(12)).Concat(Route("dock")));
        await RoundTrip("west saddle loop", IslandRegions.WestLoop
            .Concat(RouteThrough("west", IslandRegions.WestLoop[^1]).Reverse())
            .Concat(Route("north").Take(4).Reverse()).Concat(RouteThrough("south", IslandRegions.WestLoop[0])));
        await RoundTrip("bridge overhang spur", IslandRegions.MainOverhang);
    }

    private async Task CheckSatelliteLoop()
    {
        Station.Ocean.Sea.SetTideLevel(HighWater);
        await Place(CoastalLayout.MainApproach[^2]);
        await Follow("main bridge landing", CoastalLayout.MainApproach.TakeLast(2));
        await Cross(false);
        var outerLoop = CoastalLayout.SatelliteClimb.Take(2).Concat(IslandRegions.SatellitePass)
            .Concat(IslandRegions.SatelliteReturn).Concat(CoastalLayout.SatelliteClimb.Reverse());
        await RoundTrip("satellite loop", Outer(outerLoop), place: false);
        await Cross(true);
        await Follow("bridge return to inland", CoastalLayout.MainApproach.Reverse());
    }

    private async Task Cross(bool reverse)
    {
        const int DeckSamples = 12;
        bool carried = false;
        for (int i = 1; i <= DeckSamples; i++)
        {
            float t = i / (float)DeckSamples;
            await Reach(reverse ? "bridge to mainland" : "bridge to satellite", Bridge.SampleDeckPosition(reverse ? 1f - t : t));
            carried |= Bridge.RiderLoad > 0f;
        }
        Require(carried, "The suspension deck never supported the patrol capsule.");
    }

    private async Task CheckTide()
    {
        var branch = Outer(IslandRegions.SatelliteTide).ToArray();
        var bottom = branch.OrderBy(point => point.Y).Take(2).ToArray();
        var sample = (bottom[0] + bottom[1]) / 2f;
        float floor = FloorAt(sample, Player.CollisionMask);
        Require(float.IsFinite(floor), $"Tidal branch has no ground at {sample}.");
        Station.Ocean.Sea.SetTideLevel(LowWater);
        float lowDepth = Station.SeaHeightAt(Xz(sample)) - floor;
        Require(lowDepth <= DryAllowance, $"Tidal access remains {lowDepth:F2} m under water at low tide.");
        await RoundTrip("low-tide reef dry access", branch);
        Station.Ocean.Sea.SetTideLevel(HighWater);
        float highDepth = Station.SeaHeightAt(Xz(sample)) - floor;
        Require(highDepth >= SurveyWalker.WaterlineAtChest, $"High-tide branch can still be waded at {highDepth:F2} m.");
        foreach (var site in Sites)
        {
            var point = Station.GetNode<Marker3D>(site.Path).GlobalPosition;
            Require(Station.SeaHeightAt(Xz(point)) <= point.Y + DryAllowance,
                $"{site.Name} operating floor is under water at high tide.");
        }
        GD.Print($"Tidal reef access: {lowDepth:F2} m water depth at low tide, {highDepth:F2} m at high tide.");
    }

    private async Task CheckExposure()
    {
        Station.Ocean.SetConditions(new AirConditions(0, NorthWind, RainRate));
        await ToSignal(this, SignalName.PhysicsFrame);
        var cape = Station.SampleTerrainExposure(ProbeAt("NorthWindCape"));
        var saddle = Station.SampleTerrainExposure(ProbeAt("WestSaddle"));
        var roof = Station.SampleTerrainExposure(ProbeAt("BridgeOverhang"));
        GD.Print($"North wind: cape {cape.Air.WindSpeed:F2} m/s, saddle {saddle.Air.WindSpeed:F2} m/s, " +
            $"alcove {roof.Air.RainRate:F2} mm/h (sheltered {roof.Sheltered}).");
        Require(!cape.Sheltered && !saddle.Sheltered && cape.Air.WindSpeed >= saddle.Air.WindSpeed + MinimumWindDifference,
            "The grass saddle should be exposed to less north wind than the headland.");
        Require(roof.Sheltered && Mathf.IsZeroApprox(roof.Air.RainRate) && cape.Air.RainRate > 0f,
            "The basalt roof should shelter the sample in the same rain that reaches the cape.");
    }

    private Vector3 ProbeAt(string name) =>
        Station.GetNode<Marker3D>(Sites.Single(site => site.Name == name).Path).GlobalPosition + Vector3.Up * ClimateProbeHeight;

    private IEnumerable<Vector3> Outer(IEnumerable<Vector3> local) => local.Select(Satellite.ToGlobal);
    private static Vector3[] Route(string name) => SiteLayout.Routes.Single(route => route.Station == name).SurveyedWaypoints();

    private static IEnumerable<Vector3> RouteThrough(string name, Vector3 junction)
    {
        var points = Route(name);
        int next = Array.FindIndex(points, point => point.IsEqualApprox(junction));
        if (next < 0) throw new InvalidOperationException($"Route {name} has no junction at {junction}.");
        return points.Take(next + 1);
    }

    private async Task RoundTrip(string name, IEnumerable<Vector3> path, bool place = true)
    {
        var points = path.ToArray();
        if (place) await Place(points[0]);
        await Follow(name, points);
        await Follow($"{name} reverse", points.Reverse());
        GD.Print($"{name}: traversed in both directions.");
    }

    private async Task Follow(string name, IEnumerable<Vector3> points)
    {
        int start = _steps;
        foreach (var point in points) await Reach(name, point);
        GD.Print($"{name}: {(_steps - start) * StepTime:F2} s.");
    }

    private async Task Reach(string name, Vector3 target)
    {
        for (int i = 0; i < LegTimeoutSeconds / StepTime; i++)
        {
            var offset = target - Player.GlobalPosition;
            var horizontal = offset.Slide(Vector3.Up);
            if (horizontal.Length() < Arrival && Mathf.Abs(offset.Y) < ElevationArrival) return;
            await Step(horizontal.Normalized());
            Require(Player.CurrentMedium == SurveyWalker.Medium.Land, $"{name}: the route entered water at {Player.GlobalPosition}.");
            Require(_unsupported <= UnsupportedLimit,
                $"{name}: lost floor for {_unsupported:F2} s at {Player.GlobalPosition}, toward {target}.");
        }
        var contacts = Enumerable.Range(0, Player.GetSlideCollisionCount()).Select(i => Player.GetSlideCollision(i))
            .Select(hit => $"{(hit.GetCollider() as Node)?.GetPath()} normal {hit.GetNormal()}");
        throw new TimeoutException($"{name}: cannot reach {target} from {Player.GlobalPosition} " +
            $"with velocity {Player.Velocity}; contacts {string.Join(", ", contacts)}.");
    }

    private async Task Place(Vector3 feet)
    {
        Player.PlaceVoyager(feet + Vector3.Up * FloorTolerance, 0f, 0f, Vector3.Zero);
        for (int i = 0; i < SettleSeconds / StepTime; i++) await Step(Vector3.Zero);
        Require(Player.IsOnFloor(), $"No support at the route start {feet}; feet {Player.GlobalPosition}.");
        _unsupported = 0f;
    }

    private async Task Step(Vector3 direction)
    {
        if (direction.IsZeroApprox()) Input.ActionRelease(WalkForward);
        else
        {
            Player.GlobalRotation = Vector3.Up * Mathf.Atan2(-direction.X, -direction.Z);
            Input.ActionPress(WalkForward);
        }
        await ToSignal(this, SignalName.PhysicsFrame);
        _unsupported = Player.IsOnFloor() ? 0 : _unsupported + StepTime;
        _steps++;
    }

    private static Vector2 Xz(Vector3 value) => new(value.X, value.Z);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
