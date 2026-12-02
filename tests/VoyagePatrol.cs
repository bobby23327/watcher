using Godot;
using System;
using System.IO;
using System.Threading.Tasks;

public partial class VoyagePatrol : AsyncSceneTest
{
    private const string GameScene = "res://game/main.tscn";
    private const string HomeLandingScene = "res://world/voyage/island/watch_berth.tscn";
    private const string Use = "patrol_interact";
    private const string Tie = "voyage_tie";
    private const string Tune = "voyage_beacon";
    private const string Forward = "survey_forward";
    private const string Port = "survey_left";
    private const string PadPort = "patrol_pad_left", PadStarboard = "patrol_pad_right";
    private const string PadForward = "patrol_pad_forward", PadReverse = "patrol_pad_back";
    private const string Starboard = "survey_right";
    private const string Surface = "survey_rise";
    private const float SpawnClearance = 0.10f;
    private const float OpenWaterPathX = 21f;
    private const float ArrivalTolerance = 0.7f;
    private const float SwimPlacementDepth = 1.4f;
    private const float LadderSideClearance = 0.5f;
    private const float WheelLockDegrees = 108f;
    private const int WheelSettleTicks = 45;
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
            await BoardAtHome();
            await CheckIslandBearings();
            await CheckCoastingHelm();
            await SwimAndReboard();
            await CheckSavedHelm();
            await CheckDestination();
            await CheckLegacyBerth();
            await ReboardLegacy();
            await CheckBoundary();
            GD.Print("Voyage patrol passed boarding, driving, rebasing, swimming, receiver tuning, resume, both destination moorings, and world boundary.");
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

    private async Task OpenPatrol()
    {
        _game = GD.Load<PackedScene>(GameScene).Instantiate<Main>();
        _game.SuspendOnFocusLoss = false;
        _game.VoyageSavePath = _savePath;
        Root.AddChild(_game);
        await Ticks(3);
    }

    private async Task BoardAtHome()
    {
        var berth = Voyage.Chart.HomeBerth;
        await WaitFor(() => CoastReady(berth), "Home berth did not load.");
        CheckBerthHullClearance(berth);
        Player.PlaceVoyager(berth.Land + Vector3.Up * SpawnClearance, berth.Yaw, 0f, Vector3.Zero);
        await Ticks(3);
        await Tap(Use);
        Require(Player.GlobalPosition.DistanceTo(Voyage.Boat.DeckExit.GlobalPosition) < ArrivalTolerance, "Boarding missed the deck.");
        Require(!Voyage.Boat.ContinuousCd, "The rising deck must carry the walking player.");
        await Tap(Use);
        await WaitFor(() => Player.Piloting, "Second interaction should take the helm after boarding.");
        await WaitFor(() => !Player.PresentingBoatTransfer, "Taking the helm did not settle.");
        Require(Voyage.Boat.ContinuousCd, "Taking the helm must restore continuous hull collision detection.");
        CheckHelmSightline();
        await CheckWheelTravel();
        await Tap(Tie);
        Require(Voyage.Boat.Mooring == BoatMooring.Free, "The home mooring did not release.");
        await CruiseFromHome();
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
        Require(receiver.GetNode<Label3D>("Callsign").Text == "KITTIWAKE", "Departure should tune the destination island.");
        foreach (float yaw in new[] { -Mathf.Pi / 2f, Mathf.Pi / 2f })
        {
            MoveBoatAtGlobal(0f, MidPassageZ, yaw);
            await Ticks(5);
            Require(Mathf.Abs(Mathf.AngleDifference(yaw, pointer.Rotation.Z)) < Mathf.DegToRad(2),
                "The receiver did not distinguish port and starboard when crossing the island bearing.");
        }
        await Tap(Tune);
        Require(receiver.GetNode<Label3D>("Callsign").Text == "LEGACY", "Helm tuning did not find the old twin islands.");
        var boat = Voyage.Boat.GlobalPosition;
        var toLegacy = Voyage.Chart.Coasts[2].Center - Voyage.Origin - new Vector2(boat.X, boat.Z);
        float legacyBearing = BoatDrive.Forward(Voyage.Boat.GlobalRotation.Y).AngleTo(toLegacy);
        Require(Mathf.Abs(Mathf.AngleDifference(legacyBearing, pointer.Rotation.Z)) < Mathf.DegToRad(2f),
            "The LEGACY receiver bearing did not point to the charted old twin islands.");
        await Tap(Tune);
        Require(receiver.GetNode<Label3D>("Callsign").Text == "KITTIWAKE", "Helm tuning did not wrap to Kittiwake.");
    }

