using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class KeeperDeviceControlsTest : WatchStartupTest
{
    private const string Use = ControlCatalog.Interact, TuneBearing = "voyage_beacon";
    private const string LookRight = "patrol_look_right", LookUp = "patrol_look_up";
    private const float GripTolerance = .012f;
    private SurveyBoat Boat => Game.Voyage.Boat;

    protected override async Task RunTest()
    {
        await OpenFromStartup();
        TranslationServer.SetLocale("zh_CN");
        try
        {
            Require(Station.SetWeatherPreset(WeatherPreset.DeadCalm) == Error.Ok, "Cannot stage a calm deck.");
            var options = OS.GetCmdlineUserArgs();
            if (!options.Contains("--stations-only")) await CheckHelm();
            if (!options.Contains("--helm-only")) await CheckStations();
        }
        finally { await ClosePatrol(); }
        if (!OS.GetCmdlineUserArgs().Contains("--helm-only")) await CheckLadder();
        GD.Print("Keeper device controls passed.");
        Quit();
    }

    private async Task CheckHelm()
    {
        await EnterHelmFromDeck();
        var wheel = Boat.GetNode<Node3D>("Deck/Launch/SteeringWheel");
        var lever = ThrottleGripAnchor;
        var drive = Player.ReadHelm();
        Require(drive.LeversReleased && Mathf.IsZeroApprox(drive.Steering), "Helm input must start at neutral.");
        CheckRim(wheel);
        CheckAnchor(KeeperHand.Right, lever);
        await CheckPanelReleasesMouseGrip();
        CheckPanelTriggerOwnership();
        await CheckHelmPanel();
        await CheckAuxiliaryPanel();
        await CheckDeckGrips();
        await CheckHandDrive(wheel, lever);
        await CheckReceiverGrip(wheel, lever);
        await CheckWheelLock(wheel);
        await CheckMovingWheel(wheel);
        await Tap(Use);
        await FinishBoatTransfer();
        Require(!Player.Piloting, "After dismount the hand controls must be released.");
    }

    private async Task EnterHelmFromDeck()
    {
        const int DeckContactTicks = 6;
        const int GripSettleTicks = 35;
        VoyagePatrol.PlaceAtHelmApproach(Game);
        await Ticks(DeckContactTicks);
        SendInteractionKey(true);
        await Ticks(2);
        SendInteractionKey(false);
        await Ticks(2);
        Require(Player.Piloting && Player.PresentingBoatTransfer, "F must start the animated transfer from deck to helm.");
        await FinishBoatTransfer();
        await Ticks(GripSettleTicks);
    }

    private async Task CheckReceiverGrip(Node3D wheel, Node3D lever)
    {
        var receiver = Boat.BearingReceiver;
        Require(receiver.GetNodeOrNull("Tuner") == null, "The old clipping bearing tuner dial must be removed.");
        var callsign = receiver.GetNode<Label3D>("Callsign");
        string before = callsign.Text;
        await Tap(TuneBearing);
        await Ticks(8);
        Require(callsign.Text != before, "Pressing the bearing action must still cycle the receiver callsign.");
        CheckRim(wheel);
        CheckAnchor(KeeperHand.Right, lever);
    }

    private async Task CheckMovingWheel(Node3D wheel)
    {
        Boat.SetAnchor(false);
        Require(Boat.Mooring == BoatMooring.Free, "Raise the anchor before checking the moving helm.");
        var rig = Player.GetNode<Skeleton3D>("Keeper/Model/Skeleton3D");
        var throttle = new ThrottleGripProbe(rig, ThrottleGripAnchor);
        rig.SkeletonUpdated += throttle.Observe;
        Input.ActionPress("survey_forward");
        try
        {
            await CheckWheelLock(wheel);
            Require(Boat.VelocityXZ.Length() > .5f, "The helm check must include a moving hull.");
        }
        finally
        {
            Input.ActionRelease("survey_forward");
            rig.SkeletonUpdated -= throttle.Observe;
        }
        throttle.RequireStable("underway");
        await CheckRunningPanel();
    }

    private async Task CheckRunningPanel()
    {
        float held = Boat.LeverDemand;
        PanelKey(true);
        await Ticks(24);
        Require(Boat.Telemetry.Throttle > .5f && Mathf.IsEqualApprox(Boat.LeverDemand, held),
            "Releasing W and opening the panel must retain the cruising lever position and propulsion.");
        ClickPanel(await InspectRow(HelmButton.Engine, "关闭发动机"));
        await Ticks(70);
        Require(Boat.Engine.Mode == BoatEngineMode.Off && Boat.Telemetry.Throttle == 0f && Mathf.Abs(Boat.LeverPosition) < .001f,
            $"The engine button left {Boat.Engine.Mode}, throttle={Boat.Telemetry.Throttle:F3}, lever={Boat.LeverPosition:F3}.");
        PanelKey(false);
    }

    private async Task CheckHandDrive(Node3D wheel, Node3D lever)
    {
        var idleWheel = wheel.Basis;
        var idleLever = lever.GetParent<Node3D>().Basis;
        SendButton(MouseButton.Left, true);
        Require(Player.ReadHelm().WheelTarget == Boat.WheelPosition, "A fresh wheel grab must start at the logical angle.");
        SendButton(MouseButton.Right, true);
        Input.ActionPress(LookRight);
        Input.ActionPress(LookUp);
        try { await Ticks(28); }
        finally { Input.ActionRelease(LookRight); Input.ActionRelease(LookUp); }
        var moved = Player.ReadHelm();
        Require(moved.Steering == 0f && moved.WheelTarget > .25f && moved.LeverTarget > .25f,
            $"Dragging the held wheel and lever gave {moved}.");
        Require(!idleWheel.IsEqualApprox(wheel.Basis) && !idleLever.IsEqualApprox(lever.GetParent<Node3D>().Basis),
            "Helm drag must move both physical controls at anchor.");
        CheckRim(wheel);
        CheckAnchor(KeeperHand.Right, lever);
        Input.ActionPress("survey_left");
        try { Require(Player.ReadHelm().Steering < -.9f, "The normal helm axis must be available during a mouse grab."); }
        finally { Input.ActionRelease("survey_left"); }
        Require(Player.ReadHelm().WheelTarget == moved.WheelTarget, "Releasing the axis must restore the retained mouse target.");
        Player.CancelInteractions();
        await Ticks(3);
        Require(Player.ReadHelm() == default, "Cancelling left an active throttle or steering grab.");
        SendButton(MouseButton.Left, false);
        SendButton(MouseButton.Right, false);
    }

    private void CheckRim(Node3D wheel)
    {
        Require(Player.TryGetDeviceHand(KeeperHand.Left, out var contact), "Left hand did not reach the launch wheel.");
        var local = wheel.GetGlobalTransformInterpolated().AffineInverse() * contact.WorldPalm.Origin;
        Require(Mathf.Abs(local.Z) < .003f && Mathf.Abs(local.Length() - .184f) < .003f,
            $"Left grip {local} is off the wooden rim.");
    }

    private async Task CheckWheelLock(Node3D wheel)
    {
        await Ticks(45);
        var rig = Player.GetNode<Skeleton3D>("Keeper/Model/Skeleton3D");
        int wrist = rig.FindBone("HandL");
        var socket = KeeperArmSolver.SocketOffset(KeeperHand.Left);
        var anchor = wheel.GetGlobalTransformInterpolated().AffineInverse() * Boat.HelmContact(KeeperHand.Left).WorldPalm.Origin;
        float maxError = 0;
        int samples = 0;
        void Measure()
        {
            var palm = rig.GetGlobalTransformInterpolated() * (rig.GetBoneGlobalPose(wrist) * socket);
            var wheelSpace = wheel.GetGlobalTransformInterpolated().AffineInverse() * palm;
            maxError = Mathf.Max(maxError, wheelSpace.DistanceTo(anchor));
            samples++;
        }
        rig.SkeletonUpdated += Measure;
        try
        {
            await HoldSteering("survey_left");
            await HoldSteering("survey_right");
            await Ticks(45);
        }
        finally { rig.SkeletonUpdated -= Measure; }
        GD.Print($"Helm sweep and release: {samples} rendered skeleton samples, max palm drift {maxError * 1000:F1} mm.");
        Require(samples > 40 && maxError < .004f, "The posed glove slipped on its original point on the wheel.");
    }

    private async Task HoldSteering(string action)
    {
        Input.ActionPress(action);
        try { await Ticks(155); }
        finally { Input.ActionRelease(action); }
    }

    private void CheckAnchor(KeeperHand hand, Node3D marker)
    {
        Require(Player.TryGetDeviceHand(hand, out var contact), $"No reachable {hand} grip for {marker.GetPath()}.");
        float error = contact.WorldPalm.Origin.DistanceTo(marker.GetGlobalTransformInterpolated().Origin);
        Require(error < GripTolerance, $"{hand} grip missed {marker.GetPath()} by {error:F3} m.");
    }

    private static string StancePath(FacilityBench bench) => bench.Test switch
    {
        FacilityBench.Equipment.Diesel => "../../../Operator",
        FacilityBench.Equipment.SoundingLine => "../../Operator",
        FacilityBench.Equipment.Mast => "../MastOperator",
        FacilityBench.Equipment.Reflector => "../AcousticOperator",
        FacilityBench.Equipment.Recorder => "../../Operator",
        _ => throw new ArgumentOutOfRangeException(nameof(bench))
    };

    private async Task Visit(FacilityBench bench, float lateralOffset = 0f, float standBack = 0f)
    {
        var feet = bench.GetNode<Marker3D>(StancePath(bench)).GlobalPosition;
        var towardsBench = (bench.GlobalPosition - feet).Slide(Vector3.Up).Normalized();
        feet += towardsBench.Cross(Vector3.Up) * lateralOffset - towardsBench * standBack;
        var direction = (bench.GlobalPosition - feet - Vector3.Up * SurveyWalker.EyeHeight).Normalized();
        Player.PlaceVoyager(feet, Mathf.Atan2(-direction.X, -direction.Z), Mathf.Asin(direction.Y), Vector3.Zero);
        await Ticks(12);
        var readout = bench.GetChildren().OfType<Label3D>().Single();
        Require(readout.Visible, $"{bench.Test} is not focused from its authored operator position.");
    }

    private async Task CheckStations()
    {
        await WaitForStationFacilities();
        var benches = Station.FindChildren("*", "Marker3D", true, false).OfType<FacilityBench>().ToArray();
        Require(benches.Select(b => b.Test).Distinct().Count() == 5, "Expected all five station controls.");
        foreach (var bench in benches)
        {
            await Visit(bench);
            SendAction(Use, true);
            await Ticks(35);
            var left = Player.TryGetDeviceHand(KeeperHand.Left, out _);
            var right = Player.TryGetDeviceHand(KeeperHand.Right, out _);
            Require(left != right, $"{bench.Test} must reserve exactly one reachable hand (L={left}, R={right}).");
            CheckAnchor(left ? KeeperHand.Left : KeeperHand.Right, bench.GetNode<Node3D>("Control/Travel/Grip"));
            var hand = left ? KeeperHand.Left : KeeperHand.Right;
            if (Player.TryGetDeviceHand(hand, out var contact) && contact.Grip == KeeperGrip.Pinch)
                await KeeperHandCloseup.Capture(this, Player, hand, $"bench-{bench.Test}");
            Player.CancelInteractions();
            SendAction(Use, false);
            await Ticks(4);
        }
        await CheckStationWrists(benches);
        var diesel = benches.Single(b => b.Test == FacilityBench.Equipment.Diesel);
        await Visit(diesel);
        await CheckDetent(diesel);
        CheckPorchGrip();
    }

    private async Task WaitForStationFacilities()
    {
        const ulong DeadlineMilliseconds = 20_000;
        Station.RequestFacility(WindowStationRegions.SummitPath);
        Station.RequestFacility(WindowStationRegions.InstrumentsPath);
        ulong start = Time.GetTicksMsec();
        while (Station.Beacon == null || Station.GetNodeOrNull<Instruments>(WindowStationRegions.InstrumentsPath) == null)
        {
            if (Time.GetTicksMsec() - start >= DeadlineMilliseconds)
                throw new TimeoutException("The instrument and summit fixtures did not stream.");
            await ToSignal(this, SignalName.PhysicsFrame);
        }
    }

    private void CheckPorchGrip()
    {
        var door = Station.RequireFixture<PorchPressureDoor>("lighthouse_porch_door");
        var wheel = door.GetNode<CollisionShape3D>("Wheel");
        var lever = door.PalmContact(KeeperHand.Right, door.ToGlobal(Vector3.Back));
        var local = wheel.GetGlobalTransformInterpolated().AffineInverse() * lever.WorldPalm.Origin;
        Vector3 half = ((BoxShape3D)wheel.Shape).Size * .5f;
        Require(lever.Grip == KeeperGrip.Cylinder && local.Abs().Clamp(Vector3.Zero, half).IsEqualApprox(local.Abs()),
            $"The windward contact is outside the actual wheel collider: {local}.");
        var push = door.PalmContact(KeeperHand.Left, door.ToGlobal(Vector3.Forward));
        var back = door.GetGlobalTransformInterpolated().AffineInverse() * push.WorldPalm.Origin;
        Require(push.Grip == KeeperGrip.Palm && back.Z < 0, "The opposite side must plant the palm on the door leaf.");
    }

    private async Task CheckLadder()
    {
        var gym = GD.Load<PackedScene>("res://game/gym/3C_Metrics_Gym.tscn").Instantiate<TraversalGym>();
        Root.AddChild(gym);
        var actor = gym.GetNode<PatrolPlayer>("Player");
        actor.SpawnAt(gym.GetNode<Marker3D>("Markers/LadderBottom"));
        await Ticks(12);
        SendInteractionKey(true);
        await Ticks(2);
        SendInteractionKey(false);
        await Ticks(30);
        Require(actor.CurrentMovement == PatrolPlayer.Movement.Climbing, "Gym player did not engage the ladder.");
        using var inspection = new InputEventKey { Keycode = Key.Tab, PhysicalKeycode = Key.Tab, Pressed = true };
        Root.PushInput(inspection);
        Require(!actor.InspectingHooks, "The keeper inspected the chest while climbing the ladder.");
        inspection.Pressed = false;
        Root.PushInput(inspection);
        var ladder = gym.GetNode<PatrolLadder>("MaintenanceLadder");
        await ClimbOneStep(actor, ladder);
        gym.QueueFree();
        await ToSignal(gym, Node.SignalName.TreeExited);
    }

    private async Task ClimbOneStep(PatrolPlayer actor, PatrolLadder ladder)
    {
        var start = ladder.ToLocal(actor.GlobalPosition).Y;
        bool leftPlanted = false, rightPlanted = false;
        Input.ActionPress("survey_forward");
        try
        {
            for (int i = 0; i < 45; i++)
            {
                await Ticks(1);
                leftPlanted |= HasRung(actor, ladder, KeeperHand.Left);
                rightPlanted |= HasRung(actor, ladder, KeeperHand.Right);
            }
        }
        finally { Input.ActionRelease("survey_forward"); }
        Require(ladder.ToLocal(actor.GlobalPosition).Y > start + ladder.RungSpacing && leftPlanted && rightPlanted,
            "Both moving hands must plant inside real rung collision during the ascent.");
    }

    private static bool HasRung(PatrolPlayer actor, PatrolLadder ladder, KeeperHand hand)
    {
        if (!actor.TryGetDeviceHand(hand, out var contact) || contact.Grip != KeeperGrip.Cylinder) return false;
        var p = ladder.ToLocal(contact.WorldPalm.Origin);
        if (Mathf.Abs(p.Y / ladder.RungSpacing - Mathf.Round(p.Y / ladder.RungSpacing)) > .03f) return false;
        using var query = new PhysicsPointQueryParameters3D { Position = contact.WorldPalm.Origin, CollisionMask = actor.CollisionMask };
        return actor.GetWorld3D().DirectSpaceState.IntersectPoint(query, 1).Count > 0;
    }

    private async Task CheckDetent(FacilityBench bench)
    {
        var readout = bench.GetChildren().OfType<Label3D>().Single();
        SendAction(Use, true);
        await Ticks(4);
        bool usingLeft = Player.TryGetDeviceHand(KeeperHand.Left, out _);
        await Drag(3);
        Require(readout.Text == bench.Legend, "An attempt below the notch operated the mechanism.");
        Player.CancelInteractions();
        SendAction(Use, false);
        await Ticks(6);
        Require(readout.Text == bench.Legend, "Cancelling an incomplete drag fired a tap.");
        await CheckMagnifiedDetent(bench, readout, usingLeft ? KeeperHand.Right : KeeperHand.Left);
        await Ticks(90);
        Require(readout.Text == bench.Legend, "A held grip repeated the oil pressure test.");
        SendAction(Use, false);
        await Ticks(5);
        Require(readout.Text == bench.Legend, "Releasing after the detent fired a second test.");
        await Ticks(60);
    }

    private async Task CheckMagnifiedDetent(FacilityBench bench, Label3D readout, KeeperHand scopeHand)
    {
        var hands = Player.Hands;
        var scope = (TelescopeItem)hands.Unhook(ChestHook.MiddleLeft);
        hands.Equip(scopeHand, scope)?.Free();
        string action = scopeHand == KeeperHand.Left ? "keeper_use_left" : "keeper_use_right";
        SendAction(action, true);
        await Ticks(35);
        try
        {
            Require(scope.Magnification == 6f, "The scope must be raised before checking optical gating.");
            SendAction(Use, true);
            await Ticks(6);
            Require(!HasBenchHand() && readout.Text == bench.Legend, "Raised optics must block starting a bench grip.");
        }
        finally
        {
            SendAction(Use, false);
            SendAction(action, false);
        }
        await Ticks(35);
        SendAction(Use, true);
        await Ticks(6);
        await Drag(28);
        Require(HasBenchHand() && readout.Text != bench.Legend, "Dragging through the oil-pressure detent did not operate the mechanism.");
    }

    private async Task Drag(int ticks)
    {
        Input.ActionPress(LookRight);
        try { await Ticks(ticks); }
        finally { Input.ActionRelease(LookRight); }
    }

    private async Task Ticks(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(this, SignalName.PhysicsFrame);
    }

    private static void SendAction(string action, bool pressed)
    {
        using var ev = new InputEventAction { Action = action, Pressed = pressed };
        Input.ParseInputEvent(ev);
        Input.FlushBufferedEvents();
    }

    private static void SendInteractionKey(bool pressed)
    {
        using var key = new InputEventKey { PhysicalKeycode = Key.F, Keycode = Key.F, Pressed = pressed };
        Input.ParseInputEvent(key);
        Input.FlushBufferedEvents();
    }

    private static void SendButton(MouseButton button, bool pressed)
    {
        using var ev = new InputEventMouseButton { ButtonIndex = button, Pressed = pressed };
        Input.ParseInputEvent(ev);
        Input.FlushBufferedEvents();
    }
}
