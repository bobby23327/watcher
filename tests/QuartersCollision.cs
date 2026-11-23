using Godot;
using System;
using System.Threading.Tasks;

public partial class QuartersCollision : AsyncSceneTest
{
    private const float Radius = StationSmoke.StairWalkRadius;
    private const float UpperDeck = 12.0f;
    private const float FootTolerance = 0.15f;
    private const float MiddleDeck = 5.0f;
    private const float ArrivalDistance = 0.085f;
    private const float TimeStep = 1.0f / 60.0f;
    private const int FlightTimeout = 1650;
    private const int LowerTreads = 72;
    private const int UpperTreads = 44;
    private const float MinimumHeadroom = 1.72f;
    private const float ProbeReach = 0.28f;
    private const uint ArchitectureLayer = 1;

    private Node3D _rooms;
    private PatrolPlayer _player;
    private int _contacts;

    protected override async Task RunTest()
    {
        var shell = GD.Load<PackedScene>("res://world/lighthouse/lighthouse.tscn").Instantiate<Node3D>();
        _rooms = GD.Load<PackedScene>("res://world/quarters/quarters.tscn").Instantiate<Node3D>();
        _player = GD.Load<PackedScene>("res://game/player.tscn").Instantiate<PatrolPlayer>();
        Root.AddChild(shell);
        Root.AddChild(_rooms);
        Root.AddChild(_player);
        _player.SetControlled(false);
        await ToSignal(this, SignalName.PhysicsFrame);
        CheckServiceRoom();
        CheckWatchRoom();
        CheckLanternRoom();
        CheckStairStructure();
        MeasureDoorHeadroom();
        MeasureFlight(0.0f, MiddleDeck, LowerTreads);
        MeasureFlight(MiddleDeck, UpperDeck - MiddleDeck, UpperTreads);
        await WalkStairs();
        _player.QueueFree();
        _rooms.QueueFree();
        shell.QueueFree();
        await ToSignal(this, SignalName.ProcessFrame);
        GD.Print($"Quarters: {_contacts} fitted/open-space probes passed; patrol climbed and descended both flights.");
        Quit();
    }

    private void CheckServiceRoom()
    {
        Probe("ServiceRoom/FlareLocker", new(0, .43f, .48f), new(0, .43f, 0), true);
        Probe("ServiceRoom/SpareCable", new(0, .39f, .55f), new(0, .39f, .10f), true);
        Probe("ServiceRoom/SpareCable", new(.62f, .36f, 0), new(.40f, .36f, 0), false);
        Probe("ServiceRoom/EmergencyCutoff", new(0, .49f, .51f), new(0, .49f, .33f), true);
        Probe("ServiceRoom/CeramicFusePanel", new(0, .51f, .28f), new(0, .51f, 0), true);
        Probe("ServiceRoom/OilskinRack", new(0, 1.1f, .40f), new(0, 1.1f, .14f), true);
    }

    private void CheckWatchRoom()
    {
        Probe("WatchRoom/ObservationDesk", new(.34f, .35f, .44f), new(.34f, .35f, -.17f), false);
        Probe("WatchRoom/ObservationDesk", new(.33f, .86f, 0), new(.33f, .72f, 0), true);
        Probe("WatchRoom/IronBed", new(-.48f, .16f, .28f), new(.47f, .16f, .28f), false);
        Probe("WatchRoom/IronBed", new(0, .56f, 0), new(0, .42f, 0), true);
        Probe("WatchRoom/PushedBackChair", new(0, .52f, 0), new(0, .39f, 0), true);
        Probe("WatchRoom/PushedBackChair", new(0, .27f, .30f), new(0, .27f, -.29f), false);
        Probe("WatchRoom/CoalStove", new(0, .54f, .42f), new(0, .54f, 0), true);
        Probe("WatchRoom/CoalStove", new(.44f, 2.4f, 0), new(.20f, 2.4f, 0), false);
        Probe("WatchRoom/Gramophone", new(0, .89f, 0), new(0, .63f, 0), true);
        Probe("WatchRoom/Logbooks", new(0, .45f, 0), new(0, .19f, 0), true);
    }

