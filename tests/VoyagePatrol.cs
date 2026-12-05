using Godot;
using System;
using System.IO;
using System.Threading.Tasks;

public partial class VoyagePatrol : AsyncSceneTest
{
    private const string GameScene = "res://game/main.tscn";
    private const string HomeLandingScene = "res://world/voyage/island/watch_berth.tscn";
    private const string Use = "patrol_interact";
    private const string Climb = "patrol_climb";
    private const string Tune = "voyage_beacon";
    private const string Forward = "survey_forward";
    private const string Port = "survey_left";
    private const string PadPort = "patrol_pad_left", PadStarboard = "patrol_pad_right";
    private const string PadForward = "patrol_pad_forward", PadReverse = "patrol_pad_back";
    private const string Starboard = "survey_right";
    private const string Surface = "survey_rise";
    private const float OpenWaterPathX = 21f;
    private const float ArrivalTolerance = 0.7f;
    private const float BelowEyeClearance = 0.18f;
    private const float ClimbLandingTolerance = 0.35f;
    private const float LegacyAnchorRadius = 14f;
    private const float LegacyAnchorSpeed = 0.75f;
    private const float AimSouthOfLegacyApproach = 1.25f;
    private const int InputDispatchTicks = 2;
    private const int ClimbBudgetSeconds = 8;
    private const int LegacyApproachSeconds = 30;
    private const float WheelLockDegrees = 108f;
    private const int WheelLockTicks = 160;
    private static readonly Vector3 SeatedEyes = Vector3.Up * 1.10f;
    private readonly string _savePath = $"user://voyage-test-{Guid.NewGuid():N}.json";
    private Main _game;
    private VoyageRuntime Voyage => _game.Voyage;
    private PatrolPlayer Player => _game.Player;

    protected override async Task RunTest()
    {
        var homeLanding = GD.Load<PackedScene>(HomeLandingScene)
            ?? throw new InvalidOperationException($"Cannot load the home landing fixture {HomeLandingScene}.");
        try
        {
            await OpenPatrol();
            await CheckSailingRoute();
            GD.Print("Voyage patrol passed driving, rebasing, swim boarding, receiver tuning, anchored arrivals, WATCH recovery, resume, and world boundary.");
            Quit();
        }
        finally
        {
            Input.ActionRelease(Forward);
            Input.ActionRelease(Port);
            Input.ActionRelease(Starboard);
            SetMovement(Vector2.Zero);
            if (GodotObject.IsInstanceValid(_game)) _game.QueueFree();
            string path = ProjectSettings.GlobalizePath(_savePath);
            File.Delete(path);
            File.Delete(path + ".bak");
            GC.KeepAlive(homeLanding);
        }
    }

    private async Task CheckSailingRoute()
    {
        await DepartHome();
        await CheckIslandBearings();
        await CheckCoastingHelm();
        await SwimAndReboard();
        await CheckSavedHelm();
        await CheckDestination();
        await CheckLegacyBerth();
        await DepartLegacy();
        await CheckBoundary();
    }

    private async Task OpenPatrol()
    {
        _game = GD.Load<PackedScene>(GameScene).Instantiate<Main>();
        _game.SuspendOnFocusLoss = false;
        _game.VoyageSavePath = _savePath;
        Root.AddChild(_game);
        await Ticks(3);
    }

    private async Task DepartHome()
    {
        var berth = Voyage.Chart.HomeBerth;
        await WaitFor(() => CoastReady(berth), "Home berth did not load.");
        CheckBerthHullClearance(berth);
        Require(Voyage.Boat.Mooring == BoatMooring.Anchored, "The WATCH opening must start with the anchor lowered.");
        PlaceAtHelmApproach(_game);
        await Ticks(InputDispatchTicks);
        Require(!Voyage.Boat.ContinuousCd, "The rising deck must carry the walking player.");
        await EnterHelm();
        Require(Voyage.Boat.ContinuousCd, "Taking the helm must restore continuous hull collision detection.");
        CheckHelmSightline();
        await CheckWheelTravel();
        Voyage.Boat.SetAnchor(false);
        await CruiseFromHome();
    }

    private async Task EnterHelm()
    {
        await Tap(Use);
        await WaitFor(() => Player.Piloting && !Player.PresentingBoatTransfer, "Helm entry did not settle.");
    }

