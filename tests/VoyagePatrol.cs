using Godot;
using System;
using System.IO;
using System.Threading.Tasks;

public partial class VoyagePatrol : AsyncSceneTest
{
    private const string GameScene = "res://game/main.tscn";
    private const string Use = "patrol_interact";
    private const string Tie = "voyage_tie";
    private const string Forward = "survey_forward";
    private const string Port = "survey_left";
    private const string Starboard = "survey_right";
    private const float SpawnClearance = 0.10f;
    private const float OpenWaterPathX = 21f;
    private const float ArrivalTolerance = 0.7f;
    private const float SwimPlacementDepth = 1.4f;
    private readonly string _savePath = $"user://voyage-test-{Guid.NewGuid():N}.json";
    private Main _game;
    private VoyageRuntime Voyage => _game.Voyage;
    private PatrolPlayer Player => _game.Player;

    protected override async Task RunTest()
    {
        try
        {
            await OpenPatrol();
            await BoardAtHome();
            await CheckIslandBearings();
            await DriveAcrossOrigin();
            await SwimAndReboard();
            await CheckSavedHelm();
            await CheckDestination();
            await CheckBoundary();
            GD.Print("Voyage patrol passed boarding, driving, rebasing, swimming, reboarding, resume, destination mooring, and world boundary.");
            Quit();
        }
        finally
        {
            Input.ActionRelease(Forward);
            Input.ActionRelease(Port);
            Input.ActionRelease(Starboard);
            if (GodotObject.IsInstanceValid(_game)) _game.QueueFree();
            string path = ProjectSettings.GlobalizePath(_savePath);
            File.Delete(path);
            File.Delete(path + ".bak");
        }
    }

    private async Task OpenPatrol()
    {
        _game = GD.Load<PackedScene>(GameScene).Instantiate<Main>();
        _game.VoyageSavePath = _savePath;
        Root.AddChild(_game);
        await Ticks(3);
    }

    private async Task BoardAtHome()
    {
        var berth = Voyage.Chart.HomeBerth;
        await WaitFor(() => CoastReady(berth), "Home berth did not load.");
        Player.PlaceVoyager(berth.Land + Vector3.Up * SpawnClearance, berth.Yaw, 0f, Vector3.Zero);
        await Ticks(3);
        await Tap(Use);
        Require(Player.GlobalPosition.DistanceTo(Voyage.Boat.DeckExit.GlobalPosition) < ArrivalTolerance, "Boarding missed the deck.");
        await Tap(Use);
        Require(Player.Piloting, "Second interaction should take the helm.");
        CheckHelmSightline();
        await CheckWheelTravel();
        await Tap(Tie);
        Require(Voyage.Boat.Mooring == BoatMooring.Free, "The home mooring did not release.");
        var initial = Voyage.GlobalPlayerPosition;
        Input.ActionPress(Forward);
        await Ticks(150);
        Input.ActionRelease(Forward);
        Require(Voyage.GlobalPlayerPosition.Z > initial.Z + 2.5d, "Engine throttle did not get the boat clear of its home mooring.");
    }

    private void CheckHelmSightline()
    {
        const float MaximumEyeToReceiverMeters = 0.70f;
        const float MinimumHorizonGap = 0.06f;
        var receiver = Voyage.Boat.BearingReceiver;
        var casing = receiver.GetNode<MeshInstance3D>("Housing/ReceiverCabinet");
        var face = casing.Mesh.GetAabb();
        var eye = Player.Lens;
        Require(eye.GlobalPosition.DistanceTo(receiver.GlobalPosition) < MaximumEyeToReceiverMeters,
            "The bearing receiver must remain within arm's reach.");
        var ahead = eye.GlobalPosition - Voyage.Boat.GlobalBasis.Z * 100f;
        float horizon = eye.UnprojectPosition(ahead).Y;
        for (int i = 0; i < 8; i++)
        {
            var corner = casing.ToGlobal(face.GetEndpoint(i));
            Require(eye.IsPositionInFrustum(corner) && eye.UnprojectPosition(corner).Y > horizon + Root.Size.Y * MinimumHorizonGap,
                "The receiver should be readable below the forward horizon.");
        }
        var wheel = Voyage.Boat.GetNode<MeshInstance3D>("Deck/Launch/SteeringWheel");
        Require(eye.IsPositionInFrustum(wheel.GlobalPosition), "The wheel hub is outside the seated pilot's view.");
    }