    private void CheckLanternRoom()
    {
        Probe("LanternControls/ArcConsole", new(-2.76f, 1.20f, 0), new(-2.76f, .83f, 0), true);
        Probe("LanternControls/ArcConsole", new(-2.77f, .50f, .27f), new(-2.77f, .26f, .27f), false);
        Probe("LanternControls/TransitTelescope", new(0, 1.37f, .27f), new(0, 1.15f, .27f), true);
        Probe("LanternControls/OpenLandingHatch", new(-.22f, .50f, .20f), new(.01f, .50f, .20f), true);
        Probe("LanternControls/Bathometer", new(0, .15f, .22f), new(0, .15f, .02f), true);
    }

    private void CheckStairStructure()
    {
        Probe("Decks", new(0, 4.60f, 0.8f), new(0, 5.08f, .8f), true);
        Probe("Decks", new(0, 11.65f, 1.2f), new(0, 12.1f, 1.2f), true);
        Probe("HelicalStair", new(0, 3.158f, 2.50f), new(0, 3.158f, 2.10f), true);
        Probe("HelicalStair", new(0, 2.97f, 2.50f), new(0, 2.97f, 2.10f), false);
    }

    private void Probe(string path, Vector3 from, Vector3 to, bool expected)
    {
        var target = _rooms.GetNode<Node3D>(path);
        using var query = PhysicsRayQueryParameters3D.Create(target.ToGlobal(from), target.ToGlobal(to), ArchitectureLayer);
        using var result = _rooms.GetWorld3D().DirectSpaceState.IntersectRay(query);
        var hit = result.Count > 0 && target.IsAncestorOf(result["collider"].AsGodotObject() as Node);
        if (expected ? !hit : result.Count != 0)
            throw new InvalidOperationException($"Unexpected fixture contact {path} at {from} → {to}: {result}.");
        _contacts++;
    }

    private void MeasureDoorHeadroom()
    {
        float minimum = float.PositiveInfinity;
        foreach (float x in new[] { -.28f, 0f, .28f })
        foreach (float z in new[] { 2.45f, Radius, 3.02f })
        {
            var floor = new Vector3(x, 0, z);
            if (!TryContact(floor + Vector3.Up * .06f, floor + Vector3.Up * 3.25f, out var roof))
                throw new InvalidOperationException($"Missing stair soffit over south doorway at {floor}.");
            minimum = Math.Min(minimum, roof.Y);
        }
        if (minimum < MinimumHeadroom)
            throw new InvalidOperationException($"Insufficient south doorway approach clearance: {minimum:F3} m.");
        GD.Print($"South entrance: nine clearances beneath iron staircase, minimum {minimum:F3} m.");
    }

    private void MeasureFlight(float baseY, float rise, int steps)
    {
        string flight = baseY == 0 ? "LowerFlight" : "LanternFlight";
        var frame = _rooms.GetNode<MeshInstance3D>($"HelicalStair/SpiralStair/{flight}");
        var triangles = frame.Mesh.GetFaces();
        float minimum = float.PositiveInfinity;
        float treadDifference = 0;
        for (int i = 0; i < steps; ++i)
        {
            float top = NosingHeight(triangles, Mathf.Tau * i / steps + 0.005f);
            foreach (float offset in new[] { 0.04f, 0.5f, 0.96f })
            {
                float angle = Mathf.Tau * (i + offset) / steps;
                var foot = new Vector3(Mathf.Cos(angle) * Radius, top, Mathf.Sin(angle) * Radius);
                if (!TryContact(foot + Vector3.Up * ProbeReach, foot - Vector3.Up * ProbeReach, out var floor))
                    throw new InvalidOperationException($"Missing tread support at {foot}.");
                treadDifference = Math.Max(treadDifference, Math.Abs(floor.Y - top));
                if (TryContact(floor + Vector3.Up * .08f, floor + Vector3.Up * 5, out var ceiling))
                    minimum = Math.Min(minimum, ceiling.Y - floor.Y);
            }
        }
        if (minimum < MinimumHeadroom || treadDifference > 0.108f)
            throw new InvalidOperationException($"Stair envelope at {baseY}: {minimum:F3} headroom, {treadDifference:F3} tread error.");
        GD.Print($"Flight {baseY}–{baseY + rise}: {steps * 3} supports, minimum overhead {minimum:F3} m, maximum local tread/ramp difference {treadDifference:F3} m.");
    }

    private static float NosingHeight(Vector3[] triangles, float angle)
    {
        var point = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * Radius;
        float height = float.NegativeInfinity;
        for (int i = 0; i < triangles.Length; i += 3)
        {
            var a = triangles[i];
            var b = triangles[i + 1];
            var c = triangles[i + 2];
            if (Math.Abs(a.Y - b.Y) > .001f || Math.Abs(a.Y - c.Y) > .001f)
                continue;
            if (Geometry2D.PointIsInsideTriangle(point, new(a.X, a.Z), new(b.X, b.Z), new(c.X, c.Z)))
                height = Math.Max(height, a.Y);
        }
        if (!float.IsFinite(height))
            throw new InvalidOperationException($"No visible iron tread nosing at {angle} radians.");
        return height;
    }