    private async Task CheckWheelTravel()
    {
        var wheel = Voyage.Boat.GetNode<MeshInstance3D>("Deck/Launch/SteeringWheel");
        var center = wheel.Basis;
        float Angle() => WheelDegrees(center, wheel.Basis);
        Input.ActionPress(Starboard);
        await CheckWheelEasing(Angle);
        Require(Mathf.Abs(Angle() - WheelLockDegrees) < .1f, "Starboard helm did not reach its lock.");
        Input.ActionRelease(Starboard);
        Input.ActionPress(Port);
        await Ticks(WheelSettleTicks);
        Require(Mathf.Abs(Angle() + WheelLockDegrees) < .1f, "Port helm did not reach its opposite lock.");
        Input.ActionRelease(Port);
        await Ticks(WheelSettleTicks);
        Require(Mathf.Abs(Angle() + WheelLockDegrees) < .5f, "A berthed wheel must stay loosely at the released angle.");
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
        Input.ActionPress(PadPort, 0.7f);
        float target = WheelLockDegrees * Player.ReadControlAxes().X;
        await Ticks(1);
        Require(angle() > turning, "Reversing in motion should first brake the moving wheel.");
        await Ticks(WheelSettleTicks);
        Require(target is < 0f and > -WheelLockDegrees && Mathf.Abs(angle() - target) < 0.1f,
            "Partial helm input should settle at its requested angle.");
        Input.ActionRelease(PadPort);
        await Ticks(WheelSettleTicks);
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
        Voyage.Boat.Halt();
        await Tap(Use);
        Require(!Player.Piloting, "The player could not leave the helm in open water.");
        Require(Player.GetParent() == _game && Player.Lens.TopLevel, "Leaving the slot must restore the on-foot hierarchy.");
        var inWater = SwimBesideLadder();
        inWater.Y = _game.Station.SeaHeightAt(new(inWater.X, inWater.Z)) - SwimPlacementDepth;
        Player.PlaceVoyager(inWater, Mathf.Pi, 0f, Vector3.Zero);
        await Ticks(2);
        Require(Player.CurrentMedium != SurveyWalker.Medium.Land, "Open-water swimmer was treated as walking.");
        await SurfaceNearLadder();
        float ladderDistance = Player.GlobalPosition.DistanceTo(Voyage.Boat.StarboardLadder.GlobalPosition);
        bool deckClear = Player.HasStandingRoom(Voyage.Boat.DeckExit.GlobalPosition);
        await Tap(Use);
        Require(Player.GlobalPosition.DistanceTo(Voyage.Boat.DeckExit.GlobalPosition) < ArrivalTolerance,
            $"Could not climb aboard from the water. Ladder distance {ladderDistance:F2} m, deck clear {deckClear}.");
        await Tap(Use);
        await WaitFor(() => Player.Piloting, "The pilot could not return to the helm after climbing aboard.");
    }

    private Vector3 SwimBesideLadder()
    {
        var starboard = (Voyage.Boat.GlobalBasis.X with { Y = 0f }).Normalized();
        return Voyage.Boat.StarboardLadder.GlobalPosition + starboard * LadderSideClearance;
    }

