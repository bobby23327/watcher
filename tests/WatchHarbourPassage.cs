using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class WatchHarbourPassage : WatchStartupTest
{
    private const string Use = "patrol_interact", Tie = "voyage_tie";
    private const float WaypointRadius = 4.5f, MooringRadius = 2.3f, MooringSpeed = 0.65f;
    private const float BerthApproachDistance = 12f, MaximumLegSeconds = 100f;
    private Vector2 _bridgeNear, _bridgeFar;
    private int _crossings, _ticks;
    private SurveyBoat Boat => Game.Voyage.Boat;

    protected override async Task RunTest()
    {
        await OpenFromStartup();
        try
        {
            var channel = ReadChannel();
            Require(Station.SetWeatherPreset(WeatherPreset.DeadCalm) == Error.Ok, "Cannot select calm passage conditions.");
            await BoardFromDock();
            foreach (var point in channel.Skip(1)) await DriveTo(Xz(point), false);
            Require(_crossings == 1, $"Outbound voyage crossed the bridge span {_crossings} times.");
            foreach (var point in channel.Reverse().Skip(1)) await DriveTo(Xz(point), point == channel[0]);
            Require(_crossings == 2, $"Return voyage missed the bridge span. Crossings: {_crossings}.");
            await LandAtHome();
            GD.Print($"F5 WATCH sailed the complete harbour channel twice in {(float)_ticks / Engine.PhysicsTicksPerSecond:F2}s; " +
                $"bridge crossings {_crossings}, player ashore {Player.GlobalPosition}, berth {Game.Voyage.Chart.HomeBerth.Id}.");
        }
        finally
        {
            VoyagePatrol.SetMovement(Vector2.Zero);
            await ClosePatrol();
        }
        Quit();
    }

    private Vector3[] ReadChannel()
    {
        var island = Station.Coast.Island;
        var data = island.Get("Layout").AsGodotDictionary();
        int crossing = data["bridge_index"].AsInt32();
        var road = data["route"].AsVector3Array();
        _bridgeNear = Xz(island.ToGlobal(road[crossing]));
        _bridgeFar = Xz(island.ToGlobal(road[crossing + 1]));
        var channel = data["boat_route"].AsVector3Array().Select(point => island.ToGlobal(point)).ToArray();
        Require(channel.Length > 2 && Xz(channel[0]).DistanceTo(Xz(Game.Voyage.Chart.HomeBerth.Boat)) < 0.5f,
            "The physical WATCH channel and charted berth disagree.");
        return channel;
    }

    private async Task BoardFromDock()
    {
        Require(Boat.Mooring == BoatMooring.Tied && !Player.Piloting, "Fresh patrol should begin ashore with the boat tied.");
        var hint = Game.Voyage.GetNode<CanvasLayer>("VoyagePrompts").GetChildren().OfType<Label>().Single();
        var departure = Player.GlobalPosition;
        await Tap(Use);
        Require(Player.GlobalPosition.DistanceTo(Boat.DeckExit.GlobalPosition) < 0.7f,
            $"E from {departure} left feet {Player.GlobalPosition}, berth {Game.Voyage.Chart.HomeBerth.Land}, deck {Boat.DeckExit.GlobalPosition}, " +
            $"clearance {Player.HasStandingRoom(Boat.DeckExit.GlobalPosition)}, hint '{hint.Text}'.");
        await Tap(Use);
        Require(Player.Piloting, "E from deck failed to engage the helm.");
        await Tap(Tie);
        Require(Boat.Mooring == BoatMooring.Free, "T failed to release the harbour lines.");
    }

    private async Task DriveTo(Vector2 target, bool mooring)
    {
        float arrival = mooring ? MooringRadius : WaypointRadius;
        int start = _ticks;
        while (Xz(Boat.GlobalPosition).DistanceTo(target) > arrival)
        {
            if (_ticks - start > MaximumLegSeconds * Engine.PhysicsTicksPerSecond)
                throw new TimeoutException($"Boat stalled at {Boat.GlobalPosition}, target {target}, yaw {Boat.RotationDegrees.Y:F1}.");
            var delta = target - Xz(Boat.GlobalPosition);
            float angle = Xz(-Boat.GlobalBasis.Z).AngleTo(delta);
            VoyagePatrol.SetMovement(new(Mathf.Clamp(angle * 3f, -1f, 1f), -Throttle(angle, delta.Length(), mooring)));
            await Step();
        }
        GD.Print($"Channel reached {target}, boat {Boat.GlobalPosition}, tick {_ticks}.");
    }

    private static float Throttle(float angle, float distance, bool mooring)
    {
        if (mooring && distance < BerthApproachDistance)
            return Mathf.Clamp((distance - MooringRadius) * 0.06f, 0.07f, 0.45f);
        return Mathf.Abs(angle) > Mathf.DegToRad(28) ? 0.68f : 0.9f;
    }

    private async Task Step()
    {
        var start = Xz(Boat.GlobalPosition);
        await ToSignal(this, SignalName.PhysicsFrame);
        var end = Xz(Boat.GlobalPosition);
        if (start != end && Geometry2D.SegmentIntersectsSegment(start, end, _bridgeNear, _bridgeFar).VariantType != Variant.Type.Nil)
            _crossings++;
        _ticks++;
    }

    private async Task LandAtHome()
    {
        VoyagePatrol.SetMovement(Vector2.Zero);
        for (int i = 0; i < 10 * Engine.PhysicsTicksPerSecond && Boat.VelocityXZ.Length() > MooringSpeed; i++) await Step();
        await Tap(Tie);
        Require(Boat.Mooring == BoatMooring.Tied, $"Returning T missed the mooring from {Boat.GlobalPosition}.");
        await Tap(Use);
        Require(!Player.Piloting, "Returning E failed to leave the helm.");
        var land = Game.Voyage.Chart.HomeBerth.Land;
        await AimAt(land);
        var toDock = Xz(land - Player.GlobalPosition).Normalized();
        float facing = Xz(-Player.Lens.GlobalBasis.Z).Normalized().Dot(toDock);
        GD.Print($"Returning deck: landing view cosine {facing:F3}, deck distance {Player.GlobalPosition.DistanceTo(Boat.DeckExit.GlobalPosition):F2}m.");
        await Tap(Use);
        Require(Xz(Player.GlobalPosition).DistanceTo(Xz(land)) < 0.65f && !Player.Piloting,
            $"Returning E missed the quay at {land}, player {Player.GlobalPosition}.");
    }

    private static Vector2 Xz(Vector3 point) => new(point.X, point.Z);
}
