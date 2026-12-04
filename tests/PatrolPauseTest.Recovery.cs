using Godot;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class PatrolPauseTest
{
    private const float LandingToleranceMeters = 0.25f;
    private const float ObstructionWidthMeters = 1.2f;
    private const float ObstructionHeightMeters = 2.4f;
    private const float LandingCeilingMeters = 1.45f;
    private const float CeilingThicknessMeters = 0.20f;
    private const int CollisionRegistrationTicks = 2;
    private const string CrouchAction = "patrol_crouch";
    private const string RetiredReturnId = "kittiwake";
    private static readonly Vector2 OpenWaterPoint = new(21f, 420f);
    private Label RecoveryPrompt => Voyage.GetNode<CanvasLayer>("VoyagePrompts").GetChildren().OfType<Label>().Single();

    private async Task CheckBlockedLanding()
    {
        var berth = Voyage.Chart.HomeBerth;
        string save = ReadSaveFile();
        bool piloting = Player.Piloting;
        var obstacle = BlockLanding(berth, 0f, ObstructionHeightMeters);
        try
        {
            await Ticks(CollisionRegistrationTicks);
            Press(Key.Escape);
            await CheckRecoveryConfirmationCancel();
            await BeginRecovery();
            await CheckRecoveryFailure("受阻");
            Require(Boat.Mooring == BoatMooring.Free && Player.Piloting == piloting && ReadSaveFile() == save,
                "A blocked landing changed the active voyage or replaced the last valid save.");
            await Click(FindButton("%Resume"));
            Require(!MenuVisible && !Paused, "The blocked recovery menu could not continue the current patrol.");
        }
        finally { obstacle.QueueFree(); }
        await Ticks(CollisionRegistrationTicks);
        Press(Key.Escape);
        await BeginRecovery();
        await CheckRecoveredBerth(berth);
        Require(ReadSaveFile() == save, "Returning to the WATCH berth replaced the last valid save.");
        await CheckFrozen(ReadSample(), "Anchored launch after recovery");
        await CheckCrouchedLanding(berth, save);
    }

    private async Task CheckCrouchedLanding(VoyageBerth berth, string save)
    {
        var collider = Player.GetNode<CollisionShape3D>("Shape");
        var capsule = (CapsuleShape3D)collider.Shape;
        var standing = (capsule.Height, collider.Position);
        await BoardForCrouchedLanding();
        var obstacle = BlockLanding(berth, LandingCeilingMeters, CeilingThicknessMeters);
        try
        {
            await CheckCrouchedLandingBlocked(berth, collider, capsule);
            Require(ReadSaveFile() == save, "A blocked crouched recovery replaced the last valid save.");
        }
        finally { obstacle.QueueFree(); }
        await Ticks(CollisionRegistrationTicks);
        await BeginRecovery();
        await CheckRecoveredBerth(berth);
        Require((capsule.Height, collider.Position) == standing && ReadSaveFile() == save,
            "Retrying the crouched recovery did not restore the standing collider and retain the last valid save.");
        GD.Print($"Retry without the low ceiling restored the {capsule.Height:F2} m standing capsule at {berth.Id}.");
    }

    private async Task BoardForCrouchedLanding()
    {
        await Click(FindButton("%Resume"));
        Player.PlaceVoyager(Boat.DeckExit.GlobalPosition, Boat.GlobalRotation.Y, 0f, Vector3.Zero);
        await WaitFor(() => FootContacts.TryFloor(Player, out var floor) && floor.Collider == Boat,
            "The player did not reach the deck to prepare the crouched recovery.");
        Boat.SetAnchor(false);
        Require(Boat.Mooring == BoatMooring.Free, "The crouched recovery did not start from a free launch.");
    }

    private async Task CheckCrouchedLandingBlocked(VoyageBerth berth, CollisionShape3D collider, CapsuleShape3D capsule)
    {
        float standingHeight = capsule.Height;
        await Ticks(CollisionRegistrationTicks);
        Require(!Player.HasStandingRoom(Voyage.LocalPosition(berth.LandingFeet)),
            "The low ceiling did not obstruct the standing capsule at the berth.");
        await PauseInCrouch(capsule);
        var crouched = (capsule.Height, collider.Position);
        Require(crouched.Height < LandingCeilingMeters && LandingCeilingMeters < standingHeight,
            "The low ceiling must fit between the crouched and standing heights.");
        GD.Print($"Recovery under a {LandingCeilingMeters:F2} m ceiling from a {crouched.Height:F2} m crouch " +
            $"requires the {standingHeight:F2} m standing capsule.");
        var before = ReadSample();
        await BeginRecovery();
        await CheckRecoveryFailure("受阻");
        var after = ReadSample();
        Require(before.Feet.DistanceTo(after.Feet) <= PositionToleranceMeters &&
            before.WalkerSpeed.IsEqualApprox(after.WalkerSpeed) && before.Hull.IsEqualApprox(after.Hull) &&
            before.HullSpeed.IsEqualApprox(after.HullSpeed) && before.HullSpin.IsEqualApprox(after.HullSpin) &&
            after.Mooring == BoatMooring.Free && !after.Piloting && (capsule.Height, collider.Position) == crouched,
            "The low ceiling displaced the original voyage or changed the player's crouched collider.");
        GD.Print("The low ceiling blocked recovery and preserved the free launch and crouched player.");
    }

    private async Task PauseInCrouch(CapsuleShape3D capsule)
    {
        Input.ActionPress(CrouchAction);
        try
        {
            await WaitFor(() => Mathf.IsEqualApprox(capsule.Height, Player.GroundProfile.CrouchHeight),
                "The player did not crouch on the launch before the recovery.");
            Press(Key.Escape);
            await WaitForPauseMenu();
        }
        finally { Input.ActionRelease(CrouchAction); }
    }

    private async Task CheckRecoveryConfirmationCancel()
    {
        var frozen = ReadSample();
        ConfirmationDialog dialog;
        SetInputKey(Key.E, true);
        try
        {
            dialog = await OpenRecoveryConfirmation();
            await ToSignal(this, SignalName.ProcessFrame);
        }
        finally { SetInputKey(Key.E, false); }
        Require(Paused && MenuVisible, "Opening the recovery confirmation resumed the world.");
        PressJoypad(JoyButton.B);
        await WaitFor(() => !dialog.Visible, "Gamepad B did not close the recovery confirmation.");
        Require(MenuVisible && !Voyage.IsPlacing, "Cancelling the confirmation left the pause menu.");
        await CheckFrozen(frozen, "Cancelled recovery confirmation");
        await CheckHelmInteractionAfterDialog();
    }

    private async Task CheckHelmInteractionAfterDialog()
    {
        await Click(FindButton("%Resume"));
        await Tap(Key.E);
        Require(Player.PresentingBoatTransfer && Player.BoatTransfer.Action == KeeperBoatAction.LeaveHelm,
            "The first E after releasing it in the confirmation dialog did not start leaving the helm.");
        await WaitFor(() => !Player.Piloting && !Player.PresentingBoatTransfer, "Leaving the helm did not finish.");
        await Ticks(2);
        await Tap(Key.E);
        await WaitFor(() => Player.Piloting && !Player.PresentingBoatTransfer,
            "The next E did not complete the helm transfer after closing the confirmation dialog.");
        Press(Key.Escape);
    }

    private StaticBody3D BlockLanding(VoyageBerth berth, float bottomAboveFeet, float height)
    {
        var center = Voyage.LocalPosition(berth.LandingFeet) + Vector3.Up * (bottomAboveFeet + height * 0.5f);
        var obstacle = new StaticBody3D { Position = center, CollisionLayer = Player.CollisionMask };
        var shape = new BoxShape3D { Size = new(ObstructionWidthMeters, height, ObstructionWidthMeters) };
        obstacle.AddChild(new CollisionShape3D { Shape = shape });
        Root.AddChild(obstacle);
        return obstacle;
    }

    private async Task CheckStreamingRecovery()
    {
        var berth = Voyage.Chart.HomeBerth;
        string coastPath = Voyage.Chart.Coasts.Single(coast => coast.Id == berth.Id).CollisionAndTerrain;
        await SaveOffshoreVoyage();
        string save = ReadSaveFile();
        var valid = ResourceLoader.Load<PackedScene>(coastPath)
            ?? throw new InvalidOperationException($"Cannot prepare the offshore recovery scene {coastPath}.");
        using var invalid = InvalidCoastFixture();
        // Override the asset lookup so the real threaded load fails validation without touching project files.
        invalid.TakeOverPath(coastPath);
        try
        {
            await CheckOffshoreFailure(coastPath);
            await ContinueAfterRecoveryFailure();
        }
        finally { valid.TakeOverPath(coastPath); }
        Require(ReadSaveFile() == save, "A streaming failure replaced the last valid save.");
        await BeginRecovery();
        await CheckRecoveredBerth(berth);
        Require(ReadSaveFile() == save, "The streaming retry replaced the last valid save.");
        await CheckFrozen(ReadSample(), "Anchored launch after streaming retry");
        GC.KeepAlive(valid);
    }

    private async Task SaveOffshoreVoyage()
    {
        var storage = new VoyageStorage(_savePath);
        var prior = storage.Load();
        Require(prior.HasSnapshot && prior.Snapshot.Player.Driving, $"No helm save to seed offshore recovery: {prior.Detail}");
        var snapshot = prior.Snapshot;
        var boat = new VoyageSavePosition(OpenWaterPoint.X, snapshot.Boat.Position.Y, OpenWaterPoint.Y);
        var player = new VoyageSavePosition(OpenWaterPoint.X, snapshot.Player.Position.Y, OpenWaterPoint.Y);
        await UnloadPatrol();
        storage.Save(snapshot with
        {
            LastSafeBerthId = RetiredReturnId,
            Boat = snapshot.Boat with { Position = boat, Velocity = default },
            Player = snapshot.Player with { Position = player, Velocity = default },
        });
    }

    private async Task ReloadOffshoreHelm()
    {
        await UnloadPatrol();
        await OpenPatrol();
        Require(Player.Piloting && !Voyage.IsPlacing, "The offshore save did not restore the helm.");
    }

    private async Task ContinueAfterRecoveryFailure()
    {
        await Click(FindButton("%Resume"));
        Require(!MenuVisible && !Paused && Player.Piloting && Root.GetCamera3D() == Player.Lens,
            "Continuing after the load timeout did not return to the helm.");
        await HoldUntil(Key.W, () => Boat.WakeInput.Throttle > 0f, "The helm remained locked after continuing from the load timeout.");
        Press(Key.Escape);
    }

    private async Task CheckActiveRecoveryCancel()
    {
        Press(Key.Escape);
        await BeginRecovery();
        Require(!MenuVisible && Voyage.IsPlacing, "The remote recovery completed before it could be cancelled.");
        Press(Key.Escape);
        await WaitFor(() => MenuVisible, "Escape did not cancel the active recovery.");
        Require(!Voyage.IsPlacing && Player.Piloting && Boat.Mooring == BoatMooring.Free,
            "Cancelling active recovery left the original voyage in placement.");
        await CheckFrozen(ReadSample(), "Menu after cancelling active recovery");
        await Click(FindButton("%Resume"));
    }

    private async Task CheckOffshoreFailure(string coastPath)
    {
        await OpenPatrol();
        Require(Player.Piloting, "The offshore save did not restore the helm.");
        await HoldUntil(Key.W, () => Boat.VelocityXZ.Length() >= DepartureSpeed, "The offshore launch never reached cruising speed.");
        await Ticks(1);
        Press(Key.Escape);
        var vessel = Voyage.ChartPosition(Boat.GlobalPosition);
        var feet = Voyage.GlobalPlayerPosition;
        var velocity = Boat.LinearVelocity;
        float leverDemand = Boat.LeverDemand, throttle = Boat.WakeInput.Throttle;
        await BeginRecovery();
        Require(RecoveryPrompt.IsVisibleInTree() && !string.IsNullOrWhiteSpace(RecoveryPrompt.Text),
            "The active recovery did not display a streaming status.");
        SetInputKey(Key.W, true);
        try
        {
            await Tap(Key.E);
            await CheckRecoveryFailure(coastPath);
        }
        finally { SetInputKey(Key.W, false); }
        Require(Player.Piloting && Boat.Mooring == BoatMooring.Free &&
            Boat.LeverDemand == leverDemand && Boat.WakeInput.Throttle == throttle,
            "Recovering let the player operate the helm or changed the active voyage on failure.");
        Require(SameChartPosition(vessel, Voyage.ChartPosition(Boat.GlobalPosition)) && SameChartPosition(feet, Voyage.GlobalPlayerPosition) &&
            Boat.LinearVelocity.DistanceTo(velocity) <= SpeedToleranceMetersPerSecond,
            "The timed-out recovery displaced the original voyage or discarded its coasting speed.");
    }

    private static bool SameChartPosition(VoyagePosition a, VoyagePosition b) =>
        Math.Abs(a.X - b.X) <= PositionToleranceMeters && Math.Abs(a.Y - b.Y) <= PositionToleranceMeters &&
        Math.Abs(a.Z - b.Z) <= PositionToleranceMeters;

    private static PackedScene InvalidCoastFixture()
    {
        var wrongRoot = new Node();
        var scene = new PackedScene();
        try { Require(scene.Pack(wrongRoot) == Error.Ok, "Cannot stage the invalid offshore coast fixture."); }
        finally { wrongRoot.Free(); }
        return scene;
    }

    private async Task<ConfirmationDialog> OpenRecoveryConfirmation()
    {
        await WaitForPauseMenu();
        await Click(FindButton("%RecoverVoyage"));
        var dialog = _game.GetNode<ConfirmationDialog>("%ConfirmRecovery");
        Require(dialog.Visible, "The return-to-berth button did not open its confirmation.");
        return dialog;
    }

    private async Task BeginRecovery()
    {
        var dialog = await OpenRecoveryConfirmation();
        await ConfirmRecovery(dialog.GetOkButton());
        Require(!MenuVisible && Voyage.IsPlacing,
            $"Confirming did not hand over to streaming. Dialog {dialog.Visible}, menu {MenuVisible}, paused {Paused}, placing {Voyage.IsPlacing}.");
        await WaitFor(() => !dialog.Visible && (!Paused || MenuVisible), "Live streaming did not start after confirmation.");
    }

    private async Task ConfirmRecovery(Button button)
    {
        await ToSignal(this, SignalName.ProcessFrame);
        Require(button.IsVisibleInTree() && !button.Disabled && button.HasFocus(),
            $"The recovery dialog did not focus '{button.Text}' for confirmation.");
        PressJoypad(JoyButton.A);
    }

    private async Task CheckRecoveryFailure(string cause)
    {
        await WaitFor(() => MenuVisible, "The failed recovery never returned to the pause menu.");
        Require(FindButton("%RecoverVoyage").IsVisibleInTree() && RecoveryPrompt.Text.Contains(cause, StringComparison.Ordinal),
            $"Recovery did not explain '{cause}' or offer another attempt. Status '{RecoveryPrompt.Text}'.");
        Require(!Voyage.IsPlacing, "The failed recovery still held the active voyage in placement.");
        await CheckFrozen(ReadSample(), "Menu after recovery failure");
    }

    private async Task CheckRecoveredBerth(VoyageBerth berth)
    {
        await WaitFor(() => MenuVisible && !Voyage.IsPlacing, $"Recovery at {berth.Id} did not return to the pause menu.");
        var feet = Voyage.GlobalPlayerPosition;
        var boat = Voyage.ChartPosition(Boat.GlobalPosition);
        var landing = new Vector3((float)feet.X, feet.Y, (float)feet.Z);
        var mooring = new Vector2((float)boat.X, (float)boat.Z);
        var afloat = VoyageOpeningPlan.LaunchWaterPosition(berth);
        Require(Paused && !Player.Piloting && Root.GetCamera3D() == Player.Lens && Boat.Mooring == BoatMooring.Anchored &&
            berth.LandingFeet.DistanceTo(landing) <= LandingToleranceMeters &&
            new Vector2(afloat.X, afloat.Z).DistanceTo(mooring) <= LandingToleranceMeters,
            $"Recovery did not return to {berth.Id} with the launch anchored. Feet {landing}, launch {mooring}, status '{RecoveryPrompt.Text}'.");
    }

    private string ReadSaveFile() => File.ReadAllText(ProjectSettings.GlobalizePath(_savePath));
}