    private async Task CheckIslandBearings()
    {
        const float MidPassageZ = 850f;
        var receiver = Voyage.Boat.BearingReceiver;
        var pointer = receiver.GetNode<Node3D>("Housing/BearingPointer");
        Require(receiver.GetNode<Label3D>("Callsign").Text == "KITTIWAKE", "Departure should tune the destination island.");
        foreach (float yaw in new[] { -Mathf.Pi / 2f, Mathf.Pi / 2f })
        {
            MoveBoatAtGlobal(0f, MidPassageZ, yaw);
            await Ticks(5);
            Require(Mathf.Abs(Mathf.AngleDifference(yaw, pointer.Rotation.Z)) < Mathf.DegToRad(2),
                "The receiver did not distinguish port and starboard when crossing the island bearing.");
        }
    }

    private async Task CheckWheelTravel()
    {
        var wheel = Voyage.Boat.GetNode<MeshInstance3D>("Deck/Launch/SteeringWheel");
        var center = wheel.Basis;
        float ClockwiseAngle()
        {
            var index = center.Inverse() * wheel.Basis * Vector3.Up;
            return Mathf.RadToDeg(Mathf.Atan2(index.X, index.Y));
        }
        Input.ActionPress(Starboard);
        await Ticks(4);
        Require(ClockwiseAngle() is > 0f and < 70f, "Starboard helm should turn progressively clockwise.");
        await Ticks(30);
        Require(ClockwiseAngle() > 90f, "Starboard helm did not reach its lock.");
        Input.ActionRelease(Starboard);
        Input.ActionPress(Port);
        await Ticks(65);
        Require(ClockwiseAngle() < -90f, "Port helm did not turn counterclockwise through center.");
        Input.ActionRelease(Port);
        await Ticks(35);
        Require(wheel.Basis.IsEqualApprox(center), "The steering wheel did not center on release.");
    }

    private async Task DriveAcrossOrigin()
    {
        MoveBoatAtGlobal(OpenWaterPathX, 1018f, Mathf.Pi);
        float before = (float)Voyage.GlobalPlayerPosition.Z;
        Input.ActionPress(Forward);
        await WaitFor(() => Voyage.Origin.Y >= 1024f, "Driving did not cross the world origin threshold.");
        Input.ActionRelease(Forward);
        var after = Voyage.GlobalPlayerPosition;
        Require(after.Z > before && after.Z < before + 16d, "Rebasing snapped the global position.");
        Require(Player.GlobalPosition.DistanceTo(Voyage.Boat.Seat.GlobalPosition) < ArrivalTolerance, "Rebasing separated the pilot and boat.");
        Voyage.Boat.Halt();
    }

    private async Task SwimAndReboard()
    {
        await Tap(Use);
        Require(!Player.Piloting, "The player could not leave the helm in open water.");
        var ladder = Voyage.Boat.Ladder.GlobalPosition;
        float water = _game.Station.SeaHeightAt(new(ladder.X, ladder.Z));
        float side = Voyage.Boat.GlobalBasis.X.X;
        var inWater = new Vector3(ladder.X + side * 0.5f, water - SwimPlacementDepth, ladder.Z);
        Player.PlaceVoyager(inWater, Mathf.Pi, 0f, Vector3.Zero);
        await Ticks(2);
        Require(Player.CurrentMedium != SurveyWalker.Medium.Land, "Open-water swimmer was treated as walking.");
        await Tap(Use);
        Require(Player.GlobalPosition.DistanceTo(Voyage.Boat.DeckExit.GlobalPosition) < ArrivalTolerance, "Could not climb aboard from the water.");
        await Tap(Use);
        Require(Player.Piloting, "The pilot could not return to the helm.");
    }

