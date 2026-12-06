using Godot;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Watcher.Domain.Keeper;

public partial class KeeperDefeatTest : WatchStartupTest
{
    private const int TimeLimitSeconds = 25;
    private const float FallHeightMeters = 34f;
    private const float BlockedLandingWidth = 1.2f;
    private const float BlockedLandingHeight = 2.4f;
    private const float MaximumStandingBootLift = 0.045f;
    private VoyagePosition _stage2CheckpointPosition;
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
                await CheckPauseGradualAudioFade();
                await CheckStage1DefeatRespawnAndContinuousMusic();
                await CheckStage2PhaseCheckpointAndRespawn();
                await CheckBlockedCheckpointRetry();
                await CheckStage5BlackoutCheckpointRespawn();
            }
            else
            {
                await ReachStage2Checkpoint();
                await CheckFallDefeatAtStage2Checkpoint();
            }
        }
        finally { await ClosePatrol(); }
        GD.Print(_fallOnly
            ? "Keeper defeat passed lethal fall respawn at Stage 2 music checkpoint with continuous music and smooth volume fade."
            : "Keeper defeat passed pause fade, continuous death music, smooth death/wake audio fades, Stage 1/2/5 music-phase checkpoints, blocked retry, and leg recovery.");
        Quit();
    }

    private async Task CheckPauseGradualAudioFade()
    {
        var fader = Station.Audio.SessionFade;
        var menu = Game.GetNode<CanvasLayer>("PatrolBreak");
        await WaitFor(() => Evac.Music.ActiveStage == EvacuationMusicStage.Stage1DarkHarbour && Evac.Music.ActiveDeckGain > 0.25f,
            "Stage 1 music did not start playing before pause fade check.");

        SendKey(Key.Escape);
        await WaitFor(() => menu.Visible && Paused, "Pause menu did not open.");
        Require(fader.WorldLevel > 0.1f && fader.MusicLevel > 0.1f && !Evac.Music.AreStreamsPaused,
            $"Pause cut audio instantly instead of fading gradually (world={fader.WorldLevel:F3}, music={fader.MusicLevel:F3}, paused={Evac.Music.AreStreamsPaused}).");

        bool sawMidFade = false;
        await WaitFor(() =>
        {
            if (fader.WorldLevel is > 0.15f and < 0.85f && fader.MusicLevel is > 0.15f and < 0.85f)
                sawMidFade = true;
            return fader.WorldLevel == 0f && fader.MusicLevel == 0f;
        }, "Pause audio never finished fading to silence.", sampleRenderedFrames: true);
        Require(sawMidFade, "Pause fade skipped intermediate levels instead of ramping smoothly.");
        Require(Evac.Music.AreStreamsPaused && !fader.IsHoldingPausedPlayers && !fader.IsProcessing(),
            "Completed pause fade did not pause music streams, release held players, or stop processing.");

        SendKey(Key.Escape);
        await WaitFor(() => !menu.Visible && !Paused, "Pause menu did not close on resume.");
        Require(!Evac.Music.AreStreamsPaused, "Unpausing did not resume music streams.");
        bool sawFadeIn = false;
        await WaitFor(() =>
        {
            if (fader.WorldLevel is > 0.15f and < 0.85f && fader.MusicLevel is > 0.15f and < 0.85f)
                sawFadeIn = true;
            return fader.WorldLevel == 1f && fader.MusicLevel == 1f;
        }, "Resume audio never faded back to full volume.", sampleRenderedFrames: true);
        Require(sawFadeIn && !fader.IsProcessing(), "Resume did not smoothly fade volume back up.");

        SendKey(Key.Escape);
        await WaitFor(() => menu.Visible && Paused, "Pause menu did not reopen for mid-fade reversal.");
        for (int i = 0; i < 8; i++) await ToSignal(this, SignalName.ProcessFrame);
        Require(fader.WorldLevel is > 0.1f and < 0.95f && !Evac.Music.AreStreamsPaused,
            "Mid-fade reversal check did not catch active fade-out.");
        SendKey(Key.Escape);
        await WaitFor(() => !Paused && fader.WorldLevel == 1f && fader.MusicLevel == 1f && !fader.IsHoldingPausedPlayers,
            "Mid-fade unpause did not cleanly recover full audio volume.", sampleRenderedFrames: true);
    }

    private async Task CheckStage1DefeatRespawnAndContinuousMusic()
    {
        await MoveToWatchHarbour();
        Require(Evac.Phase == EvacuationPhase.WakeLanternLever && !Game.Voyage.OpeningDebrisActive,
            "Approaching WATCH harbour did not advance to WakeLanternLever.");
        Require(Evac.Music.ActiveStage == EvacuationMusicStage.Stage1DarkHarbour,
            "Expected Stage 1 music still active before waking tower.");

        await DefeatAndVerifyCheckpointRespawn(
            () => Player.Vitals.ApplyDamage(KeeperVitals.FullHealth),
            expectedStage: EvacuationMusicStage.Stage1DarkHarbour,
            checkHeadFollow: false,
            checkStandingRecovery: false);

        VerifyFreshColdOpen();
        Require(!File.Exists(SaveFileOnDisk()), "Stage 1 opening checkpoint should not create a premature disk save.");
    }

    private async Task CheckStage2PhaseCheckpointAndRespawn()
    {
        await ReachStage2Checkpoint();
        string saveFile = SaveFileOnDisk();
        Require(File.Exists(saveFile), "Stage 2 music transition did not save a checkpoint to disk.");
        Require(Game.Voyage.Supplies.SaveCards == VoyageSupplyState.StarterCards,
            $"Automatic music-phase checkpoint unexpectedly spent save cards ({Game.Voyage.Supplies.SaveCards}).");
        Require(Game.Voyage.CheckpointSequence >= 1, "Stage 2 music transition did not advance CheckpointSequence.");

        var checkpointPosition = Game.Voyage.GlobalPlayerPosition;
        _stage2CheckpointPosition = checkpointPosition;
        var dockFeet = Game.Voyage.LocalPosition(Game.Voyage.Chart.HomeBerth.LandingFeet);
        Player.PlaceVoyager(dockFeet, 0f, 0f, Vector3.Zero);
        await Ticks(3);

        await DefeatAndVerifyCheckpointRespawn(
            () => Player.PlaceVoyager(dockFeet + Vector3.Up * FallHeightMeters, 0f, 0f, Vector3.Zero),
            expectedStage: EvacuationMusicStage.Stage2MidnightVoyage,
            checkHeadFollow: true,
            checkStandingRecovery: true);

        Require(Evac.Phase == EvacuationPhase.RetrieveCores && Station.BeaconPowered && Station.TowerGridPower.BasePower >= 0.99f,
            "Respawning at Stage 2 checkpoint did not preserve awake tower and RetrieveCores phase.");
        var restored = Game.Voyage.GlobalPlayerPosition;
        float dist = new Vector3((float)(restored.X - checkpointPosition.X), restored.Y - checkpointPosition.Y,
            (float)(restored.Z - checkpointPosition.Z)).Length();
        Require(dist < 1.5f, $"Stage 2 respawn landed {dist:F2} m away from the saved diesel checkpoint.");
        Require(File.Exists(saveFile), "Respawning at checkpoint must preserve the saved checkpoint file on disk.");
        await CheckWalkingAfterRecovery();
    }

    private async Task CheckFallDefeatAtStage2Checkpoint()
    {
        var checkpointPosition = Game.Voyage.GlobalPlayerPosition;
        _stage2CheckpointPosition = checkpointPosition;
        var dockFeet = Game.Voyage.LocalPosition(Game.Voyage.Chart.HomeBerth.LandingFeet);
        Player.PlaceVoyager(dockFeet, 0f, 0f, Vector3.Zero);
        await Ticks(3);
        await DefeatAndVerifyCheckpointRespawn(
            () => Player.PlaceVoyager(dockFeet + Vector3.Up * FallHeightMeters, 0f, 0f, Vector3.Zero),
            expectedStage: EvacuationMusicStage.Stage2MidnightVoyage,
            checkHeadFollow: false,
            checkStandingRecovery: true);
        var restored = Game.Voyage.GlobalPlayerPosition;
        float dist = new Vector3((float)(restored.X - checkpointPosition.X), restored.Y - checkpointPosition.Y,
            (float)(restored.Z - checkpointPosition.Z)).Length();
        Require(dist < 1.5f, $"Lethal fall respawn landed {dist:F2} m from Stage 2 checkpoint.");
    }

    private async Task CheckBlockedCheckpointRetry()
    {
        var landing = Game.Voyage.LocalPosition(new((float)_stage2CheckpointPosition.X, _stage2CheckpointPosition.Y, (float)_stage2CheckpointPosition.Z));
        var berthLanding = Game.Voyage.LocalPosition(Game.Voyage.Chart.HomeBerth.LandingFeet);
        var blockCheckpoint = BlockLanding(landing);
        var blockBerth = BlockLanding(berthLanding);
        var prompt = LiquidPromptTestInput.Find(Game);
        try
        {
            await WaitFor(() => !Player.HasStandingRoom(landing) && !Player.HasStandingRoom(berthLanding),
                "Test obstructions did not register physics shapes.");
            Player.Vitals.ApplyDamage(KeeperVitals.FullHealth);
            await WaitFor(() => prompt.Kind == LiquidPromptKind.KeeperRestore, "Blocked checkpoint respawn never offered a retry prompt.");
            await LiquidPromptTestInput.WaitForReveal(prompt, LiquidPromptKind.KeeperRestore);
            Require(prompt.ActiveTheme == InkThemePreset.Crimson && prompt.ButtonFor(LiquidPromptSlot.Confirm).HasFocus() && !Player.HasControlInput,
                "Blocked checkpoint retry did not use Crimson theme or focus Retry with patrol input suspended.");
            LiquidPromptTestInput.Press(Root, Key.Escape);
            Require(prompt.Kind == LiquidPromptKind.KeeperRestore, "Escape dismissed a required checkpoint retry.");
            blockBerth.Free();
            blockBerth = null;
            LiquidPromptTestInput.Choose(prompt, LiquidPromptSlot.Confirm);
            Require(prompt.Kind == null && Game.Voyage.IsPlacing, "Choosing retry did not resume checkpoint placement.");
            await WaitFor(() => Player.HasControlInput && prompt.Kind == null, "Retry did not restore keeper control.");
        }
        finally
        {
            if (IsInstanceValid(blockCheckpoint)) blockCheckpoint.Free();
            if (IsInstanceValid(blockBerth)) blockBerth.Free();
        }
    }

    private async Task CheckStage5BlackoutCheckpointRespawn()
    {
        long seqBefore = Game.Voyage.CheckpointSequence;
        await ExtractCore("spit_shoal", EvacuationDirector.FactCoreSpit, new(860f, 140f), standOffsetY: 0.08f, approach: null);
        await ExtractCore("legacy_watch", EvacuationDirector.FactCoreLegacy, new(-1120f, 860f), standOffsetY: 0.08f, approach: null);
        await WaitFor(() => !Game.Voyage.IsSaveInFlight && !Game.Voyage.HasPendingPhaseCheckpoint,
            "Stage 3 music checkpoint save did not complete.");
        long seqStage3 = Game.Voyage.CheckpointSequence;
        Require(Evac.Music.TargetStage == EvacuationMusicStage.Stage3ClosingStorm && seqStage3 > seqBefore,
            $"Stage 3 transition did not save checkpoint (stage={Evac.Music.TargetStage}, seq={seqBefore}->{seqStage3}).");

        await ExtractCore("kittiwake", EvacuationDirector.FactCoreKittiwake, new(0f, 1660f), standOffsetY: -1.05f, approach: new(0f, 0f, -1f));
        await WaitFor(() => !Game.Voyage.IsSaveInFlight && !Game.Voyage.HasPendingPhaseCheckpoint,
            "Stage 4 music checkpoint save did not complete.");
        long seqStage4 = Game.Voyage.CheckpointSequence;
        Require(Evac.Phase == EvacuationPhase.RaceToWatch && Evac.Music.TargetStage == EvacuationMusicStage.Stage4RaceToWatch && seqStage4 > seqStage3,
            $"Stage 4 transition did not save checkpoint (phase={Evac.Phase}, stage={Evac.Music.TargetStage}, seq={seqStage3}->{seqStage4}).");

        await TeleportBoatToChart(new(-42f, 62f), 0f);
        await WaitFor(() => Evac.Phase == EvacuationPhase.BlackoutBypass, "Returning to WATCH did not trigger Stage 5 blackout.");
        await WaitFor(() => !Game.Voyage.IsSaveInFlight && !Game.Voyage.HasPendingPhaseCheckpoint,
            "Stage 5 blackout checkpoint save did not complete.");
        long seqStage5 = Game.Voyage.CheckpointSequence;
        Require(seqStage5 > seqStage4, $"Stage 5 blackout did not advance CheckpointSequence ({seqStage4}->{seqStage5}).");
        await WaitFor(() => Evac.Music.ActiveStage == EvacuationMusicStage.Stage5BlackoutEightSeconds && Evac.Music.ActiveDeckGain > 0.25f,
            "Stage 5 blackout music did not become active.");

        await WaitForHomeReady();
        await WaitFor(() => Evac.Interactables.EmergencyCutoff != null, "EmergencyCutoff did not load.");
        var breaker = Evac.Interactables.EmergencyCutoff;
        await PlacePlayerFacing(breaker.GlobalPosition, 1.35f, new(0f, 0f, 1f));
        await Tap("patrol_interact");
        await WaitFor(() => Evac.Phase == EvacuationPhase.OverloadBroadcast, "Emergency breaker did not enter OverloadBroadcast.");

        await DefeatAndVerifyCheckpointRespawn(
            () => Player.Vitals.ApplyDamage(KeeperVitals.FullHealth),
            expectedStage: EvacuationMusicStage.Stage5BlackoutEightSeconds,
            checkHeadFollow: false,
            checkStandingRecovery: false);

        Require(Evac.Phase == EvacuationPhase.BlackoutBypass && !Station.BeaconPowered && Station.TowerGridPower.BasePower == 0f,
            $"Respawning after blackout defeat should return to BlackoutBypass with dark tower, got {Evac.Phase}.");
        Require(Evac.Music.ActiveStage == EvacuationMusicStage.Stage5BlackoutEightSeconds && !Evac.Music.AreStreamsPaused,
            "Stage 5 music did not remain active and unpaused across blackout defeat respawn.");
    }

    private async Task CheckWindowCloseDuringDefeat()
    {
        string saveFile = null;
        try
        {
            await OpenFromStartup(waitForHome: false);
            await WaitFor(() => Player.HasControlInput, "The opening did not release the keeper.");
            await ReachStage2Checkpoint();
            saveFile = SaveFileOnDisk();
            Require(File.Exists(saveFile), "Stage 2 checkpoint file missing before close-during-defeat test.");
            Player.Vitals.ApplyDamage(KeeperVitals.FullHealth);
            await WaitFor(() => Player.DefeatRagdoll.Active, "Zero health failed to start the defeat ragdoll.");
            Root.EmitSignal(Window.SignalName.CloseRequested);
            Require(File.Exists(saveFile), "Closing the window during defeat unexpectedly deleted the saved checkpoint.");
            GD.Print("Closing the window during defeat preserved the saved checkpoint before quitting.");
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

    private async Task DefeatAndVerifyCheckpointRespawn(Action triggerDefeat, EvacuationMusicStage expectedStage,
        bool checkHeadFollow, bool checkStandingRecovery)
    {
        var eyes = Game.GetNode<KeeperHealthOverlay>("KeeperHealthOverlay").Eyes;
        var fader = Station.Audio.SessionFade;
        var music = Evac.Music;
        float posBefore = music.ActivePlaybackPosition;

        triggerDefeat();
        await WaitFor(() => Player.DefeatRagdoll.Active, "Defeat failed to start the ragdoll.");
        Require(!Player.HasControlInput && Player.Lens.Current,
            "Defeat did not preserve the first-person lens or suspend patrol input.");
        Require(!music.AreStreamsPaused && fader.MusicLevel == 1f && fader.MusicVolumeDb == 0f,
            $"Death paused or attenuated music instead of keeping it looping (paused={music.AreStreamsPaused}, level={fader.MusicLevel:F2}).");
        Require(fader.WorldLevel > 0.1f, $"Death cut world SFX instantly instead of fading gradually (world={fader.WorldLevel:F3}).");

        if (checkHeadFollow) await CheckVisibleHeadFollow(eyes);

        bool sawDeathFadeOut = false;
        await WaitFor(() =>
        {
            Require(!music.AreStreamsPaused && fader.MusicLevel == 1f,
                "Music paused or ducked while fading out world audio during defeat.");
            if (fader.WorldLevel is > 0.1f and < 0.9f) sawDeathFadeOut = true;
            return eyes.IsClosed;
        }, "The keeper's eyes never closed during defeat.", sampleRenderedFrames: true);
        Require(sawDeathFadeOut && fader.WorldLevel == 0f,
            $"Death did not gradually fade world audio to silence before eyes closed (sawMid={sawDeathFadeOut}, world={fader.WorldLevel:F3}).");

        await WaitFor(() => eyes.IsMoving && eyes.Closure < 1f,
            "Checkpoint restore never began opening eyes.", sampleRenderedFrames: true);
        if (checkStandingRecovery) CheckStandingRecoveryPose();

        bool sawWakeFadeIn = false;
        await WaitFor(() =>
        {
            Require(!music.AreStreamsPaused && fader.MusicLevel == 1f,
                "Music paused during checkpoint wake.");
            if (fader.WorldLevel is > 0.1f and < 0.9f) sawWakeFadeIn = true;
            return Player.HasControlInput && eyes.IsOpen && fader.WorldLevel == 1f;
        }, "Checkpoint respawn never finished opening eyes, restoring control, and fading world audio back in.", sampleRenderedFrames: true);

        Require(sawWakeFadeIn && !fader.IsProcessing(),
            "World audio did not smoothly fade back in while waking at the checkpoint.");
        Require(!Paused && !Root.Disable3D && !Player.DefeatRagdoll.Active,
            "Checkpoint respawn left the tree paused, 3D disabled, or ragdoll active.");
        Require(Player.Vitals.Health == KeeperVitals.FullHealth,
            $"Checkpoint respawn restored {Player.Vitals.Health} health instead of {KeeperVitals.FullHealth}.");
        Require(music.ActiveStage == expectedStage && !music.AreStreamsPaused,
            $"Expected {expectedStage} looping uninterrupted across death, got {music.ActiveStage} (paused={music.AreStreamsPaused}).");
        float posAfter = music.ActivePlaybackPosition;
        Require(!Mathf.IsEqualApprox(posAfter, posBefore, 0.01f),
            $"Music playback position stalled across defeat respawn ({posBefore:F2}s -> {posAfter:F2}s).");
    }

    private void CheckStandingRecoveryPose()
    {
        var rig = Player.GetNode<Skeleton3D>("Keeper/Model/Skeleton3D");
        Require(!Player.HasControlInput && !Player.Piloting && Player.CurrentMedium == SurveyWalker.Medium.Land,
            "The recovery fixture did not land on foot with controls still locked.");
        foreach (string name in new[] { "BootL", "BootR" })
        {
            int bone = KeeperBody.RequireBone(rig, name);
            float lift = rig.GetBoneGlobalPose(bone).Origin.Y - rig.GetBoneGlobalRest(bone).Origin.Y;
            Require(lift <= MaximumStandingBootLift, $"{name} still used the airborne pose as the eyes opened ({lift:F3} m lift).");
        }
    }

    private async Task CheckWalkingAfterRecovery()
    {
        const float MinimumStride = .065f;
        var rig = Player.GetNode<Skeleton3D>("Keeper/Model/Skeleton3D");
        int left = KeeperBody.RequireBone(rig, "BootL"), right = KeeperBody.RequireBone(rig, "BootR");
        int[] bones = [KeeperBody.RequireBone(rig, "ThighL"), KeeperBody.RequireBone(rig, "ShinL"), left,
            KeeperBody.RequireBone(rig, "ThighR"), KeeperBody.RequireBone(rig, "ShinR"), right];
        float leftLead = 0f, rightLead = 0f;
        bool shapePreserved = true;
        void Observe()
        {
            if (!Player.HasCurrentFloor || Player.GetRealVelocity().Slide(Vector3.Up).Length() < .2f) return;
            shapePreserved &= LegShapeMatchesRest(rig, bones);
            float separation = rig.GetBoneGlobalPose(right).Origin.Z - rig.GetBoneGlobalPose(left).Origin.Z;
            leftLead = Mathf.Max(leftLead, separation);
            rightLead = Mathf.Max(rightLead, -separation);
        }
        rig.SkeletonUpdated += Observe;
        Input.ActionPress("survey_forward");
        try
        {
            await WaitFor(() => !shapePreserved || (leftLead >= MinimumStride && rightLead >= MinimumStride),
                "The recovered keeper did not take alternating steps after respawn.");
        }
        finally { Input.ActionRelease("survey_forward"); rig.SkeletonUpdated -= Observe; }
        Require(shapePreserved, "The rendered legs retained altered bone lengths or scales while walking after recovery.");
    }

    private static bool LegShapeMatchesRest(Skeleton3D rig, int[] bones)
    {
        const float Tolerance = .002f;
        foreach (int bone in bones)
        {
            var rest = rig.GetBoneRest(bone);
            var pose = rig.GetBonePose(bone);
            if (rest.Origin.DistanceTo(pose.Origin) > Tolerance ||
                rest.Basis.Scale.DistanceTo(pose.Basis.Scale) > Tolerance) return false;
        }
        return true;
    }

    private async Task ReachStage2Checkpoint()
    {
        await MoveToWatchHarbour();
        await WaitFor(() => Evac.Interactables.LanternLever != null, "LanternClutchLever did not load.");
        var lever = Evac.Interactables.LanternLever;
        await PlacePlayerFacing(lever.GlobalPosition, 1.35f, new(1f, 0f, 0f));
        await Tap("patrol_interact");
        await WaitFor(() => Evac.Phase == EvacuationPhase.WakeHarbourDiesel, "Lantern clutch did not advance to WakeHarbourDiesel.");

        var diesel = Station.FindChildren("*", "Marker3D", true, false)
            .OfType<FacilityBench>()
            .FirstOrDefault(bench => bench.Test == FacilityBench.Equipment.Diesel)
            ?? throw new InvalidOperationException("WATCH harbour diesel bench not found.");
        await PlacePlayerFacing(diesel.GlobalPosition, 1.35f, new(0f, 0f, 1f));
        diesel.Operate();
        await WaitFor(() => Evac.Phase == EvacuationPhase.RetrieveCores, "Diesel did not wake WATCH tower.");
        await WaitFor(() => !Game.Voyage.IsSaveInFlight && !Game.Voyage.HasPendingPhaseCheckpoint,
            "Stage 2 music checkpoint save did not finish.");
        await WaitFor(() => Evac.Music.ActiveStage == EvacuationMusicStage.Stage2MidnightVoyage && Evac.Music.ActiveDeckGain > 0.25f,
            "Stage 2 music did not start playing after tower wake.");
    }

    private async Task ExtractCore(string coastId, string factId, Vector2 chartCenter, float standOffsetY, Vector3? approach)
    {
        var sectors = Game.Voyage.GetNode<VoyageStreaming>("Sectors");
        await TeleportBoatToChart(chartCenter + new Vector2(0f, -150f), 0f);
        await WaitFor(() => sectors.RequiredReady(chartCenter) && Evac.Interactables.TryGetInstrument(factId, out _),
            $"Climate instrument {factId} did not mount on {coastId}.");
        Require(Evac.Interactables.TryGetInstrument(factId, out var instrument), $"Missing instrument {factId}.");
        Vector3 offsetDir = approach ?? instrument.GlobalBasis.Z;
        await PlacePlayerFacing(instrument.GlobalPosition, 1.85f, offsetDir,
            aimHeight: instrument.AimPointWorld.Y - instrument.GlobalPosition.Y, standOffsetY: standOffsetY);
        await Tap("patrol_interact");
        await WaitFor(() => instrument.IsExtracted, $"Instrument {factId} did not extract.");
    }

    private void VerifyFreshColdOpen()
    {
        Require(Evac != null && Evac.Phase == EvacuationPhase.OffshoreEscape,
            $"Expected OffshoreEscape at Stage 1 opening checkpoint, got {Evac?.Phase}.");
        Require(Player.Piloting && Game.Voyage.Boat.Mooring == BoatMooring.Free,
            "Stage 1 opening checkpoint must place the keeper at the helm with anchor raised.");
        var start = Game.Voyage.GlobalPlayerPosition;
        var startXz = new Vector2((float)start.X, (float)start.Z);
        Require(startXz.DistanceTo(new(-420f, 680f)) < 35f, $"Unexpected Stage 1 checkpoint position {startXz}.");
        Require(Math.Abs(Station.Clock.Hour - EvacuationDirector.OpeningHour) < 0.2,
            $"Expected ~16:00 opening clock at Stage 1 checkpoint, got {Station.Clock.Hour:F2}.");
        Require(Station.Ocean.CloudWallActive && Station.Ocean.CloudWallStrength >= 0.99f,
            "Stage 1 checkpoint must preserve mature Cloud Wall.");
        Require(!Station.BeaconPowered && Station.TowerGridPower.BasePower == 0f,
            "WATCH tower must remain dormant at Stage 1 checkpoint.");
        Require(Game.Voyage.OpeningDebrisActive, "Opening debris corridor must be active at Stage 1 checkpoint.");
    }

    private async Task MoveToWatchHarbour()
    {
        await TeleportBoatToChart(new(-42f, 62f), 0f);
        await WaitFor(() => Evac.Phase == EvacuationPhase.WakeLanternLever,
            "Moving to WATCH harbour did not advance the evacuation phase.");
        await WaitForHomeReady();
    }

    private async Task WaitForHomeReady()
    {
        var berth = Game.Voyage.Chart.HomeBerth.Land;
        var sectors = Game.Voyage.GetNode<VoyageStreaming>("Sectors");
        await WaitFor(() => sectors.RequiredReady(new(berth.X, berth.Z)), "WATCH home berth did not stream in.");
    }

    private async Task TeleportBoatToChart(Vector2 chartXz, float yaw)
    {
        Vector3 local = Game.Voyage.LocalPosition(new(chartXz.X, 0f, chartXz.Y));
        local.Y = Station.SeaHeightAt(new(local.X, local.Z));
        Game.Voyage.Boat.Place(local, yaw, Vector2.Zero, BoatMooring.Free, Vector2.Zero, 0f);
        if (!Player.Piloting) Player.TakeHelm(Game.Voyage.Boat.Seat, yaw, 0f);
        await Ticks(6);
    }

    private async Task PlacePlayerFacing(Vector3 targetWorld, float distance, Vector3 offsetDirection,
        float aimHeight = 0.25f, float standOffsetY = -1.15f)
    {
        Vector3 stand = targetWorld + offsetDirection.Normalized() * distance;
        stand.Y = targetWorld.Y + standOffsetY;
        var aim = targetWorld + Vector3.Up * aimHeight;
        var toTarget = aim - (stand + Vector3.Up * 1.55f);
        float yaw = Mathf.Atan2(-toTarget.X, -toTarget.Z);
        float pitch = Mathf.Atan2(toTarget.Y, new Vector2(toTarget.X, toTarget.Z).Length());
        Player.PlaceVoyager(stand, yaw, pitch, Vector3.Zero);
        await Ticks(5);
        await AimAt(aim);
        await Ticks(3);
    }

    private StaticBody3D BlockLanding(Vector3 feet)
    {
        var obstacle = new StaticBody3D
        {
            Position = feet + Vector3.Up * (BlockedLandingHeight * 0.5f),
            CollisionLayer = Player.CollisionMask,
        };
        var shape = new BoxShape3D { Size = new(BlockedLandingWidth, BlockedLandingHeight, BlockedLandingWidth) };
        obstacle.AddChild(new CollisionShape3D { Shape = shape });
        Root.AddChild(obstacle);
        return obstacle;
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

    private async Task Ticks(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(this, SignalName.PhysicsFrame);
    }

    private static void SendKey(Key key)
    {
        foreach (bool pressed in new[] { true, false })
        {
            using var input = new InputEventKey { PhysicalKeycode = key, Keycode = key, Pressed = pressed };
            Input.ParseInputEvent(input);
            Input.FlushBufferedEvents();
        }
    }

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
