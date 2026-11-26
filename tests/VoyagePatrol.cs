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
    private const float WheelLockDegrees = 108f;
    private const int WheelSettleTicks = 45;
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
            await CheckCoastingHelm();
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
        float Angle() => WheelDegrees(center, wheel.Basis);
        Input.ActionPress(Starboard);
        await CheckWheelEasing(Angle);
        Require(Mathf.IsEqualApprox(Angle(), WheelLockDegrees), "Starboard helm did not reach its lock.");
        Input.ActionRelease(Starboard);
        Input.ActionPress(Port);
        await Ticks(WheelSettleTicks);
        Require(Mathf.IsEqualApprox(Angle(), -WheelLockDegrees), "Port helm did not reach its opposite lock.");
        Input.ActionRelease(Port);
        await CheckWheelEasing(() => Angle() + WheelLockDegrees);
        Require(wheel.Basis.IsEqualApprox(center), "The steering wheel did not center on release.");
        await CheckWheelReversal(Angle);
    }

    private async Task CheckWheelEasing(Func<float> angle)
    {
        const int SampleTicks = 2;
        await Ticks(SampleTicks);
        float start = angle();
        await Ticks(SampleTicks);
        float middleTravel = angle() - start;
        await Ticks(12);
        float nearTarget = angle();
        await Ticks(SampleTicks);
        float finalTravel = angle() - nearTarget;
        Require(start > 0f && middleTravel > start && finalTravel > 0f && finalTravel < middleTravel,
            $"Wheel should gather speed and ease to rest. Equal-interval travel: {start:F2}, {middleTravel:F2}, {finalTravel:F2} degrees.");
        await Ticks(24);
    }

    private async Task CheckWheelReversal(Func<float> angle)
    {
        Input.ActionPress(Starboard);
        await Ticks(2);
        float turning = angle();
        Input.ActionRelease(Starboard);
        Input.ActionPress(Port, 0.7f);
        float target = WheelLockDegrees * PatrolControls.ReadAxes().X;
        await Ticks(1);
        Require(angle() > turning, "Reversing in motion should first brake the moving wheel.");
        await Ticks(WheelSettleTicks);
        Require(target is < 0f and > -WheelLockDegrees && Mathf.Abs(angle() - target) < 0.1f,
            "Partial helm input should settle at its requested angle.");
        Input.ActionRelease(Port);
        await Ticks(WheelSettleTicks);
    }

    private static float WheelDegrees(Basis center, Basis current)
    {
        var index = center.Inverse() * current * Vector3.Up;
        return Mathf.RadToDeg(Mathf.Atan2(index.X, index.Y));
    }

    private async Task DriveAcrossOrigin()
    {
        MoveBoatAtGlobal(OpenWaterPathX, 1018f, Mathf.Pi);
        float before = (float)Voyage.GlobalPlayerPosition.Z;
        Input.ActionPress(Forward);
        const int CrossingTimeoutTicks = 400;
        ulong deadline = Engine.GetPhysicsFrames() + CrossingTimeoutTicks;
        do
        {
            await CheckNextSeatedFrame();
            Require(Engine.GetPhysicsFrames() < deadline, "Driving did not cross the world origin threshold.");
        } while (Voyage.Origin.Y < 1024f);
        Input.ActionRelease(Forward);
        var after = Voyage.GlobalPlayerPosition;
        Require(after.Z > before && after.Z < before + 16d, "Rebasing snapped the global position.");
        Voyage.Boat.Halt();
    }

    private async Task CheckCoastingHelm()
    {
        const int AccelerationTicks = 100;
        MoveBoatAtGlobal(OpenWaterPathX, 850f, Mathf.Pi);
        Input.ActionPress(Forward);
        await Ticks(AccelerationTicks);
        Input.ActionRelease(Forward);
        await SampleSeatedFrames();
        var start = Voyage.Boat.GlobalPosition;
        TogglePatrolMenu();
        Require(_game.GetNode<CanvasLayer>("PatrolBreak").Visible, "The coasting check needs an open patrol menu.");
        await SampleSeatedFrames();
        Require(Voyage.Boat.GlobalPosition.DistanceTo(start) > 0.3f, "The coasting check needs a moving hull.");
        TogglePatrolMenu();
        await SampleSeatedFrames();
        Root.EmitSignal(Window.SignalName.FocusExited);
        await SampleSeatedFrames();
        Root.EmitSignal(Window.SignalName.FocusEntered);
        await SampleSeatedFrames();
    }

    private void TogglePatrolMenu()
    {
        Root.PushInput(new InputEventKey { PhysicalKeycode = Key.Escape, Pressed = true });
        Root.PushInput(new InputEventKey { PhysicalKeycode = Key.Escape, Pressed = false });
    }

    private async Task SampleSeatedFrames()
    {
        const int SamplePhysicsTicks = 18;
        ulong finish = Engine.GetPhysicsFrames() + SamplePhysicsTicks;
        do await CheckNextSeatedFrame();
        while (Engine.GetPhysicsFrames() < finish);
    }

    private async Task CheckNextSeatedFrame()
    {
        const float EyeHeight = 1.10f;
        const float MaxTrackingError = 0.015f;
        await ToSignal(CreateTimer(0), SceneTreeTimer.SignalName.Timeout);
        var seat = Voyage.Boat.Seat;
        var pose = seat.GetParentNode3D().GetGlobalTransformInterpolated() * seat.Transform;
        var eyes = Vector3.Up * EyeHeight;
        float eyeError = Player.Lens.GlobalPosition.DistanceTo(pose * eyes);
        float bodyError = Player.GlobalPosition.DistanceTo(seat.GlobalPosition);
        Require(bodyError < MaxTrackingError && eyeError < MaxTrackingError,
            $"Seated pilot detached from the hull. Body error {bodyError:F3}m, eye error {eyeError:F3}m.");
        float maxTickTravel = BoatDrive.CruiseMetersPerSecond / Engine.PhysicsTicksPerSecond + MaxTrackingError;
        Require(Player.Lens.GlobalPosition.DistanceTo(seat.ToGlobal(eyes)) <= maxTickTravel,
            "The seated camera fell more than a physics tick behind the moving hull.");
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