    private async Task CruiseFromHome()
    {
        using var probe = new HelmRenderProbe();
        var lens = Player.Lens;
        var original = lens.Compositor;
        var effects = original.CompositorEffects.Duplicate();
        effects.Add(probe);
        using var measured = new Compositor { CompositorEffects = effects };
        bool rendering = RenderingServer.GetRenderingDevice() != null;
        if (rendering) lens.Compositor = measured;
        SetThrottleKey(true);
        try
        {
            await DrivePastOrigin(rendering ? probe : null);
        }
        finally
        {
            SetThrottleKey(false);
            if (rendering) lens.Compositor = original;
        }
        if (rendering) GD.Print($"Maximum rendered helm eye error {probe.MaximumError * 1000f:F2}mm.");
    }

    private async Task DrivePastOrigin(HelmRenderProbe probe)
    {
        const float PassageMeters = 1150f;
        const int PassageTimeoutSeconds = 260;
        const float MaxFrameTravelMeters = 1.5f;
        var seat = Voyage.Boat.Seat;
        Vector2 direction = BoatDrive.Forward(Voyage.Chart.HomeBerth.Yaw);
        double start = AlongDeparture(direction);
        double last = start;
        ulong deadline = Engine.GetPhysicsFrames() + (ulong)(PassageTimeoutSeconds * Engine.PhysicsTicksPerSecond);
        do
        {
            await CheckCruiseFrame(seat, probe);
            double current = AlongDeparture(direction);
            Require(Math.Abs(current - last) < MaxFrameTravelMeters, "The chart position jumped during the held-W passage.");
            last = current;
            Require(Engine.GetPhysicsFrames() < deadline, "Holding W did not complete the passage.");
        } while (last < start + PassageMeters);
        Require(Voyage.Origin != Vector2.Zero, "The passage did not cross the floating origin.");
        GD.Print($"Held W continuously for {last - start:F1}m from the home berth.");
    }

    private double AlongDeparture(Vector2 direction)
    {
        var point = Voyage.GlobalPlayerPosition;
        return point.X * direction.X + point.Z * direction.Y;
    }

    private static void SetThrottleKey(bool down)
    {
        Input.ParseInputEvent(new InputEventKey { PhysicalKeycode = Key.W, Pressed = down });
        Input.FlushBufferedEvents();
    }

    private async Task CheckCruiseFrame(Marker3D seat, HelmRenderProbe probe)
    {
        if (probe != null) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        else await ToSignal(CreateTimer(0), SceneTreeTimer.SignalName.Timeout);
        Require(Player.Piloting && Input.IsActionPressed(Forward) && Root.GetCamera3D() == Player.Lens,
            "The normal W cruise lost the active helm or throttle.");
        Require(Player.GlobalPosition.DistanceTo(seat.GlobalPosition) < 0.002f, "The pilot moved off the seat while holding W.");
        if (probe != null)
            probe.CheckEye(seat.GetParentNode3D().GetGlobalTransformInterpolated() * (seat.Transform * SeatedEyes));
    }

