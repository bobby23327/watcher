using Godot;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

public partial class WatchPlayerInteractionTest : WatchStartupTest
{
    private const int SettleTicks = 6;
    private const int HeldTicks = 24;
    private const float DeckTolerance = 0.7f;
    private const float LadderSideOffset = 0.58f;
    private const float SwimmingDepth = SurveyWalker.WaterlineAtChest + 0.16f;
    private const string PressureResult = "油压正常";
    private readonly bool _captureTransfer = OS.GetCmdlineUserArgs().Contains("--capture-transfer");
    private readonly HashSet<KeeperBoatAction> _captures = [];
    private SurveyBoat Boat => Game.Voyage.Boat;
    private Control Reticle => Game.GetNode<Control>("Storm/Interaction/Observation/Reticle");
    private CanvasLayer VoyagePrompts => Game.Voyage.GetNode<CanvasLayer>("VoyagePrompts");
    private Label VoyageHint => VoyagePrompts.GetChildren().OfType<Label>().Single();

    protected override async Task RunTest()
    {
        await OpenFromStartup();
        var args = OS.GetCmdlineUserArgs();
        try
        {
            Require(Station.SetWeatherPreset(WeatherPreset.DeadCalm) == Error.Ok, "Cannot select calm interaction conditions.");
            if (!args.Contains("--bench-only"))
            {
                await CheckHeldBoarding();
                await CheckHelmAndQuay();
                await MoveBoatToOpenWater();
                await CheckLadder(Boat.PortLadder, Vector3.Left);
                await CheckForedeckPassage();
                await CheckLadder(Boat.StarboardLadder, Vector3.Right);
            }
            if (!args.Contains("--boarding-only")) await CheckWalkingInteractions();
        }
        finally { await ClosePatrol(); }
        GD.Print("F5 interaction holds and menu ownership passed.");
        Quit();
    }

    private async Task CheckHeldBoarding()
    {
        await Ticks(SettleTicks);
        var boarding = Game.Voyage.InteractionChoices().Use;
        Require(boarding.Kind == PatrolInteractionKind.Board, "The berth must offer boarding.");
        await AimAt(boarding.Target.GlobalPosition);
        await Ticks(SettleTicks);
        RequireFocus(PatrolInteractionKind.Board, boarding.Target, "patrol_interact");
        float fov = Player.Lens.Fov;
        var eye = BoatViewPoint(Player.Lens);
        SendKey(Key.E, true);
        try
        {
            await Ticks(2);
            await CheckBoatTransfer(KeeperBoatAction.BoardQuay, eye);
            await Ticks(HeldTicks);
            Require(!Player.Piloting && Player.GlobalPosition.DistanceTo(Boat.DeckExit.GlobalPosition) < DeckTolerance,
                "One E press from the F5 berth must land on deck.");
            Require(!Reticle.Visible && Mathf.IsEqualApprox(Player.Lens.Fov, fov),
                $"Holding E after boarding also raised binoculars. FOV {Player.Lens.Fov:F2} vs {fov:F2}.");
            await CheckBoardingAliases();
        }
        finally { SendKey(Key.E, false); }
    }

    private async Task CheckBoardingAliases()
    {
        SendKey(Key.E, true, echo: true);
        SendPad(JoyButton.X, true);
        try
        {
            await Ticks(SettleTicks);
            Require(!Player.Piloting && !Reticle.Visible, "An echo or second device repeated the held E action.");
            SendKey(Key.E, false);
            SendKey(Key.E, true);
            await Ticks(SettleTicks);
            Require(!Player.Piloting && !Reticle.Visible, "Releasing E rearmed the held controller binding.");
        }
        finally { SendPad(JoyButton.X, false); }
    }

