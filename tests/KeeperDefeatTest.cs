using Godot;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Watcher.Domain.Keeper;

public partial class KeeperDefeatTest : WatchStartupTest
{
    private const string ClockPath = "LighthouseSite/Quarters/WatchRoom/ObservationDesk/SavePunchClock";
    private const int TimeLimitSeconds = 20;
    private const float FallHeightMeters = 15f;
    private readonly bool _fallOnly = OS.GetCmdlineUserArgs().Contains("--fall-only");
    private readonly bool _closeDuringDefeat = OS.GetCmdlineUserArgs().Contains("--close-during-defeat");
    protected override bool UseEvacuationCampaign => true;
    private EvacuationDirector Evac => Game.Evacuation;

    protected override async Task RunTest()
    {
        if (_closeDuringDefeat)
        {
            await CheckWindowCloseDuringDefeat();
            return;
        }
        try
        {
            await OpenFromStartup(waitForHome: false);
            await WaitFor(() => Player.HasControlInput, "The opening did not release the keeper.");
            VerifyFreshColdOpen();
            if (!_fallOnly)
            {
                await CheckOffshoreDefeatRestart();
                await CheckPunchedSaveDefeatRestart();
            }
            await CheckFallDefeatRestart();
        }
        finally { await ClosePatrol(); }
        GD.Print(_fallOnly
            ? "Keeper defeat passed lethal fall and full restart to fresh evacuation cold open."
            : "Keeper defeat passed offshore, punched-save, and lethal-fall full restarts with save deletion and first-person eyelids.");
        Quit();
    }

    private async Task CheckOffshoreDefeatRestart()
    {
        string saveFile = SaveFileOnDisk();
        Require(Game.Voyage.SaveNow() && File.Exists(saveFile), "Could not write an offshore save before defeat.");
        await DefeatAndVerifyRestart(
            () => Player.Vitals.ApplyDamage(KeeperVitals.FullHealth),
            checkHeadFollow: false,
            saveFile);
    }

    private async Task CheckPunchedSaveDefeatRestart()
    {
        await MoveToWatchHarbour();
        var clock = await StandAtPunchClock();
        Station.Ocean.ReplayPreview(WeatherPreset.DeadCalm);
        Player.Vitals.ApplyDamage(30f);
        await Tap("patrol_interact");
        await WaitFor(() => !Game.Voyage.IsSaveInFlight, "The duty clock save did not finish.");
        Require(clock.Stamping && Game.Voyage.Supplies.SaveCards == VoyageSupplyState.StarterCards - 1,
            "The duty clock did not commit a punched save.");
        string saveFile = SaveFileOnDisk();
        Require(File.Exists(saveFile), "The punched save file was not written.");
        Require(Game.Voyage.SaveNow() && File.Exists(saveFile + ".bak"),
            "The follow-up exit save did not create a backup file.");
        await DefeatAndVerifyRestart(
            () => Player.Vitals.ApplyDamage(KeeperVitals.FullHealth),
            checkHeadFollow: true,
            saveFile);
    }

    private async Task CheckFallDefeatRestart()
    {
        await MoveToWatchHarbour();
        var dockFeet = Game.Voyage.LocalPosition(Game.Voyage.Chart.HomeBerth.LandingFeet);
        Player.PlaceVoyager(dockFeet, 0f, 0f, Vector3.Zero);
        await ToSignal(this, SignalName.PhysicsFrame);
        string saveFile = SaveFileOnDisk();
        Require(Game.Voyage.SaveNow() && File.Exists(saveFile), "Could not write a harbour save before fall defeat.");
        await DefeatAndVerifyRestart(
            () => Player.PlaceVoyager(dockFeet + Vector3.Up * FallHeightMeters, 0f, 0f, Vector3.Zero),
            checkHeadFollow: false,
            saveFile);
    }

