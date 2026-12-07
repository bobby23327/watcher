using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class KeeperInteractionRegressionTest : WatchStartupTest
{
    private const int FirstPad = 1, SecondPad = 2;
    private const int SettleTicks = 12;
    private const string PressureResult = "油压正常";
    private const string DieselPath = "Harbour/DieselStation/Powerhouse/ServiceDoor/Checkout";
    private const string CantileverPath = "Harbour/HydrophoneCantilever";
    private KeeperHands Hands => Player.Hands;

    protected override async Task RunTest()
    {
        await OpenFromStartup();
        try
        {
            Require(Station.SetWeatherPreset(WeatherPreset.DeadCalm) == Error.Ok, "Cannot stage calm patrol weather.");
            await Until(() => Game.Voyage.AllowsHandInput, "The patrol never enabled hand input.");
            var diesel = Station.GetNode<FacilityBench>(DieselPath);
            await StandFacing(diesel.GetNode<Marker3D>("../../../Operator").GlobalPosition, diesel.GlobalPosition);
            await CheckBenchLegend(diesel);
            await CheckControllerDisconnect(diesel);
            await CheckRaisedTelescope(diesel);
            await CheckDieselValidation(diesel);
            await CheckRecorderWall();
            await CheckHydrophone();
            await CheckBeltLantern();
            await CheckSpikeStrike();
            await CheckSimultaneousDrops();
        }
        finally { await ClosePatrol(); }
        GD.Print("Keeper interaction regressions passed for bench sightlines and input, diesel validation, hydrophone, lantern, strike, and drops.");
        Quit();
    }

    private async Task CheckBenchLegend(FacilityBench bench)
    {
        var label = Readout(bench);
        SendKey(Key.F, false);
        Require(label.Visible && label.Text.StartsWith("F · ", StringComparison.Ordinal), "Diesel needs the active keyboard binding.");
        using var pad = new InputEventJoypadMotion { Device = FirstPad, Axis = JoyAxis.RightX, AxisValue = .4f };
        Player.ReceiveInteractionInput(pad, true);
        await Ticks(2);
        Require(label.Text.StartsWith("X · ", StringComparison.Ordinal), "The visible legend did not switch to the gamepad.");
        SendKey(Key.H, true);
        SendKey(Key.H, false);
        await Ticks(2);
        Require(label.Text.StartsWith("F · ", StringComparison.Ordinal), "The visible legend did not switch back to the keyboard.");
        var before = ControlBindings.Capture();
        var slot = ControlBindings.KeyboardInteraction;
        var proposal = (BindingProposal.Available)before.Propose(slot, ControlBinding.Keyboard(Key.G));
        ControlBindingRuntime.Apply(proposal.Bindings);
        try
        {
            await Ticks(2);
            Require(label.Text.StartsWith("G · ", StringComparison.Ordinal), "The visible legend did not refresh after rebinding.");
        }
        finally { ControlBindingRuntime.Apply(before); }
    }

    private async Task CheckControllerDisconnect(FacilityBench bench)
    {
        SendPad(FirstPad, true);
        await Until(HasBenchContact, "The first controller did not grip the bench.");
        SendPad(SecondPad, true);
        Disconnect(FirstPad);
        await Ticks(2);
        Require(HasBenchContact(), "Disconnecting one controller cleared another controller's grip.");
        Disconnect(SecondPad);
        await Ticks(2);
        Require(!HasBenchContact() && Readout(bench).Text == bench.Legend, "Disconnecting the last controller did not cancel the grip.");

        SendPad(SecondPad, true);
        Disconnect(SecondPad);
        await Ticks(2);
        Require(!HasBenchContact() && Readout(bench).Text == bench.Legend, "A disconnected controller executed a queued press.");
    }

    private async Task CheckRaisedTelescope(FacilityBench bench)
    {
        Hands.TransferAtHook(KeeperHand.Left, ChestHook.MiddleLeft);
        var scope = (TelescopeItem)Hands.GetHeld(KeeperHand.Left);
        SendPad(FirstPad, true);
        SendAction(ControlCatalog.UseLeft, true);
        await Until(() => scope.Raise > .98f, "The telescope did not raise.");
        Require(!HasBenchContact() && !Readout(bench).Visible, "A press queued before raising still engaged the bench.");

        SendPad(FirstPad, false);
        SendPad(SecondPad, true);
        SendKey(Key.F, true);
        await Ticks(SettleTicks);
        SendKey(Key.F, false);
        SendPad(SecondPad, false);
        await Ticks(2);
        Require(Readout(bench).Text == bench.Legend && !HasBenchContact(), "Interaction input operated the bench through raised optics.");
        SendAction(ControlCatalog.UseLeft, false);
        await Until(() => scope.Raise == 0f && Readout(bench).Visible, "Lowering the telescope did not restore bench focus.");
        Hands.TransferAtHook(KeeperHand.Left, ChestHook.MiddleLeft);
        SendPad(SecondPad, true);
        await Until(HasBenchContact, "A fresh controller press did not reacquire the bench after the telescope lowered.");
        Disconnect(SecondPad);
    }

    private async Task CheckDieselValidation(FacilityBench bench)
    {
        int attempts = 0, operated = 0;
        bench.ValidateOperation = () => ++attempts > 2;
        bench.Operated += _ => operated++;
        var light = (Light3D)bench.Mechanism;
        float idleEnergy = light.LightEnergy;
        bench.Operate();
        bench.BeginGrip();
        bench.Drag(1f);
        bench.EndGrip(cancelled: false);
        await Ticks(2);
        Require(attempts == 2 && operated == 0 && light.LightEnergy == idleEnergy && Readout(bench).Text == bench.Legend,
            "A rejected diesel attempt still published success or retried on release.");
        Require(!bench.GetChildren().OfType<AudioStreamPlayer3D>().Single().Playing, "A rejected diesel attempt played confirmation audio.");
        await Tap(ControlCatalog.Interact);
        Require(attempts == 3 && operated == 1 && light.LightEnergy > idleEnergy && Readout(bench).Text == PressureResult,
            "An accepted diesel attempt did not complete exactly once immediately after rejection.");
        bench.ValidateOperation = null;
    }

    private async Task CheckRecorderWall()
    {
        string shelterPath = $"{WindowStationRegions.InstrumentsPath}/WeatherShelter";
        Station.RequestFacility(WindowStationRegions.InstrumentsPath);
        await Until(() => Station.HasNode(shelterPath), "The weather shelter did not stream.");
        var shelter = Station.GetNode<Node3D>(shelterPath);
        var recorder = shelter.GetNode<FacilityBench>("ScopeWindow/RecorderTest");
        await StandFacing(shelter.ToGlobal(new(.3f, .03f, -3.05f)), recorder.GlobalPosition);
        Require(Player.Lens.GlobalPosition.DistanceTo(recorder.GlobalPosition) < 2.65f && !recorder.CanOperateFrom(Player),
            "The recorder test must be within reach behind the real shelter wall.");
        await Tap(ControlCatalog.Interact);
        Require(!Readout(recorder).Visible && Readout(recorder).Text == recorder.Legend, "The rear wall offered or accepted operation.");
        await StandFacing(shelter.GetNode<Marker3D>("Operator").GlobalPosition, recorder.GlobalPosition);
        Require(Readout(recorder).Visible, "The recorder was blocked from its indoor operator stance.");
        await Tap(ControlCatalog.Interact);
        Require(Readout(recorder).Text != recorder.Legend, "The recorder did not operate inside the shelter.");
    }

    private async Task CheckHydrophone()
    {
        var bench = Station.GetNode<FacilityBench>($"{CantileverPath}/HydrophoneWinch/Checkout");
        var pickup = bench.Mechanism.GetNode<MeshInstance3D>("DepthMarks/Pickup");
        float halfHeight = ((CapsuleMesh)pickup.Mesh).Height / 2f;
        var aboveBed = new Vector3(pickup.GlobalPosition.X, .2f, pickup.GlobalPosition.Z);
        using var ray = PhysicsRayQueryParameters3D.Create(aboveBed, aboveBed + Vector3.Down * 3f, Player.CollisionMask);
        using var floor = Player.GetWorld3D().DirectSpaceState.IntersectRay(ray);
        Require(floor.Count > 0 && floor["collider"].AsGodotObject() is Node { Name: var name } && name == "WalkableBed",
            "The hydrophone must hang above the surveyed bed.");
        float bedY = floor["position"].AsVector3().Y;
        float lowerY = pickup.ToGlobal(Vector3.Down * halfHeight).Y;
        Require(lowerY - bedY is > .05f and < .2f, $"Lowered hydrophone bottom {lowerY:F3} m, seabed {bedY:F3} m.");
        bench.Operate();
        float raisedY = pickup.ToGlobal(Vector3.Down * halfHeight).Y;
        Require(raisedY - lowerY > 2f, "The raised hydrophone did not lift clear of the lowered sounding position.");
        GD.Print($"Hydrophone bottom {lowerY:F3} m lowered and {raisedY:F3} m raised, seabed {bedY:F3} m.");
        await Ticks(90);
        bench.Operate();
        Require(Mathf.IsEqualApprox(pickup.ToGlobal(Vector3.Down * halfHeight).Y, lowerY), "The hydrophone did not return above the seabed.");
    }

    private async Task CheckBeltLantern()
    {
        var land = Game.Voyage.Chart.HomeBerth.Land;
        Player.PlaceVoyager(land + Vector3.Up * .08f, 0, 0, Vector3.Zero);
        Player.ApplyCameraComfort(Player.Comfort with { ReducedMotion = false });
        Player.SetLensReducedFlashes(false);
        var lantern = (HurricaneLanternItem)Hands.GetHeld(KeeperHand.Right);
        lantern.RestoreLit(true);
        var wick = lantern.GetNode<OmniLight3D>("Wick");
        SendAction("keeper_stow_right", true);
        SendAction("keeper_stow_right", false);
        await Until(() => Hands.GetHeld(KeeperHand.Right) == null, "The lit lantern did not reach its belt mount.");
        float dryFogEnergy = wick.LightVolumetricFogEnergy;
        Require(Station.SetWeatherPreset(WeatherPreset.Squall) == Error.Ok, "Cannot stage rain for the stowed lantern.");
        await Until(() => wick.LightVolumetricFogEnergy < dryFogEnergy - .02f, "The belt lantern kept its dry weather state in rain.");
        Player.SetLensReducedFlashes(true);
        await Ticks(SettleTicks);
        Vector3 rest = wick.Position;
        await Ticks(SettleTicks);
        Require(lantern.Lit && lantern.CurrentLiftWeight == 0f && rest.IsEqualApprox(wick.Position),
            "The belt lantern retained lift or moving wick after Reduce Flashes changed.");
        Require(Station.SetWeatherPreset(WeatherPreset.DeadCalm) == Error.Ok, "Cannot restore calm patrol weather.");
    }

    private async Task CheckSpikeStrike()
    {
        Hands.TransferAtHook(KeeperHand.Right, ChestHook.MiddleRight);
        var spike = (MarlinspikeItem)Hands.GetHeld(KeeperHand.Right);
        await Until(() => !Hands.TryGetTransfer(KeeperHand.Right, out _, out _), "The marlinspike did not seat.");
        SendAction(ControlCatalog.UseRight, true);
        Require(!Player.HandActions.IsFree(KeeperHand.Right), "The use press did not start the swing.");
        for (int i = 0; !Player.HandActions.IsFree(KeeperHand.Right) && i < 30; i++)
        {
            Require(Hands.GetHeld(KeeperHand.Right) == spike && !Hands.TryGetTransfer(KeeperHand.Right, out _, out _),
                "The strike started to stow its held marlinspike.");
            await Ticks(1);
        }
        SendAction(ControlCatalog.UseRight, false);
        Require(Player.HandActions.IsFree(KeeperHand.Right), "The marlinspike did not finish its swing.");
    }

    private async Task CheckSimultaneousDrops()
    {
        var box = Station.GetNode<RustedBox>("Harbour/SupplyJetty/RustedBox");
        box.RestoreInventory(true, box.Contents.ToArray());
        Hands.ToggleStowed(KeeperHand.Left);
        Hands.ToggleStowed(KeeperHand.Right);
        var left = box.Contents.Single(item => item.VoyageItemId == KeeperItemId.SpareValve);
        var right = box.Contents.Single(item => item.VoyageItemId == KeeperItemId.FuseBox);
        await Until(() => Hands.CanTakeIntoHand(KeeperHand.Left, left) && Hands.CanTakeIntoHand(KeeperHand.Right, right),
            "Hands did not free for two salvage items.");
        TakeFromBox(box, KeeperHand.Left, left);
        TakeFromBox(box, KeeperHand.Right, right);
        await Until(() => Hands.CanReleaseSalvage(KeeperHand.Left, left) && Hands.CanReleaseSalvage(KeeperHand.Right, right),
            "Both salvage items did not seat in their hands.");
        SendAction("keeper_stow_left", true);
        SendAction("keeper_stow_right", true);
        await Ticks(36);
        SendAction("keeper_stow_left", false);
        SendAction("keeper_stow_right", false);
        await Ticks(2);
        Require(left.GetParent() is KeeperSalvageBody && right.GetParent() is KeeperSalvageBody,
            "Two hold-to-drop releases in the same physics interval must drop both items.");
    }

    private void TakeFromBox(RustedBox box, KeeperHand hand, HandheldItem item)
    {
        Hands.TakeIntoHand(hand, item);
        box.Surrender(item);
    }

    private bool HasBenchContact() => KeeperHands.All.Any(hand => Player.TryGetDeviceHand(hand, out _));

    private static Label3D Readout(FacilityBench bench) => bench.GetChildren().OfType<Label3D>().Single();

    private async Task StandFacing(Vector3 feet, Vector3 target)
    {
        var direction = (target - feet - Vector3.Up * SurveyWalker.EyeHeight).Normalized();
        Player.PlaceVoyager(feet, Mathf.Atan2(-direction.X, -direction.Z), Mathf.Asin(direction.Y), Vector3.Zero);
        await Ticks(SettleTicks);
    }

    private void SendKey(Key key, bool pressed)
    {
        using var input = new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = pressed };
        Player.ReceiveInteractionInput(input, true);
    }

    private void SendPad(int device, bool pressed)
    {
        using var input = new InputEventJoypadButton { Device = device, ButtonIndex = JoyButton.X, Pressed = pressed };
        Player.ReceiveInteractionInput(input, true);
    }

    private void SendAction(string action, bool pressed)
    {
        using var input = new InputEventAction { Action = action, Pressed = pressed };
        Player.ReceiveInteractionInput(input, true);
    }

    private static void Disconnect(int device) => Input.Singleton.EmitSignal(Input.SignalName.JoyConnectionChanged, device, false);

    private async Task Until(Func<bool> ready, string problem)
    {
        for (int i = 0; i < 240 && !ready(); i++) await Ticks(1);
        Require(ready(), problem);
    }

    private async Task Ticks(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(this, SignalName.PhysicsFrame);
    }
}