    private async Task CheckSavedHelm()
    {
        var saved = Voyage.GlobalPlayerPosition;
        Require(Voyage.SaveNow(), "Could not save an open-water voyage.");
        _game.QueueFree();
        await ToSignal(_game, Node.SignalName.TreeExited);
        await OpenPatrol();
        await WaitFor(() => Player.Piloting, "The save did not restore the helm state.");
        var restored = Voyage.GlobalPlayerPosition;
        Require(new Vector2((float)(saved.X - restored.X), (float)(saved.Z - restored.Z)).Length() < ArrivalTolerance,
            "The open-water save lost the global position.");
    }

    private async Task CheckDestination()
    {
        var berth = Voyage.Chart.Berths[1];
        MoveBoatAtGlobal(berth.Boat.X, berth.Boat.Z - 3f, berth.Yaw);
        await WaitFor(() => CoastReady(berth), "Destination collision and facilities did not stream.");
        MoveBoatAtGlobal(berth.Boat.X, berth.Boat.Z, berth.Yaw);
        await Tap(Tie);
        Require(Voyage.Boat.Mooring == BoatMooring.Tied, "Destination mooring did not register.");
        Require(Voyage.Boat.BearingReceiver.GetNode<Label3D>("Callsign").Text == "WATCH",
            "Mooring at Kittiwake should tune the home island.");
        Voyage.RecoverToBerth();
        await WaitFor(() => !Player.Piloting, "Recovery did not restore the destination quay.");
        Require(Math.Abs(Voyage.GlobalPlayerPosition.Z - berth.Land.Z) < ArrivalTolerance, "Recovery returned to the wrong berth.");
    }

    private async Task CheckBoundary()
    {
        float end = Voyage.Chart.Bounds.End.X;
        MoveBoatAtGlobal(end - 5f, 78f, -Mathf.Pi * 0.5f);
        Input.ActionPress(Forward);
        await Ticks(225);
        Input.ActionRelease(Forward);
        Require(Voyage.GlobalPlayerPosition.X < end && Voyage.GlobalPlayerPosition.X > end - 7d, "The boat escaped the chart, or the barrier stopped it too early.");
        await Tap(Use);
        var position = Voyage.GlobalPlayerPosition;
        Player.PlaceVoyager(new Vector3(end - Voyage.Origin.X - 0.5f, -5f, (float)position.Z - Voyage.Origin.Y),
            -Mathf.Pi * 0.5f, 0f, Vector3.Zero);
        Input.ActionPress(Forward);
        await Ticks(140);
        Input.ActionRelease(Forward);
        Require(Voyage.GlobalPlayerPosition.X < end, "A diver crossed the energy wall.");
    }

    private void MoveBoatAtGlobal(float x, float z, float yaw)
    {
        var point = new Vector2(x, z) - Voyage.Origin;
        float y = _game.Station.SeaHeightAt(point);
        Voyage.Boat.Place(new(point.X, y, point.Y), yaw, Vector2.Zero, BoatMooring.Free, Vector2.Zero, 0f);
        Player.TakeHelm(Voyage.Boat.Seat, yaw, 0f);
    }

    private bool CoastReady(VoyageBerth berth) => Voyage.GetNode<VoyageStreaming>("Sectors")
        .RequiredReady(new(berth.Land.X, berth.Land.Z));

    private async Task Tap(string action)
    {
        Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = true });
        Input.FlushBufferedEvents();
        await Ticks(2);
        Input.ParseInputEvent(new InputEventAction { Action = action, Pressed = false });
        Input.FlushBufferedEvents();
        await Ticks(2);
    }

    private async Task Ticks(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(this, SignalName.PhysicsFrame);
    }

    private async Task WaitFor(Func<bool> condition, string error)
    {
        ulong started = Time.GetTicksMsec();
        while (!condition())
        {
            if (Time.GetTicksMsec() - started > 18000UL) throw new InvalidOperationException(error);
            await Ticks(1);
        }
    }

    private static void Require(bool condition, string error)
    {
        if (!condition) throw new InvalidOperationException(error);
    }
}
