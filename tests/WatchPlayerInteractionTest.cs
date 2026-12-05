using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class WatchPlayerInteractionTest : WatchStartupTest
{
    private const int SettleTicks = 6;
    private const int HeldTicks = 24;
    private const int WindlassTimeoutTicks = 100;
    private const int ClimbTimeoutTicks = 280;
    private const float SwimArrivalMeters = .36f;
    private const float SwimmingDepth = SurveyWalker.WaterlineAtChest + 0.16f;
    private const string PressureResult = "油压正常";
    private readonly bool _captureTransfer = OS.GetCmdlineUserArgs().Contains("--capture-transfer");
    private readonly bool _captureLadderView = OS.GetCmdlineUserArgs().Contains("--capture-ladder-view");
    private int _ladderCapture;
    private readonly HashSet<KeeperBoatAction> _captures = [];
    private SurveyBoat Boat => Game.Voyage.Boat;
    private CanvasLayer VoyagePrompts => Game.Voyage.GetNode<CanvasLayer>("VoyagePrompts");
    private Label VoyageHint => VoyagePrompts.GetChildren().OfType<Label>().Single();

    protected override async Task RunTest()
    {
        await OpenFromStartup();
        var args = OS.GetCmdlineUserArgs();
        try
        {
            Require(Station.SetWeatherPreset(WeatherPreset.DeadCalm) == Error.Ok, "Cannot select calm interaction conditions.");
            if (args.Contains("--quay-ladder-only")) await CheckHarbourLadder();
            else if (args.Contains("--moving-helm-only")) await CheckUnderwayHelm();
            else if (args.Contains("--windlass-only")) await CheckWindlassFromQuay();
            else await CheckPatrolInteractions(args);
        }
        finally { await ClosePatrol(); }
        GD.Print("F5 interaction checks passed.");
        Quit();
    }

    private async Task CheckPatrolInteractions(string[] args)
    {
        if (!args.Contains("--bench-only"))
        {
            await CheckHarbourLadder();
            await CheckBoatLadder("PortClimbLadder", swimFromQuay: true);
            await CheckHelm();
            await CheckForedeckPassage();
            await MoveBoatToOpenWater();
            await CheckBoatLadder("StarboardClimbLadder");
        }
        if (!args.Contains("--boarding-only")) await CheckWalkingInteractions();
    }

    private async Task CheckUnderwayHelm()
    {
        var offshore = Game.Voyage.LocalPosition(new(1936f, 0f, -915f));
        offshore.Y = Station.SeaHeightAt(new(offshore.X, offshore.Z));
        Boat.Place(offshore, 0f, Vector2.Zero, BoatMooring.Free, Vector2.Zero, 0f);
        Player.TakeHelm(Boat.Seat, 0f, 0f);
        for (int tick = 0; tick < Engine.PhysicsTicksPerSecond * 10; tick++)
        {
            await Ticks(1);
            if (Player.HasControlInput && Game.Voyage.Origin != Vector2.Zero) break;
        }
        Require(Player.HasControlInput && Game.Voyage.Origin != Vector2.Zero,
            $"The offshore helm is not available at {Boat.GlobalPosition}, origin {Game.Voyage.Origin}. {VoyageHint.Text}");

        await CheckMovingHelmExit();
        await CheckBlockedMovingHelmExit();
    }

    private async Task CheckMovingHelmExit()
    {
        var pose = new Transform3D(Basis.FromEuler(new(.15f, 0f, -.25f)), Boat.GlobalPosition);
        var velocity = pose.Basis * Vector3.Forward * BoatDrive.CruiseMetersPerSecond + Vector3.Down * 2f;
        Boat.PlaceHull(pose, velocity, new(.4f, -.35f, .5f), BoatMooring.Free, Vector2.Zero, 0f);
        var departure = Boat.GlobalPosition;
        await ClickHelmExitButton();
        await Ticks(2);
        Require(Player.PresentingBoatTransfer, $"The button did not start leaving the moving helm. {VoyageHint.Text}");
        await FinishBoatTransfer();
        float distance = Boat.GlobalPosition.DistanceTo(departure);
        Require(distance > 3f, $"The launch moved only {distance:F2} m during the helm exit.");
        RequireMovingDeckContact();
        Require(VoyagePrompts.GetNodeOrNull("LeaveHelmButton") == null, "Helm exit must not create a floating screen button.");
        for (int i = 0; i < Engine.PhysicsTicksPerSecond; i++)
        {
            await Ticks(1);
            RequireMovingDeckContact();
        }
        GD.Print($"Moving helm exit: {distance:F2} m travelled during transfer, with sustained deck contact afterward.");
    }

    private async Task CheckBlockedMovingHelmExit()
    {
        Player.TakeHelm(Boat.Seat, Boat.Seat.GlobalRotation.Y, 0f);
        await ClickHelmExitButton();
        await Ticks(2);
        Require(Player.Piloting && Player.PresentingBoatTransfer,
            "The player must stay attached to the helm while waiting for a safe handoff.");

        var blocker = new AnimatableBody3D { Position = Vector3.Up, SyncToPhysics = false };
        blocker.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new(.65f, 1.45f, .65f) } });
        Boat.DeckExit.AddChild(blocker);
        await FinishBoatTransfer();
        Require(Player.Piloting && VoyageHint.Text == UiText.Label("UI_VOYAGE_DECK_BLOCKED"),
            "An obstacle arriving during the transfer must leave the player seated and prompt a retry.");
        await ClickHelmExitButton();
        await Ticks(2);
        Require(Player.Piloting && !Player.PresentingBoatTransfer, "The blocked exit started another transfer.");

        blocker.QueueFree();
        await Ticks(SettleTicks);
        await ClickHelmExitButton();
        await Ticks(2);
        Require(Player.PresentingBoatTransfer, "The exit could not be retried after clearing the deck.");
        await FinishBoatTransfer();
        RequireMovingDeckContact();
    }

    private async Task ClickHelmExitButton()
    {
        await Ticks(1);
        Require(VoyagePrompts.GetNodeOrNull("LeaveHelmButton") == null, "Helm exit must use the physical panel key, not a screen button.");
        SendKey(Key.Tab, true);
        try
        {
            await Ticks(24);
            Require(Player.UsingHelmPanel, "Holding Tab must open the helm panel.");
            var cap = Boat.Panel.GetNode<MeshInstance3D>("LeaveHelm/Cap");
            var point = Player.Lens.UnprojectPosition(cap.GetGlobalTransformInterpolated() * new Vector3(0f, 0f, .010f));
            Require(Root.GetVisibleRect().HasPoint(point), $"The physical leave-helm button is outside the viewport at {point}.");
            using (var motion = new InputEventMouseMotion { Position = point, GlobalPosition = point })
                Root.PushInput(motion, inLocalCoords: true);
            await Ticks(2);
            Require(Boat.Panel.KeyAt(Player.Lens, point) == HelmButton.LeaveHelm, "The pointer did not hit the physical leave-helm key.");
            foreach (bool pressed in new[] { true, false })
            {
                using var click = new InputEventMouseButton
                {
                    ButtonIndex = MouseButton.Left, Position = point, GlobalPosition = point, Pressed = pressed,
                };
                Root.PushInput(click, inLocalCoords: true);
            }
            for (int tick = 0; tick < 110 && !Player.PresentingBoatTransfer; tick++) await Ticks(1);
        }
        finally { SendKey(Key.Tab, false); }
    }

    private void RequireMovingDeckContact()
    {
        var feet = Boat.ToLocal(Player.GlobalPosition);
        Require(!Player.Piloting && Player.CurrentMedium == SurveyWalker.Medium.Land && Player.SupportingBody == Boat &&
            feet.DistanceTo(Boat.DeckExit.Position) < .30f,
            $"Moving helm exit lost deck contact: local feet {feet}, medium {Player.CurrentMedium}, velocity {Player.Velocity}.");
    }

    private async Task CheckHarbourLadder()
    {
        await Ticks(SettleTicks);
        Require(Boat.Mooring == BoatMooring.Anchored && !Player.Piloting, "The launch must start anchored.");
        Require(!InputMap.HasAction("voyage_tie") && !InputMap.HasAction("voyage_anchor"),
            "Legacy boat shortcuts are still mapped.");
        var quay = GetNodesInGroup(PatrolLadder.GroupName).OfType<PatrolLadder>()
            .Single(ladder => ladder.Name == "QuayLadder" && ladder.GlobalPosition.DistanceTo(Player.GlobalPosition) < 5f);
        await AimAt(Player.Lens.GlobalPosition + quay.GlobalBasis.Z);
        var start = Player.GlobalPosition;
        await Tap("patrol_interact");
        Require(Player.GlobalPosition.DistanceTo(start) < .15f, "E transferred the keeper from the quay.");
        await Climb(quay, ascend: false, useStack: true);
        Require(Player.CurrentMedium != SurveyWalker.Medium.Land, "The quay ladder did not lead into the water.");
        await AimAt(Player.Lens.GlobalPosition - quay.GlobalBasis.Z);
        await Climb(quay, ascend: true);
        Require(Player.CurrentMedium == SurveyWalker.Medium.Land, "The quay ladder did not return the swimmer to land.");
        await AimAt(Player.Lens.GlobalPosition + quay.GlobalBasis.Z);
        await Climb(quay, ascend: false);
    }

    private async Task CheckHelm()
    {
        await Ticks(SettleTicks);
        var away = Player.Lens.GlobalPosition - Boat.Seat.GlobalPosition;
        await AimAt(Player.Lens.GlobalPosition + away.Slide(Vector3.Up));
        await Ticks(SettleTicks);
        Require(Player.InteractionFocus.Kind == PatrolInteractionKind.None && VoyageHint.Text.Length == 0,
            "Free deck movement must have no persistent prompt.");
        await AimAt(Boat.Seat.GlobalPosition);
        await Ticks(SettleTicks);
        RequireFocus(PatrolInteractionKind.TakeHelm, Boat.Seat, "patrol_interact");
        await TapBoatTransfer(KeeperBoatAction.SitAtHelm);
        Require(Player.Piloting, "The controller must take the helm once.");
        Require(Player.InteractionFocus.Kind == PatrolInteractionKind.None && Player.InteractionStack.Count == 0 && VoyageHint.Text.Length == 0,
            "The seated helm must have no persistent prompt or F interaction stack.");
        string initialCallsign = Boat.BearingReceiver.GetNode<Label3D>("Callsign").Text;
        TapKey(Key.F);
        await Ticks(SettleTicks);
        Require(Player.Piloting && !Player.PresentingBoatTransfer && Boat.BearingReceiver.GetNode<Label3D>("Callsign").Text == initialCallsign,
            "Pressing F while piloting must neither leave the helm nor switch navigation.");
        await CheckHelmEquipment();
        await CheckHeldHelmKey(expectedPiloting: false);
        await AimAt(Boat.Seat.GlobalPosition);
        await Ticks(SettleTicks);
        await CheckHeldHelmKey(expectedPiloting: true);
        await CheckHeldHelmKey(expectedPiloting: false);
    }

    private async Task CheckHeldHelmKey(bool expectedPiloting)
    {
        float fov = Player.Lens.Fov;
        var eye = BoatViewPoint(Player.Lens);
        SendKey(Key.E, true);
        try
        {
            await Ticks(2);
            await CheckBoatTransfer(expectedPiloting ? KeeperBoatAction.SitAtHelm : KeeperBoatAction.LeaveHelm, eye);
            await Ticks(HeldTicks);
            Require(Player.Piloting == expectedPiloting, "A held E must change helm ownership exactly once.");
            Require(Player.HeldMagnification == 1f && Mathf.IsEqualApprox(Player.Lens.Fov, fov),
                $"A held E changed the lens at the helm transition. FOV {Player.Lens.Fov:F2} vs {fov:F2}.");
        }
        finally { SendKey(Key.E, false); }
        await Ticks(SettleTicks);
    }

    private async Task CheckHelmEquipment()
    {
        var callsign = Boat.BearingReceiver.GetNode<Label3D>("Callsign");
        string initial = callsign.Text;
        await TapPad(JoyButton.LeftShoulder);
        Require(callsign.Text != initial && Player.Piloting, "The controller bearing button did not retune the receiver.");
        TapKey(Key.R);
        TapKey(Key.T);
        await Ticks(SettleTicks);
        Require(Boat.Mooring == BoatMooring.Anchored, "An old key shortcut changed the anchor.");
        CheckCaptureSuppression();
    }

    private async Task CheckWindlassFromQuay()
    {
        await CheckHarbourLadder();
        await CheckBoatLadder("PortClimbLadder", swimFromQuay: true);
        await CheckForedeckPassage();
    }

    private async Task CheckWindlass()
    {
        var windlass = Boat.GetNode<AnchorWindlass>("Deck/AnchorWindlass");
        await AimTowardWindlass(windlass);
        await Ticks(SettleTicks);
        RequireFocus(PatrolInteractionKind.RaiseAnchor, windlass, ControlCatalog.Interact);
        var foredeck = Boat.ToLocal(Player.GlobalPosition);
        var anchor = windlass.GetNode<Node3D>("Anchor");
        float deployedHeight = anchor.Position.Y;
        TapKey(Key.F);
        await Ticks(3);
        Require(anchor.Position.Y > deployedHeight && Boat.Mooring == BoatMooring.Anchored,
            "A short F press must start raising the chain before the boat is released.");
        Player.PlaceVoyager(Boat.DeckExit.GlobalPosition, Player.GlobalRotation.Y, 0f, Vector3.Zero);
        Require(Player.Lens.GlobalPosition.DistanceTo(windlass.ControlPosition) > 1.65f,
            "The afterdeck must be outside windlass reach.");
        await FinishWindlass(BoatMooring.Free);
        CheckWindlassLamp(windlass, "Panel/StowedLens");

        Player.PlaceVoyager(Boat.ToGlobal(foredeck), Player.GlobalRotation.Y, 0f, Vector3.Zero);
        await AimTowardWindlass(windlass);
        await Ticks(SettleTicks);
        if (_captureTransfer) await CaptureState("anchor-raised");
        RequireFocus(PatrolInteractionKind.LowerAnchor, windlass, ControlCatalog.Interact);
        TapKey(Key.F);
        await FinishWindlass(BoatMooring.Anchored);
        CheckWindlassLamp(windlass, "Panel/DeployedLens");
        if (_captureTransfer) await CaptureState("anchor-lowered");
    }

    private Task AimTowardWindlass(AnchorWindlass windlass)
    {
        // Keep the marker in the focus cone at a pitch the first-person camera can reach.
        const float BowAimOffset = .55f;
        return AimAt(windlass.ControlPosition + Boat.GlobalBasis * Vector3.Forward * BowAimOffset);
    }

    private async Task FinishWindlass(BoatMooring expected)
    {
        for (int tick = 0; tick < WindlassTimeoutTicks; tick++)
        {
            var before = Boat.GlobalPosition;
            await Ticks(1);
            if (Boat.Mooring != expected) continue;
            if (expected == BoatMooring.Anchored)
                Require(Boat.AnchorXZ.DistanceTo(new(before.X, before.Z)) < .15f,
                    $"The anchor shifted away from the drop position {before} to {Boat.AnchorXZ}.");
            await Ticks(WindlassTimeoutTicks - tick);
            Require(Boat.Mooring == expected, "The same tap repeated the anchor command.");
            return;
        }
        throw new TimeoutException($"The windlass stayed {Boat.Mooring} when asked for {expected}. Focus {Player.InteractionFocus}.");
    }

    private static void CheckWindlassLamp(AnchorWindlass windlass, string path)
    {
        var lens = (StandardMaterial3D)windlass.GetNode<MeshInstance3D>(path).MaterialOverride;
        Require(lens.EmissionEnergyMultiplier > 0f, $"{path} did not light after the anchor moved.");
    }

    private void CheckCaptureSuppression()
    {
        string status = VoyageHint.Text;
        Game.Voyage.SetCaptureSuppressed(true);
        Require(!VoyagePrompts.Visible, "Pause capture must hide the voyage status layer.");
        Game.Voyage.SetCaptureSuppressed(false);
        Require(VoyagePrompts.Visible && VoyageHint.Text == status, "Ending capture must restore the live voyage status.");
    }

    private async Task MoveBoatToOpenWater()
    {
        var island = Station.Coast.Island;
        var channel = island.Get("Layout").AsGodotDictionary()["boat_route"].AsVector3Array();
        var openWater = island.ToGlobal(channel[1]);
        openWater.Y = Station.SeaHeightAt(new(openWater.X, openWater.Z));
        Boat.Place(openWater, Boat.GlobalRotation.Y, Vector2.Zero, BoatMooring.Free, Vector2.Zero, 0f);
        await Ticks(SettleTicks);
    }

    private async Task CheckBoatLadder(string name, bool swimFromQuay = false)
    {
        var ladder = Boat.GetNode<PatrolLadder>($"Deck/{name}");
        if (swimFromQuay) await SwimTo(ladder);
        else
        {
            var feet = ladder.LandingFeet(PatrolLadder.End.Bottom);
            feet.Y = Station.SeaHeightAt(new(feet.X, feet.Z)) - SwimmingDepth;
            Player.PlaceVoyager(feet, Boat.GlobalRotation.Y, 0f, Vector3.Zero);
        }
        await AimAt(Player.Lens.GlobalPosition - ladder.GlobalBasis.Z);
        await Ticks(SettleTicks);
        CheckHooksUnavailable("while swimming");
        await Tap("patrol_interact");
        Require(Player.CurrentMedium != SurveyWalker.Medium.Land, "E transferred a swimmer onto the launch.");
        await Climb(ladder, ascend: true);
        Require(Player.SupportingBody == Boat || Boat.SupportsDeckStance(Player.GlobalPosition),
            $"The player did not reach the deck from {name}.");
        if (!swimFromQuay)
        {
            await AimAt(Player.Lens.GlobalPosition + ladder.GlobalBasis.Z);
            await Climb(ladder, ascend: false);
            Require(Player.CurrentMedium != SurveyWalker.Medium.Land, "The ship ladder did not return the player to the water.");
        }
        Player.PlaceVoyager(Boat.DeckExit.GlobalPosition, Boat.Seat.GlobalRotation.Y, 0f, Vector3.Zero);
        await Ticks(SettleTicks);
    }

    private async Task SwimTo(PatrolLadder ladder)
    {
        try
        {
            for (int tick = 0; tick < ClimbTimeoutTicks; tick++)
            {
                var offset = (ladder.LandingFeet(PatrolLadder.End.Bottom) - Player.GlobalPosition).Slide(Vector3.Up);
                if (offset.LengthSquared() < SwimArrivalMeters * SwimArrivalMeters) return;
                var local = Player.GlobalBasis.Inverse() * offset;
                VoyagePatrol.SetMovement(new Vector2(local.X, local.Z) * 2f);
                await Ticks(1);
            }
            throw new TimeoutException($"Could not swim from the quay to {ladder.Name} at {Player.GlobalPosition}.");
        }
        finally { VoyagePatrol.SetMovement(Vector2.Zero); }
    }

    private async Task Climb(PatrolLadder ladder, bool ascend, bool useStack = false)
    {
        string movement = ascend ? "survey_forward" : "survey_back";
        if (useStack)
        {
            TapKey(Key.F);
            await Ticks(SettleTicks);
        }
        else await Tap(ControlCatalog.Climb);
        Require(Player.IsClimbing, $"Could not take hold of {ladder.Name} from {Player.GlobalPosition}. {LadderDiagnostic(ladder, ascend)}");
        if (_captureLadderView) await LookDownLadder();
        Input.ActionPress(movement);
        try
        {
            for (int tick = 0; tick < ClimbTimeoutTicks && Player.IsClimbing; tick++)
            {
                await Ticks(1);
                if (_captureLadderView && tick is 4 or 12 or 20 or 28)
                    await CaptureState($"ladder-{_ladderCapture}-{(ascend ? "up" : "down")}-{tick}");
            }
        }
        finally { Input.ActionRelease(movement); }
        await Ticks(SettleTicks);
        Require(!Player.IsClimbing, $"The player could not finish climbing {ladder.Name} at {Player.GlobalPosition}.");
    }

    private async Task LookDownLadder()
    {
        _ladderCapture++;
        const string LookDown = "patrol_look_down";
        Input.ActionPress(LookDown);
        try { await Ticks(42); }
        finally { Input.ActionRelease(LookDown); }
        Require(Player.Lens.GlobalRotation.X < -1.3f, "Ladder capture did not reach the downward view.");
    }

    private string LadderDiagnostic(PatrolLadder ladder, bool ascend)
    {
        var end = ascend ? PatrolLadder.End.Bottom : PatrolLadder.End.Top;
        float height = ascend ? Mathf.Clamp(ladder.LocalRiderFeet(Player.GlobalPosition).Y, 0f, ladder.Height) : ladder.Height;
        var target = ladder.HasCrossing(end) ? ladder.CrossingTarget : ladder.RailAt(height);
        using var hit = new KinematicCollision3D();
        bool blocked = Player.TestMove(Player.GlobalTransform, target - Player.GlobalPosition, hit, Player.SafeMargin);
        return $"Medium {Player.CurrentMedium}, input {Player.HasControlInput}, faces {ladder.FacesEntrance(Player, end, height)}, " +
            $"entry {ladder.LandingFeet(end, height)}, target {target}, blocked {blocked} by {(blocked ? (hit.GetCollider() as Node)?.GetPath() : null)}.";
    }

    private async Task TapBoatTransfer(KeeperBoatAction action)
    {
        var eye = BoatViewPoint(Player.Lens);
        SendPad(JoyButton.X, true);
        try
        {
            await Ticks(2);
            await CheckBoatTransfer(action, eye);
        }
        finally { SendPad(JoyButton.X, false); }
        await Ticks(SettleTicks);
    }

    private async Task CheckBoatTransfer(KeeperBoatAction action, Vector3 startEye)
    {
        const float MaximumEyeStep = .23f, MinimumTravel = .16f;
        const float SettledBodyTolerance = .055f;
        Require(Player.PresentingBoatTransfer && Player.BoatTransfer.Action == action, $"Missing {action} motion.");
        CheckHooksUnavailable($"during {action}");
        var keeper = Player.GetNode<KeeperBody>("Keeper");
        var previous = BoatViewPoint(Player.Lens);
        float peak = previous.DistanceTo(startEye);
        int frames = 0, peakFrame = 0, deadline = Engine.PhysicsTicksPerSecond * 4;
        while (Player.PresentingBoatTransfer && frames++ < deadline)
        {
            await Ticks(1);
            if (_captureTransfer && Player.PresentingBoatTransfer && Player.BoatTransfer.Progress(1f) >= .53f && _captures.Add(action))
                await CaptureState(action.ToString());
            var eye = BoatViewPoint(Player.Lens);
            float step = previous.DistanceTo(eye);
            if (step > peak) (peak, peakFrame) = (step, frames);
            previous = eye;
        }
        float travel = previous.DistanceTo(startEye);
        float settled = keeper.GetGlobalTransformInterpolated().Origin.DistanceTo(Player.GetGlobalTransformInterpolated().Origin);
        GD.Print($"{action}: {frames} frames, eye from {startEye:F3} to {previous:F3}, largest change {peak:F3} m at {peakFrame}.");
        Require(!Player.PresentingBoatTransfer && travel > MinimumTravel && peak < MaximumEyeStep &&
            settled < SettledBodyTolerance, $"Discontinuous {action} motion. Travel {travel:F3} m, peak {peak:F3} m, settle {settled:F3} m.");
    }

    private void CheckHooksUnavailable(string context)
    {
        SendKey(Key.Tab, true);
        try { Require(!Player.InspectingHooks, $"Chest inspection opened {context}."); }
        finally { SendKey(Key.Tab, false); }
    }

    private async Task CaptureState(string state)
    {
        Require(RenderingServer.GetRenderingDevice() != null, "Boat transfer capture requires Forward+.");
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var frame = SdrReferenceCapture.Read(Root);
        if (frame.SavePng($"res://.godot/keeper-boat-{state}.png") != Error.Ok)
            throw new InvalidOperationException($"Could not capture {state}.");
    }

    private Vector3 BoatViewPoint(Node3D node) => Boat.GetGlobalTransformInterpolated().AffineInverse()
        * node.GetGlobalTransformInterpolated().Origin;

    private async Task CheckForedeckPassage()
    {
        Vector2[] route = [new(.98f, .25f), new(.98f, -1.10f), new(.82f, -1.90f), new(.70f, -2.45f)];
        try
        {
            foreach (var point in route) await WalkDeckTo(point);
            VoyagePatrol.SetMovement(Vector2.Zero);
            Require(Boat.ToLocal(Player.GlobalPosition).Y > .82f && Player.SupportingBody == Boat,
                "The player must reach the raised foredeck on foot.");
            await CheckWindlass();
            foreach (var point in route.Reverse().Skip(1)) await WalkDeckTo(point);
            var deckExit = Boat.ToLocal(Boat.DeckExit.GlobalPosition);
            await WalkDeckTo(new(deckExit.X, deckExit.Z));
        }
        finally { VoyagePatrol.SetMovement(Vector2.Zero); }
    }

    private async Task WalkDeckTo(Vector2 point)
    {
        const float arrival = .08f;
        const int legTicks = 120;
        for (int tick = 0; tick < legTicks; tick++)
        {
            var feet = Boat.ToLocal(Player.GlobalPosition);
            Require(Player.CurrentMedium == SurveyWalker.Medium.Land && feet.Y >= .36f,
                $"The player left the deck while walking to {point} from {feet}.");
            var remaining = point - new Vector2(feet.X, feet.Z);
            if (remaining.Length() < arrival) return;
            var local = Player.GlobalBasis.Inverse() * (Boat.GlobalBasis * new Vector3(remaining.X, 0, remaining.Y));
            VoyagePatrol.SetMovement(new Vector2(local.X, local.Z) * 3f);
            await Ticks(1);
        }
        throw new System.InvalidOperationException($"The player could not walk to {point} from {Boat.ToLocal(Player.GlobalPosition)}.");
    }

    private async Task CheckWalkingInteractions()
    {
        var diesel = Station.FindChildren("Checkout", "Marker3D", true, false).OfType<FacilityBench>()
            .Single(bench => bench.Test == FacilityBench.Equipment.Diesel);
        var stance = diesel.GetParent().GetParent().GetParent().GetNode<Node3D>("Operator");
        Player.PlaceVoyager(stance.GlobalPosition, stance.GlobalRotation.Y, 0f, Vector3.Zero);
        await AimAt(diesel.GlobalPosition);
        await Ticks(SettleTicks);
        var readout = Readout(diesel);
        Require(readout.Visible && readout.Text == diesel.Legend, "The diesel control must be reachable from its operating stance.");
        await CheckMenuBench(readout);
        await CheckDebugBench(readout);
        var away = (Player.Lens.GlobalPosition - diesel.GlobalPosition).Slide(Vector3.Up).Normalized();
        const float LookDistance = 10f;
        await AimAt(Player.Lens.GlobalPosition + away * LookDistance);
        await CheckEmptyInteraction();
        await AimAt(diesel.GlobalPosition);
        await CheckUnseenRelease();
        TapKey(Key.B);
        await Ticks(SettleTicks);
        Require(readout.Text == diesel.Legend, "The bearing key operated an on-foot workbench.");
        TapKey(Key.F);
        await Ticks(SettleTicks);
        Require(readout.Visible && readout.Text == PressureResult, "A fresh patrol press must operate the focused diesel bench.");
        await CheckBenchUnloads(diesel);
    }

    private async Task CheckMenuBench(Label3D readout)
    {
        TapKey(Key.Escape);
        try
        {
            SendKey(Key.F, true);
            await Ticks(HeldTicks);
            Require(readout.Text != PressureResult, "F escaped the menu and operated the diesel bench.");
            Require(!readout.Visible, "The diesel prompt remained active under the menu.");
            TapKey(Key.Escape);
            await Ticks(SettleTicks);
            Require(readout.Text != PressureResult, "Resuming triggered an interaction from the menu.");
        }
        finally
        {
            SendKey(Key.F, false);
            if (Game.GetNode<CanvasLayer>("PatrolBreak").Visible) TapKey(Key.Escape);
        }
    }

    private async Task CheckDebugBench(Label3D readout)
    {
        SendKey(Key.F, true);
        TapKey(Key.Quoteleft);
        try
        {
            await Ticks(SettleTicks);
            Require(Game.DebugConsole != null && !readout.Visible && readout.Text != PressureResult,
                "Debug capture left a bench prompt or executed its pending F press.");
            TapKey(Key.Quoteleft);
            await Ticks(SettleTicks);
            Require(readout.Visible && readout.Text != PressureResult, "Closing debug executed the held bench press.");
        }
        finally { SendKey(Key.F, false); }
    }

    private async Task CheckEmptyInteraction()
    {
        float fov = Player.Lens.Fov;
        SendKey(Key.F, true);
        try
        {
            await Ticks(HeldTicks);
            Require(Player.HeldMagnification == 1f && Mathf.IsEqualApprox(Player.Lens.Fov, fov),
                "Holding F without a target changed the field of view.");
            TapKey(Key.Escape);
            Require(Mathf.IsEqualApprox(Player.Lens.Fov, fov), "Pause changed the current field of view.");
            TapKey(Key.Escape);
            await Ticks(HeldTicks);
            Require(Player.HeldMagnification == 1f && Mathf.IsEqualApprox(Player.Lens.Fov, fov),
                "Resuming reacted to an F press without a target.");
        }
        finally { SendKey(Key.F, false); }
    }

    private async Task CheckUnseenRelease()
    {
        SendKey(Key.F, true);
        Player.CancelInteractions();
        Root.GuiDisableInput = true;
        try { SendKey(Key.F, false); }
        finally { Root.GuiDisableInput = false; }
        Player.ReconcileInteractionInput();
        await Ticks(SettleTicks);
    }

    private async Task CheckBenchUnloads(FacilityBench diesel)
    {
        var group = new Node3D { Name = "VerifyBenchFocus" };
        Station.AddChild(group);
        group.GlobalPosition = Player.Lens.GlobalPosition - Player.Lens.GlobalBasis.Z.Normalized();
        var spare = AddBench(group, "Backup", diesel.Sample);
        var winner = AddBench(group, "Aimed", diesel.Sample);
        var changes = new List<PatrolFocus>();
        await Ticks(SettleTicks);
        Require(Readout(winner).Visible && !Readout(spare).Visible, "Equal targets must select one bench by stable ID.");
        RequireFocus(PatrolInteractionKind.OperateBench, winner, ControlCatalog.Interact);
        Player.InteractionFocusChanged += changes.Add;
        try
        {
            await Ticks(SettleTicks);
            Require(changes.Count == 0, "An unchanged target must not publish another focus event.");
            SendKey(Key.F, true);
            winner.Free();
            Require(changes.Count == 1 && changes[0].Kind == PatrolInteractionKind.None, "A departing target must immediately clear its focus.");
            await Ticks(SettleTicks);
            Require(Readout(spare).Visible && Readout(spare).Text == spare.Legend, "An unloaded target redirected its held press.");
            RequireFocus(PatrolInteractionKind.OperateBench, spare, ControlCatalog.Interact);
        }
        finally
        {
            Player.InteractionFocusChanged -= changes.Add;
            SendKey(Key.F, false);
        }
        TapKey(Key.F);
        await Ticks(SettleTicks);
        Require(Readout(spare).Text == PressureResult, "The replacement bench did not accept a new press.");
        group.QueueFree();
    }

    private void RequireFocus(PatrolInteractionKind kind, Node3D target, string action)
    {
        var focus = Player.InteractionFocus;
        Require(focus.Kind == kind && focus.TargetId == target.GetInstanceId() && focus.Action.ToString() == action,
            $"Expected focus {kind} at {target.Name} using {action}, received {focus}.");
    }

    private static FacilityBench AddBench(Node3D parent, string name, AudioStream sample)
    {
        var light = new OmniLight3D();
        var bench = new FacilityBench { Name = name, Mechanism = light, Legend = name, Sample = sample };
        bench.AddChild(light);
        parent.AddChild(bench);
        return bench;
    }

    private static Label3D Readout(FacilityBench bench) => bench.GetChildren().OfType<Label3D>().Single();

    private async Task TapPad(JoyButton button)
    {
        SendPad(button, true);
        await Ticks(HeldTicks);
        SendPad(button, false);
        await Ticks(SettleTicks);
    }

    private async Task Ticks(int count)
    {
        for (int tick = 0; tick < count; tick++) await ToSignal(this, SignalName.PhysicsFrame);
    }

    private static void TapKey(Key key)
    {
        SendKey(key, true);
        SendKey(key, false);
    }

    private static void SendKey(Key key, bool pressed, bool echo = false)
    {
        using var input = new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = pressed, Echo = echo };
        Send(input);
    }

    private static void SendPad(JoyButton button, bool pressed)
    {
        using var input = new InputEventJoypadButton { ButtonIndex = button, Pressed = pressed };
        Send(input);
    }

    private static void Send(InputEvent input)
    {
        Input.ParseInputEvent(input);
        Input.FlushBufferedEvents();
    }
}