    private void CheckHelmSightline()
    {
        const float HelmEyeAboveWaterlineMeters = 1.98f;
        const float EyeHeightToleranceMeters = 0.015f;
        const float MaximumEyeToReceiverMeters = 0.70f;
        const float MinimumHorizonGap = 0.06f;
        var receiver = Voyage.Boat.BearingReceiver;
        var casing = receiver.GetNode<MeshInstance3D>("Housing/ReceiverCabinet");
        var face = casing.Mesh.GetAabb();
        var eye = Player.Lens;
        float eyeHeight = Voyage.Boat.ToLocal(eye.GlobalPosition).Y;
        Require(Mathf.Abs(eyeHeight - HelmEyeAboveWaterlineMeters) < EyeHeightToleranceMeters,
            $"The pilot's eye should be {HelmEyeAboveWaterlineMeters:F2}m above the launch waterline, got {eyeHeight:F3}m.");
        CheckForwardWindowClearance(eye.GlobalPosition);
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

    private void CheckForwardWindowClearance(Vector3 eye)
    {
        const float MinimumSillClearanceMeters = 0.08f;
        const float NearWaterDepressionDegrees = 17f;
        var boat = Voyage.Boat;
        var pane = boat.GetNode<BoatWindscreen>("Deck/Windshield");
        var fromWorld = pane.GlobalTransform.AffineInverse();
        var localEye = fromWorld * eye;
        var towardWater = Vector3.Forward.Rotated(Vector3.Right, -Mathf.DegToRad(NearWaterDepressionDegrees));
        var ray = fromWorld.Basis * (boat.GlobalBasis * towardWater);
        Require(localEye.Z > 0f && ray.Z < 0f, "The forward sightline must approach the windscreen from inside the cabin.");
        var hit = localEye - ray * (localEye.Z / ray.Z);
        var halfPane = BoatWindscreen.PaneSize * 0.5f;
        Require(Mathf.Abs(hit.X) < halfPane.X && hit.Y < halfPane.Y && hit.Y + halfPane.Y >= MinimumSillClearanceMeters,
            "The seated pilot's near-water sightline should clear the lower window frame.");
    }

    private async Task CheckIslandBearings()
    {
        const float MidPassageZ = 850f;
        var receiver = Voyage.Boat.BearingReceiver;
        var pointer = receiver.GetNode<Node3D>("Housing/BearingPointer");
        Require(Callsign == "KITTIWAKE", "Departure should tune the destination island.");
        foreach (float yaw in new[] { -Mathf.Pi / 2f, Mathf.Pi / 2f })
        {
            MoveBoatAtGlobal(0f, MidPassageZ, yaw);
            await Ticks(5);
            Require(Mathf.Abs(Mathf.AngleDifference(yaw, pointer.Rotation.Z)) < Mathf.DegToRad(2),
                "The receiver did not distinguish port and starboard when crossing the island bearing.");
        }
        await TuneBearing(Voyage.Chart.Coasts[2], pointer);
        await TuneBearing(Voyage.Chart.Coasts[3], pointer);
        await TuneBearing(Voyage.Chart.Coasts[4], pointer);
        await TuneBearing(Voyage.Chart.Coasts[5], pointer);
        await TuneBearing(Voyage.Chart.Coasts[0], pointer);
        await TuneBearing(Voyage.Chart.Coasts[1], pointer);
    }

    private string Callsign => Voyage.Boat.BearingReceiver.GetNode<Label3D>("Callsign").Text;

    private async Task TuneBearing(VoyageCoastDefinition coast, Node3D pointer)
    {
        const float BearingToleranceDegrees = 2f;
        await Tap(Tune);
        Require(Callsign == coast.BeaconCallsign, $"Receiver should tune {coast.BeaconCallsign}, got {Callsign}.");
        float bearing = BoatDrive.Forward(Voyage.Boat.GlobalRotation.Y).AngleTo(coast.Center - BoatChartPoint());
        Require(Mathf.Abs(Mathf.AngleDifference(-bearing, pointer.Rotation.Z)) < Mathf.DegToRad(BearingToleranceDegrees),
            $"The {Callsign} receiver bearing did not point to its charted island.");
    }

    private async Task CheckWheelTravel()
    {
        var boat = Voyage.Boat;
        var wheel = boat.GetNode<MeshInstance3D>("Deck/Launch/SteeringWheel");
        var center = wheel.Basis * new Basis(Vector3.Forward, -Mathf.DegToRad(boat.Telemetry.WheelVisualDeg));
        Input.ActionPress(Starboard);
        await CheckWheelEasing();
        await Ticks(WheelLockTicks);
        Require(boat.WheelPosition == 1f && boat.Telemetry.RudderAngle >= .90f, "Starboard helm did not achieve full travel.");
        CheckWheelMesh(wheel, center);
        Input.ActionRelease(Starboard);
        Input.ActionPress(Port);
        await Ticks(WheelLockTicks);
        Require(boat.WheelPosition == -1f && boat.Telemetry.RudderAngle <= -.90f, "Port helm did not achieve full travel.");
        CheckWheelMesh(wheel, center);
        Input.ActionRelease(Port);
        await Ticks(45);
        Require(boat.WheelPosition == -1f, "A stationary wheel must retain the release angle.");
        await CheckWheelReversal();
        await CenterWheelForDeparture();
    }

    private async Task CheckWheelEasing()
    {
        float initial = Voyage.Boat.WheelPosition;
        await Ticks(2);
        float start = Voyage.Boat.WheelPosition - initial;
        await Ticks(2);
        float next = Voyage.Boat.WheelPosition - initial - start;
        Require(start > 0f && next > start, "A held helm must respond immediately and gather speed through inertia.");
    }

    private void CheckWheelMesh(MeshInstance3D wheel, Basis center)
    {
        float visual = WheelDegrees(center, wheel.Basis);
        Require(Mathf.Abs(visual - Voyage.Boat.WheelPosition * WheelLockDegrees) <= 4.01f,
            "Wheel mesh must reflect the 108-degree lock within the visual jitter budget.");
    }

    private async Task CheckWheelReversal()
    {
        Input.ActionPress(Starboard);
        await Ticks(12);
        float turning = Voyage.Boat.WheelPosition;
        Input.ActionRelease(Starboard);
        Input.ActionPress(PadPort, 0.7f);
        float partial = Player.ReadControlAxes().X;
        await Ticks(1);
        Require(Voyage.Boat.WheelPosition > turning, "Reversing in motion should first brake the moving wheel.");
        float angleAfterBrake = Voyage.Boat.WheelPosition;
        await Ticks(75);
        Require(partial is < 0f and > -1f && Voyage.Boat.WheelPosition < angleAfterBrake,
            "Partial helm input must supply an opposing steering effort.");
        Input.ActionRelease(PadPort);
    }

    private async Task CenterWheelForDeparture()
    {
        Require(Player.HandleHelmUse(KeeperHand.Left, true), "Could not take the wheel to align for departure.");
        const float MouseSteeringGain = 1.30f;
        Player.DragHelm(new(-Voyage.Boat.WheelPosition / MouseSteeringGain, 0f));
        await Ticks(WheelLockTicks);
        Player.HandleHelmUse(KeeperHand.Left, false);
        Require(Mathf.Abs(Voyage.Boat.WheelPosition) < .03f && Mathf.Abs(Voyage.Boat.Telemetry.RudderAngle) < .05f,
            "Returning the mouse target to center must align the wheel for departure.");
    }

    private static float WheelDegrees(Basis center, Basis current)
    {
        var index = center.Inverse() * current * Vector3.Up;
        return Mathf.RadToDeg(Mathf.Atan2(index.X, index.Y));
    }

    private async Task CheckCoastingHelm()
    {
        const int AccelerationTicks = 100;
        MoveBoatAtGlobal(OpenWaterPathX, 850f, Mathf.Pi);
        Input.ActionPress(Forward);
        await Ticks(AccelerationTicks);
        Input.ActionRelease(Forward);
        float demand = Voyage.Boat.LeverDemand;
        await SampleSeatedFrames();
        var visibleEye = Player.Lens.GetGlobalTransformInterpolated().Origin;
        TogglePatrolMenu();
        var start = Voyage.Boat.GlobalTransform;
        Require(Paused, "The patrol menu must pause a coasting hull before capturing the backdrop.");
        var pauseMenu = _game.GetNode<CanvasLayer>("PatrolBreak");
        await WaitFor(() => pauseMenu.Visible, "The patrol menu did not appear after capturing the backdrop.");
        await SampleSeatedFrames(visibleEye);
        Require(Voyage.Boat.GlobalTransform.IsEqualApprox(start), "The coasting hull moved in the pause menu.");
        TogglePatrolMenu();
        await SampleSeatedFrames();
        Require(!Paused && Voyage.Boat.GlobalPosition.DistanceTo(start.Origin) > 0.3f, "Resuming must release a coasting hull.");
        Require(demand > .5f && Mathf.IsEqualApprox(Voyage.Boat.LeverDemand, demand), "Pause lost the cruising lever position.");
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

    private async Task SampleSeatedFrames(Vector3? frozenEye = null)
    {
        const int SamplePhysicsTicks = 18;
        ulong finish = Engine.GetPhysicsFrames() + SamplePhysicsTicks;
        do await CheckNextSeatedFrame(frozenEye);
        while (Engine.GetPhysicsFrames() < finish);
    }

    private async Task CheckNextSeatedFrame(Vector3? frozenEye)
    {
        const float MaxTrackingError = 0.015f;
        await ToSignal(CreateTimer(0), SceneTreeTimer.SignalName.Timeout);
        var seat = Voyage.Boat.Seat;
        Require(Player.GetParent() == seat && Player.Lens.GetParentNode3D() == Player, "The pilot and view must be mounted in the seat slot.");
        // The pause backdrop latches the last interpolated view while the hull freezes at its physics pose.
        float eyeError = Player.Lens.GlobalPosition.DistanceTo(frozenEye ?? seat.ToGlobal(SeatedEyes));
        float bodyError = Player.GlobalPosition.DistanceTo(seat.GlobalPosition);
        Require(bodyError < MaxTrackingError && eyeError < MaxTrackingError,
            $"Seated pilot detached from the hull. Body error {bodyError:F3}m, eye error {eyeError:F3}m.");
    }

    private async Task SwimAndReboard()
    {
        LowerAnchorInPlace(Voyage.Boat);
        Voyage.Boat.Halt();
        await LeaveHelm();
        Require(Player.GetParent() == _game && Player.Lens.TopLevel, "Leaving the slot must restore the on-foot hierarchy.");
        var ladder = Voyage.Boat.GetNode<PatrolLadder>("Deck/StarboardClimbLadder");
        PlaceBesideLadder(_game, ladder, SurveyWalker.EyeHeight + BelowEyeClearance);
        await Ticks(InputDispatchTicks);
        Require(Player.CurrentMedium == SurveyWalker.Medium.Diving, "The open-water fixture must begin underwater.");
        await SurfaceNearLadder(ladder);
        await ClimbAboard(this, _game, ladder);
        PlaceAtHelmApproach(_game);
        await Ticks(InputDispatchTicks);
        await EnterHelm();
        Voyage.Boat.SetAnchor(false);
    }

    private async Task LeaveHelm()
    {
        await Tap(Use);
        await WaitFor(() => !Player.Piloting && !Player.PresentingBoatTransfer, "Helm exit did not settle on deck.");
    }

    internal static void PlaceBesideLadder(Main game, PatrolLadder ladder, float depth)
    {
        var feet = ladder.LandingFeet(PatrolLadder.End.Bottom);
        feet.Y = game.Station.SeaHeightAt(new(feet.X, feet.Z)) - depth;
        var outward = ladder.GlobalBasis.Z;
        game.Player.PlaceVoyager(feet, Mathf.Atan2(outward.X, outward.Z), 0f, Vector3.Zero);
    }

    internal static void PlaceAtHelmApproach(Main game)
    {
        var boat = game.Voyage.Boat;
        var deck = boat.DeckExit.GlobalPosition;
        var aim = (boat.Seat.GlobalPosition - deck - Vector3.Up * SurveyWalker.EyeHeight).Normalized();
        game.Player.PlaceVoyager(deck, Mathf.Atan2(-aim.X, -aim.Z), Mathf.Asin(aim.Y), Vector3.Zero);
    }

    internal static async Task ClimbAboard(SceneTree tree, Main game, PatrolLadder ladder)
    {
        var player = game.Player;
        Require(player.CurrentMedium != SurveyWalker.Medium.Land, "The climb must begin in the water.");
        Input.ActionPress(Climb);
        try
        {
            for (int i = 0; i < InputDispatchTicks; i++) await tree.ToSignal(tree, SignalName.PhysicsFrame);
        }
        finally { Input.ActionRelease(Climb); }
        Require(player.IsClimbing, $"Could not engage {ladder.Name} from {player.GlobalPosition}.");
        Input.ActionPress(Forward);
        try
        {
            ulong deadline = Engine.GetPhysicsFrames() + (ulong)(ClimbBudgetSeconds * Engine.PhysicsTicksPerSecond);
            while (player.IsClimbing && Engine.GetPhysicsFrames() < deadline)
                await tree.ToSignal(tree, SignalName.PhysicsFrame);
        }
        finally { Input.ActionRelease(Forward); }
        var landing = ladder.LandingFeet(PatrolLadder.End.Top);
        Require(!player.IsClimbing && player.GlobalPosition.DistanceTo(landing) <= ClimbLandingTolerance,
            $"The climb on {ladder.Name} ended at {player.GlobalPosition}, expected deck landing {landing}.");
    }

    private async Task SurfaceNearLadder(PatrolLadder ladder)
    {
        const float EntryAlignmentMeters = 0.5f;
        const float SwimCorrectionPerMeter = 0.6f;
        const int SwimCorrectionTicks = 4;
        const int SurfaceBudgetSeconds = 6;
        ulong deadline = Engine.GetPhysicsFrames() + (ulong)(SurfaceBudgetSeconds * Engine.PhysicsTicksPerSecond);
        Input.ActionPress(Surface);
        try
        {
            while (Engine.GetPhysicsFrames() < deadline)
            {
                var offset = ladder.LandingFeet(PatrolLadder.End.Bottom) - Player.GlobalPosition;
                var local = Player.GlobalBasis.Inverse() * (offset with { Y = 0f });
                if (Player.CurrentMedium == SurveyWalker.Medium.Surface && local.Length() <= EntryAlignmentMeters) return;
                SetMovement(new Vector2(local.X, local.Z) * SwimCorrectionPerMeter);
                await Ticks(SwimCorrectionTicks);
            }
            throw new TimeoutException($"Could not surface near {ladder.Name} from {Player.GlobalPosition}. "
                + $"Water depth {Player.WaterDepth:F2}m, medium {Player.CurrentMedium}.");
        }
        finally
        {
            Input.ActionRelease(Surface);
            SetMovement(Vector2.Zero);
        }
    }

    private async Task CheckSavedHelm()
    {
        await WaitFor(() => !Voyage.IsSavePending, "The reboarding transfer did not settle before saving.");
        var saved = Voyage.GlobalPlayerPosition;
        var clock = _game.Station.Clock;
        var storage = new VoyageStorage(_savePath);
        using var hold = clock.BeginStoryTimeHold(TimeOnly.MinValue);
        Require(Voyage.SaveNow(), "Could not save an open-water voyage.");
        await ReopenSavedVoyage();
        await WaitFor(() => Player.Piloting, "The save did not restore the helm state.");
        Require(!hold.IsActive && _game.Station.Clock.DaylightMode == DaylightMode.FollowingStory &&
            storage.Load().Snapshot.Environment.StoryTime == null, "The save restored an unfinished story hold.");
        var restored = Voyage.GlobalPlayerPosition;
        Require(new Vector2((float)(saved.X - restored.X), (float)(saved.Z - restored.Z)).Length() < ArrivalTolerance,
            "The open-water save lost the global position.");
        await CheckSavedStoryTime(storage);
    }

    private async Task CheckSavedStoryTime(VoyageStorage storage)
    {
        var clock = _game.Station.Clock;
        clock.SetHour(12);
        using (var finished = clock.BeginStoryTimeHold(TimeOnly.MinValue)) finished.Complete();
        using var unfinished = clock.BeginStoryTimeHold(new TimeOnly(3, 0));
        Require(Voyage.SaveNow(), "Could not save the running story continuation.");
        var saved = storage.Load().Snapshot.Environment;
        Require(saved.StoryTime == new VoyageStoryTimeState(0, clock.SynodicPhaseRadians) && saved.MinuteOfDay == 720,
            "The save lost the committed story time or wrote an active hold.");
        await ReopenSavedVoyage();
        await WaitFor(() => Player.Piloting, "The story continuation voyage did not restore.");
        clock = _game.Station.Clock;
        Require(clock.DaylightMode == DaylightMode.FollowingStory &&
            Math.Abs(clock.Hour - clock.StoryTime.Hour - 12) < 1e-8,
            "Restored story time did not keep its separation from the simulation.");
    }

    private async Task ReopenSavedVoyage()
    {
        _game.QueueFree();
        await ToSignal(_game, Node.SignalName.TreeExited);
        await OpenPatrol();
    }

    private async Task CheckDestination()
    {
        const float OffshoreOffsetMeters = 3f;
        var berth = Voyage.Chart.Berths[1];
        MoveBoatAtGlobal(berth.Boat.X, berth.Boat.Z - OffshoreOffsetMeters, berth.Yaw);
        await WaitFor(() => CoastReady(berth), "Destination collision and facilities did not stream.");
        CheckBerthHullClearance(berth);
        string tuned = Callsign;
        LowerAnchorInPlace(Voyage.Boat);
        await Ticks(InputDispatchTicks);
        Require(Callsign == tuned, "Anchoring off Kittiwake changed the selected bearing.");

        var home = Voyage.Chart.HomeBerth;
        Voyage.RecoverToBerth();
        await WaitFor(() => !Voyage.IsPlacing && IsAtQuay(home), "Recovery did not restore the WATCH quay.");
        var start = VoyageOpeningPlan.LaunchWaterPosition(home);
        Require(Voyage.Boat.Mooring == BoatMooring.Anchored &&
            BoatChartPoint().DistanceTo(new(start.X, start.Z)) < ArrivalTolerance,
            "Recovery did not place the anchored launch at the WATCH opening.");
    }

    private async Task CheckLegacyBerth()
    {
        var berth = Voyage.Chart.Berths[2];
        Require(berth.Id == "legacy_watch", "The historic twin-island berth is missing.");
        await CruiseToLegacyBerth(berth);
        CheckBerthHullClearance(berth);
        LowerAnchorInPlace(Voyage.Boat);
        var anchoredAt = BoatChartPoint();
        Require(Voyage.SaveNow(), "Could not save the launch at anchor off LEGACY.");
        await ReopenSavedVoyage();
        await WaitFor(() => !Voyage.IsPlacing && Player.Piloting && CoastReady(berth),
            "The save did not restore the helm and shore collision at LEGACY.");
        Require(Voyage.Boat.Mooring == BoatMooring.Anchored && BoatChartPoint().DistanceTo(anchoredAt) < ArrivalTolerance,
            "The saved launch lost its actual anchor location off LEGACY.");
    }

    private async Task CruiseToLegacyBerth(VoyageBerth berth)
    {
        const float ApproachLength = 24f;
        const float InitialHeadingErrorDegrees = 12f;
        Require(_game.Station.SetWeatherPreset(WeatherPreset.DeadCalm) == Error.Ok, "Could not stage the legacy steering check.");
        MoveBoatAtGlobal(berth.Boat.X, berth.Boat.Z + ApproachLength, Mathf.DegToRad(InitialHeadingErrorDegrees));
        await WaitFor(() => CoastReady(berth), "The translated legacy terrain and facilities did not stream.");
        try
        {
            await WaitForLegacyHelm();
            await PilotLegacyApproach(new(berth.Boat.X, berth.Boat.Z));
        }
        finally
        {
            SetMovement(Vector2.Zero);
        }
    }

    private async Task WaitForLegacyHelm()
    {
        SetMovement(Vector2.Zero);
        await WaitFor(() => Voyage.AllowsHandInput, "The legacy approach did not return helm control.");
        await Ticks(1);
    }

    private async Task PilotLegacyApproach(Vector2 approach)
    {
        const int CourseUpdateTicks = 6;
        var aim = approach + Vector2.Down * AimSouthOfLegacyApproach;
        var boat = Voyage.Boat;
        int tickRate = Engine.PhysicsTicksPerSecond;
        ulong started = Engine.GetPhysicsFrames();
        ulong deadline = started + (ulong)(tickRate * LegacyApproachSeconds);
        float nearest = float.PositiveInfinity;
        while (Engine.GetPhysicsFrames() < deadline)
        {
            if (!Voyage.AllowsHandInput) await WaitForLegacyHelm();
            Require(Player.Piloting, "Legacy approach lost the helm.");
            var point = BoatChartPoint();
            float range = approach.DistanceTo(point);
            nearest = Mathf.Min(nearest, range);
            float speed = boat.VelocityXZ.Length();
            if (range < LegacyAnchorRadius && speed <= LegacyAnchorSpeed)
            {
                float seconds = (Engine.GetPhysicsFrames() - started) / (float)tickRate;
                GD.Print($"Steered LEGACY approach reached {range:F2}m at {speed:F2}m/s in {seconds:F1}s.");
                return;
            }
            SetMovement(range < LegacyAnchorRadius
                ? new(0f, -LeverRate(boat, 0f)) : ApproachControls(aim - point));
            await Ticks(CourseUpdateTicks);
        }
        throw new TimeoutException(LegacyApproachFailure(approach, nearest, LegacyApproachSeconds));
    }

    private Vector2 ApproachControls(Vector2 offset)
    {
        const float FullRudderAngle = 0.24f;
        const float GroundSpeedPerMeter = 0.28f;
        const float MaximumGroundSpeed = 2.65f;
        var towardAim = (offset * GroundSpeedPerMeter).LimitLength(MaximumGroundSpeed);
        var throughWater = towardAim - BoatDrift();
        var bow = BoatDrive.Forward(Voyage.Boat.GlobalRotation.Y);
        float rudder = Mathf.Clamp(bow.AngleTo(throughWater) / FullRudderAngle, -1f, 1f);
        float throttle = BoatDrive.ThrottleForSpeed(throughWater.Length());
        return new(rudder, -LeverRate(Voyage.Boat, throttle));
    }

    internal static float LeverRate(SurveyBoat boat, float target) => Mathf.Clamp(9f * (target - boat.LeverDemand), -1f, 1f);

    internal static void LowerAnchorInPlace(SurveyBoat boat)
    {
        var pose = boat.GlobalTransform;
        var velocity = boat.LinearVelocity;
        var spin = boat.AngularVelocity;
        boat.SetAnchor(true);
        Require(boat.Mooring == BoatMooring.Anchored &&
            boat.AnchorXZ.IsEqualApprox(new(pose.Origin.X, pose.Origin.Z)) &&
            boat.GlobalTransform.IsEqualApprox(pose) && boat.LinearVelocity.IsEqualApprox(velocity) &&
            boat.AngularVelocity.IsEqualApprox(spin), "Lowering the anchor must retain the live hull pose and momentum.");
    }

    private Vector2 BoatDrift()
    {
        var weather = _game.Station.Ocean;
        var position = Voyage.Boat.GlobalPosition;
        var point = new Vector2(position.X, position.Z);
        var water = weather.Sea.SampleVoyageDrift(point);
        return BoatDrive.Drift(new(water.Height, weather.Sea.MeanVoyageDepthAt(point), water.Velocity,
            weather.SampleAt(position).Velocity));
    }

    internal static void SetMovement(Vector2 axes)
    {
        Input.ActionRelease(PadPort);
        Input.ActionRelease(PadStarboard);
        Input.ActionRelease(PadForward);
        Input.ActionRelease(PadReverse);
        if (axes.IsZeroApprox()) return;
        // Reconstruct stick travel so the input still describes the requested movement after the circular deadzone.
        const float deadzone = ControlPreferences.DefaultMovementDeadzone;
        var input = axes.Normalized() * Mathf.Lerp(deadzone, 1f, Mathf.Min(axes.Length(), 1f));
        if (input.X != 0f) Input.ActionPress(input.X < 0f ? PadPort : PadStarboard, Mathf.Abs(input.X));
        if (input.Y != 0f) Input.ActionPress(input.Y < 0f ? PadForward : PadReverse, Mathf.Abs(input.Y));
    }

    private Vector2 BoatChartPoint()
    {
        var position = Voyage.Boat.GlobalPosition;
        return new Vector2(position.X, position.Z) + Voyage.Origin;
    }

    private string LegacyApproachFailure(Vector2 approach, float nearest, int seconds)
    {
        var point = BoatChartPoint();
        float depth = Voyage.Chart.DepthAt(point);
        var boat = Voyage.Boat;
        return $"Powered LEGACY approach exceeded {seconds}s of simulation. Nearest {nearest:F2}m, " +
            $"offset {point - approach}, velocity {boat.VelocityXZ}, yaw {Mathf.RadToDeg(boat.GlobalRotation.Y):F1}°, " +
            $"charted depth {depth:F2}m, tide {_game.Station.Ocean.Sea.TideLevel:F2}m, " +
            $"axes {Player.ReadControlAxes()}, lever {boat.LeverDemand:F2}, engine {boat.Engine.Mode}, helm control {Voyage.AllowsHandInput}.";
    }

    private bool IsAtQuay(VoyageBerth berth)
    {
        var position = Voyage.GlobalPlayerPosition;
        var offset = new Vector2((float)position.X - berth.Land.X, (float)position.Z - berth.Land.Z);
        return !Player.Piloting && offset.Length() < ArrivalTolerance;
    }

    private async Task DepartLegacy()
    {
        await LeaveHelm();
        PlaceAtHelmApproach(_game);
        await Ticks(InputDispatchTicks);
        await EnterHelm();
        Voyage.Boat.SetAnchor(false);
        Require(Voyage.Boat.Mooring == BoatMooring.Free, "The launch could not raise anchor off LEGACY.");
    }

    private void CheckBerthHullClearance(VoyageBerth berth)
    {
        const float MinimumClearanceMeters = 0.015f;
        var origin = Voyage.Origin;
        var pose = new Transform3D(new Basis(Vector3.Up, berth.Yaw), berth.Boat - new Vector3(origin.X, 0, origin.Y));
        using var contact = new KinematicCollision3D();
        if (Voyage.Boat.TestMove(pose, Vector3.Zero, contact, MinimumClearanceMeters, recoveryAsCollision: true))
            throw new InvalidOperationException($"The charted approach hull intersects {(contact.GetCollider() as Node)?.GetPath()} at {berth.Id}, contact {contact.GetPosition()}.");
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