    private async Task CheckWindowCloseDuringDefeat()
    {
        string saveFile = null;
        try
        {
            await OpenFromStartup(waitForHome: false);
            await WaitFor(() => Player.HasControlInput, "The opening did not release the keeper.");
            saveFile = SaveFileOnDisk();
            Require(Game.Voyage.SaveNow() && File.Exists(saveFile), "Could not create a save before mid-defeat exit.");
            Player.Vitals.ApplyDamage(KeeperVitals.FullHealth);
            await WaitFor(() => Player.DefeatRagdoll.Active, "Zero health failed to start the defeat ragdoll.");
            Root.EmitSignal(Window.SignalName.CloseRequested);
            Require(!File.Exists(saveFile) && !File.Exists(saveFile + ".bak"),
                "Closing the window during defeat did not clear the voyage save files.");
            GD.Print("Closing the window during defeat cleared the voyage save files before quitting.");
        }
        finally
        {
            if (saveFile != null)
            {
                File.Delete(saveFile);
                File.Delete(saveFile + ".bak");
            }
        }
        await WaitFor(() => false, "Closing the window during defeat did not quit the game.");
    }

    private async Task DefeatAndVerifyRestart(Action triggerDefeat, bool checkHeadFollow, string saveFile)
    {
        var eyes = Game.GetNode<KeeperHealthOverlay>("KeeperHealthOverlay").Eyes;
        await AwaitRestartFromStartup(async () =>
        {
            triggerDefeat();
            await WaitFor(() => Player.DefeatRagdoll.Active, "Defeat failed to start the ragdoll.");
            Require(!Player.HasControlInput && Player.Lens.Current,
                "Defeat did not preserve the first-person lens or suspend patrol input.");
            if (checkHeadFollow) await CheckVisibleHeadFollow(eyes);
            await WaitFor(() => eyes.IsClosed, "The keeper's eyes never closed before restarting.");
        }, waitForHome: false);
        await WaitFor(() => Player.HasControlInput, "Restarted shift did not release patrol control.");
        VerifyCleanRestart(saveFile);
    }

    private void VerifyCleanRestart(string saveFile)
    {
        var eyes = Game.GetNode<KeeperHealthOverlay>("KeeperHealthOverlay").Eyes;
        Require(!Paused && !Root.Disable3D, "Restart after defeat left the tree paused or 3D disabled.");
        Require(!File.Exists(saveFile) && !File.Exists(saveFile + ".bak"),
            "Restart after defeat did not delete the voyage save and backup files.");
        Require(eyes.IsOpen && !Player.DefeatRagdoll.Active,
            "Restarted shift opened with closed eyes or an active ragdoll.");
        Require(Player.Vitals.Health == KeeperVitals.FullHealth,
            $"Restarted shift restored {Player.Vitals.Health} health instead of {KeeperVitals.FullHealth}.");
        Require(Game.Voyage.Supplies.SaveCards == VoyageSupplyState.StarterCards,
            $"Restarted shift has {Game.Voyage.Supplies.SaveCards} save cards instead of {VoyageSupplyState.StarterCards}.");
        VerifyFreshColdOpen();
    }