    private async Task CheckHelmAndQuay()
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
        Require(Player.Piloting && !Reticle.Visible, "The controller must take the helm once.");
        Require(Player.InteractionFocus.Kind == PatrolInteractionKind.None && VoyageHint.Text.Length == 0,
            "The seated helm must have no persistent prompt.");
        await CheckHelmEquipment();
        await CheckHeldHelmKey(expectedPiloting: false);
        await AimAt(Boat.Seat.GlobalPosition);
        await Ticks(SettleTicks);
        await CheckHeldHelmKey(expectedPiloting: true);
        await CheckHeldHelmKey(expectedPiloting: false);
        var dock = Game.Voyage.Chart.HomeBerth.Land;
        await AimAt(dock);
        await Ticks(SettleTicks);
        RequireFocus(PatrolInteractionKind.StepAshore, Boat, "patrol_interact");
        TapKey(Key.E);
        await Ticks(SettleTicks);
        Require(Player.GlobalPosition.DistanceTo(dock) < DeckTolerance && !Reticle.Visible, "E did not land at the quay.");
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
            Require(!Reticle.Visible && Mathf.IsEqualApprox(Player.Lens.Fov, fov),
                $"A held E raised binoculars at the helm transition. FOV {Player.Lens.Fov:F2} vs {fov:F2}.");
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
        Player.ShowButtonHints = false;
        TapKey(Key.R);
        await Ticks(SettleTicks);
        Require(Boat.Mooring == BoatMooring.Tied && VoyageHint.Text.Contains("无法下锚"), "R bypassed the tied hull's anchor rule.");
        CheckCaptureSuppression();
        Player.ShowButtonHints = true;
        TapKey(Key.T);
        await Ticks(SettleTicks);
        Require(Boat.Mooring == BoatMooring.Free, "T failed to release the lines.");
        TapKey(Key.T);
        await Ticks(SettleTicks);
        Require(Boat.Mooring == BoatMooring.Tied, "T failed to tie at the berth.");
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

