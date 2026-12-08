using Godot;
using System;
using System.IO;
using System.Threading.Tasks;
using FileAccess = System.IO.FileAccess;

public partial class WatchVoyageSaveTest : WatchStartupTest
{
    private const string ClockPath = "LighthouseSite/Quarters/WatchRoom/ObservationDesk/SavePunchClock";
    private const float DeskDistanceMeters = .47f;
    private const float StandingClearanceMeters = .06f;
    private const double FrameTimeoutSeconds = 8d;
    private string PrimaryPath => ProjectSettings.GlobalizePath(SavePath);
    private VoyageStorage Storage => new(SavePath, Game.Voyage.Chart);

    protected override async Task RunTest()
    {
        if (OS.GetCmdlineUserArgs() is ["--pause-save-exit"])
        {
            await CheckPauseSaveExit();
            return;
        }
        try { await CheckWatchPunchClock(); }
        finally { await ClosePatrol(); }
        GD.Print("The WATCH punch clock saved cards atomically, preserved failure files, and restored the empty pack.");
        Quit();
    }

    private async Task CheckWatchPunchClock()
    {
        await OpenFromStartup();
        var clock = await ApproachPunchClock();
        Require(Game.Voyage.Supplies.SaveCards == VoyageSupplyState.StarterCards, "The new voyage did not receive two save cards.");
        await Tap("patrol_interact");
        await WaitFor(() => !Game.Voyage.IsSaveInFlight, "The first punch clock save did not finish.");
        Require(clock.Stamping && Game.Voyage.Supplies.SaveCards == 1 && Storage.Load().Snapshot.Supplies.Count(VoyageSupplyState.SaveCardId) == 1,
            "Punching at the WATCH desk did not persist the reduced card balance and play the stamp.");
        await WaitFor(() => !clock.Stamping, "The punch clock did not feed the first card.");
        await CheckLockedPunch(clock);
        await Tap("patrol_interact");
        await WaitFor(() => !Game.Voyage.IsSaveInFlight, "The second punch clock save did not finish.");
        Require(clock.Stamping && Game.Voyage.Supplies.SaveCards == 0, "The punch clock failed to use the remaining card.");
        await WaitFor(() => !clock.Stamping, "The punch clock did not feed the last card.");
        var final = File.ReadAllText(PrimaryPath);
        await Tap("patrol_interact");
        await WaitFor(() => !Game.Voyage.IsSaveInFlight, "Punching without a card left a save in flight.");
        Require(!clock.Stamping && File.ReadAllText(PrimaryPath) == final, "Punching without a card wrote another voyage.");
        await OpenFromStartup(waitForHome: false);
        Require(Game.Voyage.Supplies.SaveCards == 0, "Reload restored the two starter cards after both were spent.");
    }

    private async Task<SavePunchClock> ApproachPunchClock()
    {
        Station.RequestFacility(ClockPath);
        await WaitFor(() => Station.HasNode(ClockPath), "The WATCH punch clock did not mount at the duty desk.");
        var clock = Station.GetNode<SavePunchClock>(ClockPath);
        var room = clock.GetParent().GetParent<Node3D>();
        var eye = clock.GlobalPosition + clock.GlobalBasis.Z * DeskDistanceMeters;
        eye.Y = room.GlobalPosition.Y + Player.PostureHeight + StandingClearanceMeters;
        Player.PlaceEye(eye);
        await AimAt(clock.Aim.GlobalPosition);
        await WaitFor(() => Player.InteractionFocus.Kind == PatrolInteractionKind.PunchSaveClock,
            "Looking at the clock in reach did not offer a punch.");
        return clock;
    }

    private async Task CheckLockedPunch(SavePunchClock clock)
    {
        var primary = File.ReadAllText(PrimaryPath);
        using (new FileStream(PrimaryPath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            await Tap("patrol_interact");
            await WaitFor(() => !Game.Voyage.IsSaveInFlight, "A locked punch save did not finish failing.");
        }
        Require(Game.Voyage.Supplies.SaveCards == 1 && !clock.Stamping && File.ReadAllText(PrimaryPath) == primary,
            "A locked save consumed a card, played a stamp, or changed the existing voyage.");
    }

    private async Task CheckPauseSaveExit()
    {
        try
        {
            await OpenFromStartup();
            var boat = Game.Voyage.Boat;
            Player.PlaceVoyager(boat.DeckExit.GlobalPosition, boat.GlobalRotation.Y, 0f, Vector3.Zero);
            await ToSignal(this, SignalName.PhysicsFrame);
            await Tap("patrol_interact");
            await FinishBoatTransfer();
            Require(Player.Piloting, "The save-and-exit fixture did not take the helm.");
            boat.SetAnchor(false);
            LiquidPromptTestInput.Press(Root, Key.Escape);
            await WaitFor(() => Game.GetNode<CanvasLayer>("PatrolBreak").Visible, "The pause menu did not open.");
            await VerifyPauseExitSnapshot();
            GD.Print("Pause Save and exit captured the actual free helm and carried all cards into the snapshot.");
        }
        finally
        {
            File.Delete(PrimaryPath);
            File.Delete(PrimaryPath + ".bak");
        }
        await WaitFor(() => false, "Save and exit did not close the game.");
    }

    private async Task VerifyPauseExitSnapshot()
    {
        var current = Game.Voyage.GlobalPlayerPosition;
        Require(Game.Voyage.SaveNow(), "Unable to write the initial exit fixture.");
        string before = File.ReadAllText(PrimaryPath);
        var save = Game.GetNode<Button>("%SaveAndExit");
        using (new FileStream(PrimaryPath, FileMode.Open, FileAccess.Read, FileShare.None))
            save.EmitSignal(Button.SignalName.Pressed);
        var prompt = LiquidPromptTestInput.Find(Game);
        Require(prompt.Kind == LiquidPromptKind.VoyageExit && File.ReadAllText(PrimaryPath) == before,
            "A failed pause save bypassed the exit choices.");
        await LiquidPromptTestInput.WaitForReveal(prompt, LiquidPromptKind.VoyageExit);
        LiquidPromptTestInput.Choose(prompt, LiquidPromptSlot.Confirm);
        var loaded = Storage.Load().Snapshot;
        Require(loaded.Player.Driving && loaded.Boat.Mooring == VoyageSaveMooring.Free &&
            loaded.Player.Position == new VoyageSavePosition(current.X, current.Y, current.Z) &&
            loaded.Supplies.Count(VoyageSupplyState.SaveCardId) == VoyageSupplyState.StarterCards,
            "Save and exit changed the player's actual position, hull mooring, or card balance.");
    }

    private async Task WaitFor(Func<bool> ready, string failure)
    {
        ulong start = Time.GetTicksMsec();
        while (!ready())
        {
            if ((Time.GetTicksMsec() - start) / 1000d >= FrameTimeoutSeconds) throw new TimeoutException(failure);
            await ToSignal(this, SignalName.PhysicsFrame);
        }
    }
}