    private void VerifyFreshColdOpen()
    {
        Require(Evac != null && Evac.Phase == EvacuationPhase.OffshoreEscape,
            $"Expected fresh OffshoreEscape after defeat restart, got {Evac?.Phase}.");
        Require(Game.OpeningLanding == Main.OpeningRoute.Offshore && Game.Voyage.OpenedAtSea,
            $"Expected Offshore cold open after defeat restart, got {Game.OpeningLanding}.");
        Require(Player.Piloting && Game.Voyage.Boat.Mooring == BoatMooring.Free,
            "Fresh cold open must place the keeper at the helm with the anchor raised.");
        var start = Game.Voyage.GlobalPlayerPosition;
        var startXz = new Vector2((float)start.X, (float)start.Z);
        Require(startXz.DistanceTo(new(-420f, 680f)) < 25f, $"Unexpected offshore start position {startXz}.");
        Require(Math.Abs(Station.Clock.Hour - EvacuationDirector.OpeningHour) < 0.15,
            $"Expected 16:00 opening clock after defeat restart, got {Station.Clock.Hour:F2}.");
        Require(Station.Ocean.CloudWallActive && Station.Ocean.CloudWallStrength >= 0.99f,
            "Defeat restart did not spawn a mature Cloud Wall.");
        float wallDist = Station.Ocean.CloudWallDistanceAt(Station.GlobalPosition);
        Require(wallDist is > 14200f and < 15200f, $"Expected ~15 km wall distance after defeat restart, got {wallDist:F0} m.");
        Require(!Station.BeaconPowered && Station.TowerGridPower.BasePower == 0f,
            "WATCH tower did not reset to dormant after defeat restart.");
        Require(Game.Voyage.OpeningDebrisActive, "Opening debris corridor did not reset after defeat restart.");
    }

    private async Task MoveToWatchHarbour()
    {
        var local = Game.Voyage.LocalPosition(new(-42f, 0f, 62f));
        local.Y = Station.SeaHeightAt(new(local.X, local.Z));
        Game.Voyage.Boat.Place(local, 0f, Vector2.Zero, BoatMooring.Free, Vector2.Zero, 0f);
        if (!Player.Piloting) Player.TakeHelm(Game.Voyage.Boat.Seat, 0f, 0f);
        await WaitFor(() => Evac.Phase == EvacuationPhase.WakeLanternLever,
            "Moving to WATCH harbour did not advance the evacuation phase.");
        var berth = Game.Voyage.Chart.HomeBerth.Land;
        var sectors = Game.Voyage.GetNode<VoyageStreaming>("Sectors");
        await WaitFor(() => sectors.RequiredReady(new(berth.X, berth.Z)), "WATCH home berth did not stream in.");
    }

    private async Task<SavePunchClock> StandAtPunchClock()
    {
        Station.RequestFacility(ClockPath);
        await WaitFor(() => Station.HasNode(ClockPath), "The duty clock did not load.");
        var clock = Station.GetNode<SavePunchClock>(ClockPath);
        var feet = clock.GlobalPosition + clock.GlobalBasis.Z * .47f;
        feet.Y = clock.GetParent().GetParent<Node3D>().GlobalPosition.Y + .06f;
        Player.PlaceVoyager(feet, 0f, 0f, Vector3.Zero);
        await AimAt(clock.Aim.GlobalPosition);
        await WaitFor(() => Player.InteractionFocus.Kind == PatrolInteractionKind.PunchSaveClock,
            "The duty clock could not be punched.");
        return clock;
    }

    private async Task CheckVisibleHeadFollow(EyeTransition eyes)
    {
        const float VisibleTravel = .075f;
        var start = Player.Lens.GetCameraTransform().Origin;
        await WaitFor(() => eyes.IsMoving || Player.Lens.GetCameraTransform().Origin.DistanceTo(start) >= VisibleTravel,
            "The defeat camera neither followed the head nor began closing the eyes.", sampleRenderedFrames: true);
        Require(eyes.IsOpen, "The eyes began closing before the first-person camera followed the falling head.");
    }

    private string SaveFileOnDisk() => ProjectSettings.GlobalizePath(
        VoyageRuntime.SavePathForLayout(SavePath, Game.Voyage.Chart.BuoyLayout, Game.Voyage.Chart.ObstacleRevision));

    private async Task WaitFor(Func<bool> ready, string failure, bool sampleRenderedFrames = false)
    {
        ulong started = Time.GetTicksMsec();
        while (!ready())
        {
            if (Time.GetTicksMsec() - started >= TimeLimitSeconds * 1000) throw new TimeoutException(failure);
            await ToSignal(this, sampleRenderedFrames ? SignalName.ProcessFrame : SignalName.PhysicsFrame);
        }
    }
}