    private bool TryContact(Vector3 from, Vector3 to, out Vector3 point)
    {
        using var query = PhysicsRayQueryParameters3D.Create(from, to, ArchitectureLayer);
        using var hit = _rooms.GetWorld3D().DirectSpaceState.IntersectRay(query);
        if (hit.Count == 0)
        {
            point = default;
            return false;
        }
        point = hit["position"].AsVector3();
        return true;
    }

    private async Task WalkStairs()
    {
        _player.PlaceEye(new Vector3(0, SurveyWalker.EyeHeight + .05f, 4.02f));
        await WalkTo(new Vector2(0, 1.36f), 0);
        await WalkTo(new Vector2(1.70f, .06f), 0);
        await WalkTo(new Vector2(Radius, .02f), 0);
        for (var i = 0; i < 10; ++i)
            await Step(Vector3.Zero);
        await Traverse(1, MiddleDeck);
        await VisitWatchRoom();
        await Traverse(1, UpperDeck);
        await WalkTo(new Vector2(1.69f, .41f), UpperDeck);
        await WalkTo(new Vector2(.46f, 2.08f), UpperDeck);
        await WalkTo(new Vector2(.06f, 3.62f), UpperDeck);
        await WalkTo(new Vector2(.46f, 2.08f), UpperDeck);
        await WalkTo(new Vector2(1.69f, .41f), UpperDeck);
        await WalkTo(new Vector2(Radius, .16f), UpperDeck);
        await Traverse(-1, MiddleDeck);
        await Traverse(-1, 0.0f);
        await WalkTo(new Vector2(1.70f, .06f), 0);
        await WalkTo(new Vector2(0, 1.36f), 0);
        await WalkTo(new Vector2(0, 4.02f), 0);
    }

    private async Task VisitWatchRoom()
    {
        await WalkTo(new Vector2(2.08f, .03f), MiddleDeck);
        await WalkTo(new Vector2(1.94f, -.74f), MiddleDeck);
        await WalkTo(new Vector2(.89f, -.72f), MiddleDeck);
        await WalkTo(new Vector2(1.94f, -.74f), MiddleDeck);
        await WalkTo(new Vector2(2.08f, .03f), MiddleDeck);
        await WalkTo(new Vector2(Radius, .16f), MiddleDeck);
    }

    private async Task WalkTo(Vector2 target, float floorHeight)
    {
        for (var tick = 0; tick < FlightTimeout / 3; ++tick)
        {
            Vector3 foot = _rooms.ToLocal(_player.GlobalPosition);
            var offset = target - new Vector2(foot.X, foot.Z);
            if (offset.Length() < ArrivalDistance && Math.Abs(foot.Y - floorHeight) < FootTolerance)
                return;
            await Step(new Vector3(offset.X, 0, offset.Y).Normalized());
        }
        var collider = _player.GetSlideCollisionCount() > 0 ? _player.GetSlideCollision(0).GetCollider() as Node : null;
        throw new InvalidOperationException($"Landing route to {target} blocked at {_player.GlobalPosition}, collider {collider?.GetPath()}.");
    }

    private async Task Traverse(int direction, float destination)
    {
        for (var tick = 0; tick < FlightTimeout; ++tick)
        {
            Vector3 foot = _rooms.ToLocal(_player.GlobalPosition);
            if (Math.Abs(foot.Y - destination) <= FootTolerance && foot.Z * direction > 0.065f && foot.X > 2.45f && tick > 15)
                return;
            float heading = Mathf.Atan2(foot.Z, foot.X) + direction * StationSmoke.StairLookahead;
            Vector3 waypoint = new(Radius * Mathf.Cos(heading), foot.Y, Radius * Mathf.Sin(heading));
            await Step((waypoint - foot).Normalized());
        }
        throw new InvalidOperationException($"Patrol stalled toward deck {destination} at {_player.GlobalPosition}.");
    }

    private async Task Step(Vector3 direction)
    {
        _player.AdvanceMotion(direction, false, false, 0.0f, TimeStep);
        await ToSignal(this, SignalName.PhysicsFrame);
    }
}