    private async Task CheckLadder(Marker3D ladder, Vector3 outward)
    {
        var feet = ladder.GlobalPosition + (Boat.GlobalBasis * outward) * LadderSideOffset;
        feet.Y = Station.SeaHeightAt(new(feet.X, feet.Z)) - SwimmingDepth;
        Player.PlaceVoyager(feet, Boat.GlobalRotation.Y, 0f, Vector3.Zero);
        await AimAt(ladder.GlobalPosition);
        await Ticks(SettleTicks);
        var use = Game.Voyage.InteractionChoices().Use;
        Require(Player.CurrentMedium != SurveyWalker.Medium.Land && use.Kind == PatrolInteractionKind.Board && use.Target == ladder,
            $"A swimmer beside {ladder.Name} must be offered that ladder. Medium {Player.CurrentMedium}.");
        RequireFocus(PatrolInteractionKind.Board, ladder, "patrol_interact");
        await TapBoatTransfer(KeeperBoatAction.BoardLadder);
        Require(Player.GlobalPosition.DistanceTo(Boat.DeckExit.GlobalPosition) < DeckTolerance && !Reticle.Visible,
            $"The controller did not return the swimmer to the deck via {ladder.Name}.");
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
        var keeper = Player.GetNode<KeeperBody>("Keeper");
        var previous = BoatViewPoint(Player.Lens);
        float peak = previous.DistanceTo(startEye);
        int frames = 0, peakFrame = 0, deadline = Engine.PhysicsTicksPerSecond * 4;
        while (Player.PresentingBoatTransfer && frames++ < deadline)
        {
            await Ticks(1);
            if (_captureTransfer && Player.PresentingBoatTransfer && Player.BoatTransfer.Progress(1f) >= .53f && _captures.Add(action))
                await CaptureTransfer(action);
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

    private async Task CaptureTransfer(KeeperBoatAction action)
    {
        Require(RenderingServer.GetRenderingDevice() != null, "Boat transfer capture requires Forward+.");
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var frame = SdrReferenceCapture.Read(Root);
        if (frame.SavePng($"res://.godot/keeper-boat-{action}.png") != Error.Ok)
            throw new InvalidOperationException($"Could not capture {action}.");
    }

    private Vector3 BoatViewPoint(Node3D node) => Boat.GetGlobalTransformInterpolated().AffineInverse()
        * node.GetGlobalTransformInterpolated().Origin;

    private async Task CheckForedeckPassage()
    {
        Vector2[] route = [new(.98f, .25f), new(.98f, -1.10f), new(.82f, -1.90f), new(.70f, -2.45f)];
        try
        {
            foreach (var point in route) await WalkDeckTo(point);
            Require(Boat.ToLocal(Player.GlobalPosition).Y > .82f && Player.SupportingBody == Boat,
                "The player must reach the raised foredeck on foot.");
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
        await CheckObservationCancel();
        await CheckUnseenRelease();
        TapKey(Key.B);
        await Ticks(SettleTicks);
        Require(readout.Visible && readout.Text == PressureResult, "A fresh patrol press must operate the focused diesel bench.");
        await CheckBenchUnloads(diesel);
    }

    private async Task CheckMenuBench(Label3D readout)
    {
        TapKey(Key.Escape);
        try
        {
            SendKey(Key.B, true);
            await Ticks(HeldTicks);
            Require(readout.Text != PressureResult, "B escaped the menu and operated the diesel bench.");
            Require(!readout.Visible, "The diesel prompt remained active under the menu.");
            TapKey(Key.Escape);
            await Ticks(SettleTicks);
            Require(readout.Text != PressureResult, "Resuming triggered a B press from the menu.");
        }
        finally
        {
            SendKey(Key.B, false);
            if (Game.GetNode<CanvasLayer>("PatrolBreak").Visible) TapKey(Key.Escape);
        }
    }

    private async Task CheckDebugBench(Label3D readout)
    {
        SendKey(Key.B, true);
        TapKey(Key.Quoteleft);
        try
        {
            await Ticks(SettleTicks);
            Require(Game.DebugConsole != null && !readout.Visible && readout.Text != PressureResult,
                "Debug capture left a bench prompt or executed its pending B press.");
            TapKey(Key.Quoteleft);
            await Ticks(SettleTicks);
            Require(readout.Visible && readout.Text != PressureResult, "Closing debug executed the held bench press.");
        }
        finally { SendKey(Key.B, false); }
    }

    private async Task CheckObservationCancel()
    {
        float fov = Player.Lens.Fov;
        SendKey(Key.E, true);
        try
        {
            await Ticks(HeldTicks);
            Require(Reticle.Visible && Player.Lens.Fov < fov * 0.5f, "A held E without a target must raise the binoculars.");
            Require(Player.InteractionFocus.Kind == PatrolInteractionKind.None, "The binoculars do not add a target hint.");
            TapKey(Key.Escape);
            Require(!Reticle.Visible && Mathf.IsEqualApprox(Player.Lens.Fov, fov), "The menu must immediately restore the normal view.");
            TapKey(Key.Escape);
            await Ticks(HeldTicks);
            Require(!Reticle.Visible && Mathf.IsEqualApprox(Player.Lens.Fov, fov), "Resuming reused the held observation.");
        }
        finally { SendKey(Key.E, false); }
    }

    private async Task CheckUnseenRelease()
    {
        SendKey(Key.E, true);
        await Ticks(HeldTicks);
        Require(Reticle.Visible, "The focus-loss fixture did not start a hold.");
        Player.CancelInteractions();
        Root.GuiDisableInput = true;
        try { SendKey(Key.E, false); }
        finally { Root.GuiDisableInput = false; }
        Player.ReconcileInteractionInput();
        await Ticks(SettleTicks);
        SendKey(Key.E, true);
        try
        {
            await Ticks(HeldTicks);
            Require(Reticle.Visible, "An E release outside the viewport blocked the next press.");
        }
        finally { SendKey(Key.E, false); }
        await Ticks(HeldTicks);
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
        RequireFocus(PatrolInteractionKind.OperateBench, winner, "voyage_beacon");
        Player.InteractionFocusChanged += changes.Add;
        try
        {
            await Ticks(SettleTicks);
            Require(changes.Count == 0, "An unchanged target must not publish another focus event.");
            SendKey(Key.B, true);
            winner.Free();
            Require(changes.Count == 1 && changes[0].Kind == PatrolInteractionKind.None, "A departing target must immediately clear its focus.");
            await Ticks(SettleTicks);
            Require(Readout(spare).Visible && Readout(spare).Text == spare.Legend, "An unloaded target redirected its held press.");
            RequireFocus(PatrolInteractionKind.OperateBench, spare, "voyage_beacon");
        }
        finally
        {
            Player.InteractionFocusChanged -= changes.Add;
            SendKey(Key.B, false);
        }
        TapKey(Key.B);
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
