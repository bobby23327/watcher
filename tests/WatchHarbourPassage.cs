using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class WatchHarbourPassage : WatchStartupTest
{
    private const string Use = "patrol_interact";
    private const float WaypointRadius = 4.5f, AnchoringRadius = 2.3f, AnchoringSpeed = 0.65f;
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
            Require(Station.SetWeatherPreset(WeatherPreset.DeadCalm) == Error.Ok, "Cannot select calm passage conditions.");
            using var evidence = RouteCameraEvidence.Open(Game);
            await SailRoundTrip(ReadChannel(), evidence);
        }
        finally
        {
            VoyagePatrol.SetMovement(Vector2.Zero);
            await ClosePatrol();
        }
        Quit();
    }

    private async Task SailRoundTrip(Vector3[] channel, RouteCameraEvidence evidence)
    {
        await ConfirmCamera(evidence, "quay");
        await EnterHelmAndRaiseAnchor();
        await ConfirmCamera(evidence, "helm-departure");
        foreach (var point in channel.Skip(1)) await DriveTo(Xz(point), anchoring: false);
        Require(_crossings == 1, $"Outbound voyage crossed the bridge span {_crossings} times.");
        await ConfirmCamera(evidence, "open-channel");
        foreach (var point in channel.Reverse().Skip(1)) await DriveTo(Xz(point), anchoring: point == channel[0]);
        Require(_crossings == 2, $"Return voyage missed the bridge span. Crossings: {_crossings}.");
        await AnchorAndLeaveHelm();
        await ConfirmCamera(evidence, "deck-return");
        GD.Print($"F5 WATCH sailed the harbour channel twice in {(float)_ticks / Engine.PhysicsTicksPerSecond:F2}s; " +
            $"bridge crossings {_crossings}, launch anchored at {Boat.AnchorXZ}.");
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

    private async Task EnterHelmAndRaiseAnchor()
    {
        Require(Boat.Mooring == BoatMooring.Anchored && !Player.Piloting,
            "Fresh patrol should begin ashore with the anchor lowered.");
        VoyagePatrol.PlaceAtHelmApproach(Game);
        await Tap(Use);
        await FinishBoatTransfer();
        Require(Player.Piloting, "E from deck failed to engage the helm.");
        Boat.SetAnchor(false);
    }

    private async Task DriveTo(Vector2 target, bool anchoring)
    {
        float arrival = anchoring ? AnchoringRadius : WaypointRadius;
        int start = _ticks;
        while (true)
        {
            if (_ticks - start > MaximumLegSeconds * Engine.PhysicsTicksPerSecond)
                throw new TimeoutException($"Boat stalled at {Boat.GlobalPosition}, target {target}, yaw {Boat.RotationDegrees.Y:F1}.");
            var delta = target - Xz(Boat.GlobalPosition);
            bool inRange = delta.Length() <= arrival;
            if (inRange && (!anchoring || Boat.VelocityXZ.Length() <= AnchoringSpeed)) break;
            VoyagePatrol.SetMovement(ChannelControl(delta, anchoring, inRange));
            await Step();
        }
        GD.Print($"Channel reached {target}, boat {Boat.GlobalPosition}, speed {Boat.VelocityXZ.Length():F2}m/s, tick {_ticks}.");
    }

    private Vector2 ChannelControl(Vector2 offset, bool anchoring, bool inRange)
    {
        if (inRange) return new(0f, -VoyagePatrol.LeverRate(Boat, BrakingLever));
        float angle = Xz(-Boat.GlobalBasis.Z).AngleTo(offset);
        float speed = ChannelSpeed(angle, offset.Length(), anchoring);
        float closingSpeed = Boat.VelocityXZ.Dot(offset.Normalized());
        float lever = anchoring && closingSpeed > speed + BrakingTolerance
            ? BrakingLever : Mathf.Max(MinimumAheadLever, BoatDrive.ThrottleForSpeed(speed));
        return new(Mathf.Clamp(angle * FullRudderGain, -1f, 1f), -VoyagePatrol.LeverRate(Boat, lever));
    }

    private static float ChannelSpeed(float angle, float distance, bool anchoring)
    {
        float speed = Mathf.Abs(angle) > Mathf.DegToRad(TurnThresholdDegrees) ? TurningSpeed : CruiseSpeed;
        if (anchoring)
            speed = Mathf.Min(speed, Mathf.Clamp((distance - AnchoringRadius) * BerthSpeedPerMeter, MinimumBerthSpeed, MaximumBerthSpeed));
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

    private async Task AnchorAndLeaveHelm()
    {
        VoyagePatrol.SetMovement(Vector2.Zero);
        VoyagePatrol.LowerAnchorInPlace(Boat);
        await Tap(Use);
        await FinishBoatTransfer();
        Require(!Player.Piloting && FootContacts.TryFloor(Player, out var floor) && floor.Collider == Boat,
            $"Returning E missed the deck of the anchored launch, player {Player.GlobalPosition}.");
    }

    private static Vector2 Xz(Vector3 point) => new(point.X, point.Z);
    private static Task ConfirmCamera(RouteCameraEvidence evidence, string label) =>
        evidence?.Checkpoint(label) ?? Task.CompletedTask;
}