    private async Task SurfaceNearLadder()
    {
        const float BoardingDistance = 2.0f;
        const float SwimCorrectionPerMeter = 0.6f;
        const int SurfaceBudgetSeconds = 6;
        ulong deadline = Engine.GetPhysicsFrames() + (ulong)(SurfaceBudgetSeconds * Engine.PhysicsTicksPerSecond);
        Input.ActionPress(Surface);
        try
        {
            while (Engine.GetPhysicsFrames() < deadline)
            {
                float distance = Player.GlobalPosition.DistanceTo(Voyage.Boat.StarboardLadder.GlobalPosition);
                if (Player.CurrentMedium == SurveyWalker.Medium.Surface && distance <= BoardingDistance) return;
                var local = Player.GlobalBasis.Inverse() * (SwimBesideLadder() - Player.GlobalPosition);
                SetMovement(new Vector2(local.X, local.Z) * SwimCorrectionPerMeter);
                await Ticks(4);
            }
            float remaining = Player.GlobalPosition.DistanceTo(Voyage.Boat.StarboardLadder.GlobalPosition);
            throw new InvalidOperationException($"Swimmer could not reach the moving ladder. Range {remaining:F2}m, " +
                $"water depth {Player.WaterDepth:F2}m, medium {Player.CurrentMedium}.");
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
        var berth = Voyage.Chart.Berths[1];
        MoveBoatAtGlobal(berth.Boat.X, berth.Boat.Z - 3f, berth.Yaw);
        await WaitFor(() => CoastReady(berth), "Destination collision and facilities did not stream.");
        CheckBerthHullClearance(berth);
        MoveBoatAtGlobal(berth.Boat.X, berth.Boat.Z, berth.Yaw);
        await Tap(Tie);
        Require(Voyage.Boat.Mooring == BoatMooring.Tied, "Destination mooring did not register.");
        Require(Voyage.Boat.BearingReceiver.GetNode<Label3D>("Callsign").Text == "WATCH",
            "Mooring at Kittiwake should tune the home island.");
        Voyage.RecoverToBerth();
        await WaitFor(() => !Player.Piloting, "Recovery did not restore the destination quay.");
        Require(Math.Abs(Voyage.GlobalPlayerPosition.Z - berth.Land.Z) < ArrivalTolerance, "Recovery returned to the wrong berth.");
    }

    private async Task CheckLegacyBerth()
    {
        var berth = Voyage.Chart.Berths[2];
        Require(berth.Id == "legacy_watch", "The historic twin-island berth is missing.");
        await CruiseToLegacyBerth(berth);
        CheckBerthHullClearance(berth);
        await Tap(Tie);
        Require(Voyage.Boat.Mooring == BoatMooring.Tied, "The legacy berth could not be tied.");
        Require(Voyage.Boat.BearingReceiver.GetNode<Label3D>("Callsign").Text == "WATCH",
            "A legacy arrival should tune the return bearing to the main station.");
        Voyage.RecoverToBerth();
        await WaitFor(() => IsAtQuay(berth), "Recovery did not restore the legacy quay.");
        Require(Voyage.SaveNow(), "Could not save a legacy voyage.");
        await ReopenSavedVoyage();
        await WaitFor(() => IsAtQuay(berth), "The save did not restore the legacy quay.");
        Require(Voyage.Boat.Mooring == BoatMooring.Tied && CoastReady(berth),
            "The restored legacy berth lost its mooring or shore collision.");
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

    private async Task PilotLegacyApproach(Vector2 mooring)
    {
        const float MooringArrivalRadius = 2.5f;
        const float MooringApproachSpeed = 0.75f;
        const float AimSouthOfMooring = 1.25f;
        const int CourseUpdateTicks = 6;
        const int ApproachBudgetSeconds = 30;
        var aim = mooring + Vector2.Down * AimSouthOfMooring;
        var boat = Voyage.Boat;
        int tickRate = Engine.PhysicsTicksPerSecond;
        ulong started = Engine.GetPhysicsFrames();
        ulong deadline = started + (ulong)(tickRate * ApproachBudgetSeconds);
        float nearest = float.PositiveInfinity;
        while (Engine.GetPhysicsFrames() < deadline)
        {
            if (!Voyage.AllowsHandInput) await WaitForLegacyHelm();
            Require(Player.Piloting, "Legacy approach lost the helm.");
            var point = BoatChartPoint();
            float range = mooring.DistanceTo(point);
            nearest = Mathf.Min(nearest, range);
            float speed = boat.VelocityXZ.Length();
            if (range < MooringArrivalRadius && speed <= MooringApproachSpeed)
            {
                float seconds = (Engine.GetPhysicsFrames() - started) / (float)tickRate;
                GD.Print($"Steered LEGACY approach reached {range:F2}m at {speed:F2}m/s in {seconds:F1}s.");
                return;
            }
            SetMovement(range < MooringArrivalRadius
                ? new(0f, -LeverRate(Voyage.Boat, 0f)) : ApproachControls(aim - point));
            await Ticks(CourseUpdateTicks);
        }
        throw new InvalidOperationException(LegacyApproachFailure(mooring, nearest, ApproachBudgetSeconds));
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

    private string LegacyApproachFailure(Vector2 mooring, float nearest, int seconds)
    {
        var point = BoatChartPoint();
        float depth = Voyage.Chart.DepthAt(point);
        var boat = Voyage.Boat;
        return $"Powered LEGACY approach exceeded {seconds}s of simulation. Nearest {nearest:F2}m, " +
            $"offset {point - mooring}, velocity {boat.VelocityXZ}, yaw {Mathf.RadToDeg(boat.GlobalRotation.Y):F1}°, " +
            $"charted depth {depth:F2}m, tide {_game.Station.Ocean.Sea.TideLevel:F2}m, " +
            $"axes {Player.ReadControlAxes()}, lever {boat.LeverDemand:F2}, engine {boat.Engine.Mode}, helm control {Voyage.AllowsHandInput}.";
    }

    private bool IsAtQuay(VoyageBerth berth)
    {
        var position = Voyage.GlobalPlayerPosition;
        var offset = new Vector2((float)position.X - berth.Land.X, (float)position.Z - berth.Land.Z);
        return !Player.Piloting && offset.Length() < ArrivalTolerance;
    }

    private async Task ReboardLegacy()
    {
        await Tap(Use);
        Require(Player.GlobalPosition.DistanceTo(Voyage.Boat.DeckExit.GlobalPosition) < ArrivalTolerance,
            "Could not board from the restored legacy quay.");
        await Tap(Use);
        await WaitFor(() => Player.Piloting, "The legacy boat helm could not be retaken.");
        await WaitFor(() => !Player.PresentingBoatTransfer, "The legacy helm motion did not settle.");
        await Tap(Tie);
        Require(Voyage.Boat.Mooring == BoatMooring.Free, "The legacy boat could not depart.");
        await Tap(Tune);
        Require(Voyage.Boat.BearingReceiver.GetNode<Label3D>("Callsign").Text == "KITTIWAKE",
            "Helm tuning from legacy could not select Kittiwake.");
        await Tap(Tune);
        Require(Voyage.Boat.BearingReceiver.GetNode<Label3D>("Callsign").Text == "WATCH",
            "Helm tuning from legacy could not select the main station.");
    }

    private void CheckBerthHullClearance(VoyageBerth berth)
    {
        const float MinimumClearanceMeters = 0.015f;
        var origin = Voyage.Origin;
        var pose = new Transform3D(new Basis(Vector3.Up, berth.Yaw), berth.Boat - new Vector3(origin.X, 0, origin.Y));
        using var contact = new KinematicCollision3D();
        if (Voyage.Boat.TestMove(pose, Vector3.Zero, contact, MinimumClearanceMeters, recoveryAsCollision: true))
            throw new InvalidOperationException($"The moored hull intersects {(contact.GetCollider() as Node)?.GetPath()} at {berth.Id}, contact {contact.GetPosition()}.");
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
