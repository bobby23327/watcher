using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class WatchHarbourPassage : WatchStartupTest
{
    private const string Use = "patrol_interact", Tie = "voyage_tie";
    private const float WaypointRadius = 4.5f, MooringRadius = 2.3f, MooringSpeed = 0.65f;
    private const float MaximumLegSeconds = 100f;
    private const float CruiseSpeed = 4.5f, TurningSpeed = 2.1f, MinimumBerthSpeed = 0.8f, MaximumBerthSpeed = 2.2f;
    private const float BerthSpeedPerMeter = 0.18f, MinimumAheadLever = 0.14f, BrakingLever = -0.30f;
    private const float BrakingTolerance = 0.25f;
    private const float FullRudderGain = 3f, TurnThresholdDegrees = 28f;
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
            using var evidence = RouteCameraEvidence.Open(Game);
            await ConfirmCamera(evidence, "quay");
            await BoardFromDock();
            await ConfirmCamera(evidence, "helm-departure");
            foreach (var point in channel.Skip(1)) await DriveTo(Xz(point), false);
            Require(_crossings == 1, $"Outbound voyage crossed the bridge span {_crossings} times.");
            await ConfirmCamera(evidence, "open-channel");
            foreach (var point in channel.Reverse().Skip(1)) await DriveTo(Xz(point), point == channel[0]);
            Require(_crossings == 2, $"Return voyage missed the bridge span. Crossings: {_crossings}.");
            await LandAtHome();
            await ConfirmCamera(evidence, "quay-return");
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
        await FinishBoatTransfer();
        Require(Player.Piloting, "E from deck failed to engage the helm.");
        await Tap(Tie);
        Require(Boat.Mooring == BoatMooring.Free, "T failed to release the harbour lines.");
    }

    private async Task DriveTo(Vector2 target, bool mooring)
    {
        float arrival = mooring ? MooringRadius : WaypointRadius;
        int start = _ticks;
        while (true)
        {
            if (_ticks - start > MaximumLegSeconds * Engine.PhysicsTicksPerSecond)
                throw new TimeoutException($"Boat stalled at {Boat.GlobalPosition}, target {target}, yaw {Boat.RotationDegrees.Y:F1}.");
            var delta = target - Xz(Boat.GlobalPosition);
            bool inRange = delta.Length() <= arrival;
            if (inRange && (!mooring || Boat.VelocityXZ.Length() <= MooringSpeed)) break;
            VoyagePatrol.SetMovement(ChannelControl(delta, mooring, inRange));
            await Step();
        }
        GD.Print($"Channel reached {target}, boat {Boat.GlobalPosition}, speed {Boat.VelocityXZ.Length():F2}m/s, tick {_ticks}.");
    }

    private Vector2 ChannelControl(Vector2 offset, bool mooring, bool inRange)
    {
        if (inRange) return new(0f, -VoyagePatrol.LeverRate(Boat, BrakingLever));
        float angle = Xz(-Boat.GlobalBasis.Z).AngleTo(offset);
        float speed = ChannelSpeed(angle, offset.Length(), mooring);
        float closingSpeed = Boat.VelocityXZ.Dot(offset.Normalized());
        float lever = mooring && closingSpeed > speed + BrakingTolerance
            ? BrakingLever : Mathf.Max(MinimumAheadLever, BoatDrive.ThrottleForSpeed(speed));
        return new(Mathf.Clamp(angle * FullRudderGain, -1f, 1f), -VoyagePatrol.LeverRate(Boat, lever));
    }

    private static float ChannelSpeed(float angle, float distance, bool mooring)
    {
        float speed = Mathf.Abs(angle) > Mathf.DegToRad(TurnThresholdDegrees) ? TurningSpeed : CruiseSpeed;
        if (mooring)
            speed = Mathf.Min(speed, Mathf.Clamp((distance - MooringRadius) * BerthSpeedPerMeter, MinimumBerthSpeed, MaximumBerthSpeed));
        return speed;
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
        await FinishBoatTransfer();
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
    private static Task ConfirmCamera(RouteCameraEvidence evidence, string label) =>
        evidence?.Checkpoint(label) ?? Task.CompletedTask;
}
