using Godot;
using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

public partial class EvacuationRunTest : WatchStartupTest
{
    private const int PhysicsFps = 60;
    private static readonly TimeSpan StreamTimeout = TimeSpan.FromSeconds(120);
    private bool _capture;
    private string _customSavePath;
    private bool _saveAtAct2Only;
    private bool _resumeAtAct2;
    protected override bool UseEvacuationCampaign => true;
    private EvacuationDirector Evac => Game.Evacuation;
    private ObjectiveTrackerHud Objectives => Game.GetNode<UiPresentationHub>("PatrolPresentation").Objectives;

    protected override async Task RunTest()
    {
        var args = OS.GetCmdlineUserArgs();
        _capture = args.Contains("--capture");
        _saveAtAct2Only = TryReadArg(args, "--save-at-act2=", out _customSavePath);
        if (!_saveAtAct2Only) _resumeAtAct2 = TryReadArg(args, "--resume-act2=", out _customSavePath);
        if (!string.IsNullOrWhiteSpace(_customSavePath)) SetCustomSavePath(_customSavePath);
        try
        {
            await OpenFromStartup(waitForHome: false);
            if (_resumeAtAct2)
            {
                await CheckReloadedAct2ToEnd();
            }
            else
            {
                await CheckColdOpen();
                await CheckHarbourArrivalAndAct1();
                await CheckAct2CoresAndInterference();
                if (_saveAtAct2Only)
                {
                    GD.Print($"Saved Act 2 checkpoint (2/3 cores) to {_customSavePath}.");
                }
                else
                {
                    await CheckAct3AndAct4BlackoutBroadcast();
                    await CheckEpilogueTransitions();
                    GD.Print("Evacuation 18-minute campaign end-to-end test passed all 4 acts, audio, magnetic anomaly, 8s telegraph hold, and epilogue.");
                }
            }
        }
        finally
        {
            ReleaseInteractKey();
            await ClosePatrol(keepSave: _saveAtAct2Only);
        }
        Quit();
    }

    private async Task CheckColdOpen()
    {
        Require(Evac != null, "EvacuationDirector was not created for an official new voyage.");
        Require(Game.OpeningLanding == Main.OpeningRoute.Offshore && Game.Voyage.OpenedAtSea,
            $"Expected Offshore cold open, got {Game.OpeningLanding}.");
        Require(Player.Piloting && Game.Voyage.Boat.Mooring == BoatMooring.Free,
            "Cold open must place the player at the helm with anchor raised.");
        var start = Game.Voyage.GlobalPlayerPosition;
        var startXz = new Vector2((float)start.X, (float)start.Z);
        Require(startXz.DistanceTo(new(-420f, 680f)) < 25f, $"Unexpected offshore start position {startXz}.");
        Vector2 bow = BoatDrive.Forward(Game.Voyage.Boat.GlobalRotation.Y);
        Vector2 toWatch = (-startXz).Normalized();
        Require(bow.Dot(toWatch) > 0.95f, $"Boat bow {bow} is not aimed toward WATCH {toWatch}.");
        Require(Math.Abs(IslandClock.DaySeconds - 720f) < 0.01f, $"Expected 12-minute day cycle, got {IslandClock.DaySeconds}.");
        Require(Math.Abs(Station.Clock.Hour - 16.0) < 0.15, $"Expected 16:00 opening hour, got {Station.Clock.Hour:F2}.");
        Require(Station.Ocean.CurrentProcess != null, "Expected evacuation_superstorm weather process to be running.");
        Require(Station.Ocean.BaselineEscalation != null, "Expected evacuation baseline wind/rain escalation to be active.");
        Require(Station.Ocean.CloudWallActive && Station.Ocean.CloudWallStrength >= 0.99f,
            "Cold open must begin with a mature Cloud Wall.");
        Require(Math.Abs(Station.Ocean.CloudWallFromDegrees - 225f) < 0.1f,
            $"Expected Cloud Wall from 225 deg, got {Station.Ocean.CloudWallFromDegrees}.");
        float wallDist = Station.Ocean.CloudWallDistanceAt(Station.GlobalPosition);
        Require(wallDist is > 14200f and < 15200f, $"Expected ~15 km wall distance from WATCH, got {wallDist:F0} m.");
        Require(!Station.BeaconPowered && Station.TowerGridPower.BasePower == 0f,
            "WATCH lighthouse and tower grid must start dormant.");
        Require(Game.Voyage.OpeningDebrisActive, "Opening debris corridor must be active at launch.");
        Require(Evac.Phase == EvacuationPhase.OffshoreEscape, $"Unexpected opening phase {Evac.Phase}.");
        Require(Evac.Radio.ActiveTransmissionId == "evac.alert.wall_inbound",
            $"Expected opening alert evac.alert.wall_inbound, got '{Evac.Radio.ActiveTransmissionId}'.");
        Require(Evac.Radio.GetNode<AudioStreamPlayer>("LocalSpeech").Stream != null,
            "The opening alert did not load its recorded speech stream.");
        Require(Evac.Music.TargetStage == EvacuationMusicStage.Stage1DarkHarbour,
            $"Expected Stage1DarkHarbour at cold open, got {Evac.Music.TargetStage}.");
        Require(Objectives.CurrentObjectiveId == "return_harbour" && Objectives.Visible,
            $"Expected cold-open objective 'return_harbour' visible, got id='{Objectives.CurrentObjectiveId}', visible={Objectives.Visible}.");
        if (_capture && RenderingServer.GetRenderingDevice() != null) await CaptureColdOpenViews();
        GD.Print($"Cold open verified at {startXz}, hour={Station.Clock.Hour:F2}, wall={wallDist:F0}m.");
    }

    private async Task CheckHarbourArrivalAndAct1()
    {
        var berth = Game.Voyage.Chart.HomeBerth;
        await TeleportBoatToChart(new(-42f, 62f), 0f);
        await WaitFor(() => Evac.Phase == EvacuationPhase.WakeLanternLever, "Entering WATCH harbour did not advance to Act 1a.");
        Require(!Game.Voyage.OpeningDebrisActive, "Opening debris corridor was not disposed upon entering WATCH harbour.");
        await WaitForHomeReady();

        // Act 1 order enforcement: operating diesel BEFORE lantern clutch lever must NOT wake the tower.
        var diesel = FindWatchDiesel();
        Require(diesel != null, "WATCH harbour diesel bench not found.");
        diesel.Operate();
        await Ticks(4);
        Require(Evac.Phase == EvacuationPhase.WakeLanternLever && !Station.BeaconPowered,
            "Diesel must not wake the lighthouse before the top-floor lantern clutch lever is engaged.");

        // Pull top-floor lantern clutch lever first.
        await WaitFor(() => Evac.Interactables.LanternLever != null, "LanternClutchLever did not load on WATCH summit.");
        var lever = Evac.Interactables.LanternLever;
        await PlacePlayerFacing(lever.GlobalPosition, 1.35f, new(1f, 0f, 0f));
        if (_capture && RenderingServer.GetRenderingDevice() != null) await CaptureViewport("evac-03-lantern-lever.png");
        Require(Player.InteractionFocus.Kind == PatrolInteractionKind.PullLanternLever,
            $"Expected PullLanternLever focus, got {Player.InteractionFocus.Kind}.");
        await Tap("patrol_interact");
        await WaitFor(() => Evac.Phase == EvacuationPhase.WakeHarbourDiesel, "Pulling lantern clutch lever did not advance to Act 1b.");
        CheckClutchResume();

        // Now start harbour diesel -> staggered tower wake climax!
        await WaitTicksForDieselCooldown();
        diesel.Operate();
        await WaitFor(() => Evac.Phase == EvacuationPhase.RetrieveCores, "Starting harbour diesel after clutch did not wake tower.");
        Require(Objectives.CurrentObjectiveId != "retrieve_cores" &&
            (Objectives.IsFinishingClear || Objectives.CurrentPhase == ObjectiveTrackerHud.DisplayPhase.Hidden),
            $"Act 2 objective must not spoil Lena before tower wake finishes (id='{Objectives.CurrentObjectiveId}', phase={Objectives.CurrentPhase}).");
        Require(Station.BeaconPowered && Station.TowerGridPower.BasePower >= 0.99f,
            "Tower grid and Fresnel beacon must be powered after Act 1 wake sequence.");
        Require(Station.TowerWakeActive && Station.BeaconSignal.BeamGain < 0.1f,
            $"Tower wake sequence must ramp up instead of snapping immediately (active={Station.TowerWakeActive}, beam={Station.BeaconSignal.BeamGain:F2}).");

        await Ticks((int)(PhysicsFps * 1.6f));
        Require(Station.CurrentTowerWake.HarbourDieselLight >= 0.95f && Station.CurrentTowerWake.PorchAndBaseLight > 0.05f,
            $"Harbour diesel and lower tower tiers did not light in stage 1/2 ({Station.CurrentTowerWake}).");
        Require(Station.BeaconSignal.BeamGain < 0.05f,
            $"Beacon beam lit too early before tower climb finished (beam={Station.BeaconSignal.BeamGain:F2}).");
        if (_capture && RenderingServer.GetRenderingDevice() != null) await CaptureTowerWakeFrame("evac-wake-1-tiers.png", diesel.GlobalPosition);

        await Ticks((int)(PhysicsFps * 2.0f));
        Require(Station.BeaconSignal.BeamGain > 0.25f && Station.BeaconSignal.ColorWarmth > 0.45f &&
            Station.BeaconSignal.RotorSpeedFraction > 0.10f,
            $"Beacon thermal ignition and rotor spin-up did not engage ({Station.CurrentTowerWake}).");
        Require(Evac.Radio.IsPlaying, "Beacon-lit dialogue did not trigger with tower ignition strike.");
        Require(Evac.Music.LastStinger == EvacuationMusicStinger.BeaconIgnition,
            $"Expected BeaconIgnition stinger on arc strike, got {Evac.Music.LastStinger}.");
        if (_capture && RenderingServer.GetRenderingDevice() != null) await CaptureTowerWakeFrame("evac-wake-2-strike.png", diesel.GlobalPosition);

        await WaitFor(() => !Station.TowerWakeActive, "Tower wake sequence did not settle to steady state.");
        Require(Station.BeaconSignal.BeamGain >= 0.99f && Station.BeaconSignal.ColorWarmth >= 0.99f &&
            Station.BeaconSignal.RotorSpeedFraction >= 0.99f,
            $"Beacon did not settle to full steady optics after wake ({Station.CurrentTowerWake}).");
        Require(Evac.Music.TargetStage == EvacuationMusicStage.Stage2MidnightVoyage,
            $"Expected Stage2MidnightVoyage after tower wake, got {Evac.Music.TargetStage}.");
        if (_capture && RenderingServer.GetRenderingDevice() != null) await CaptureTowerWakeFrame("evac-wake-3-full.png", diesel.GlobalPosition);
        GD.Print("Act 1 verified: debris disposed, lever-before-diesel order enforced, staggered WATCH lighthouse wake completed.");
    }

    private void CheckClutchResume()
    {
        var checkpoint = Evac.CaptureResumeState();
        Require(checkpoint.LanternClutchEngaged && !checkpoint.EmergencyBreakerClosed && checkpoint.ElapsedSeconds > 0d,
            "The pre-diesel checkpoint must contain the engaged clutch and shift clock.");
        Evac.RestoreResumeState(checkpoint with { LanternClutchEngaged = false });
        Require(Evac.Phase == EvacuationPhase.WakeLanternLever, "Restoring an open clutch left the diesel unlocked.");
        Evac.RestoreResumeState(checkpoint);
        Require(Evac.Phase == EvacuationPhase.WakeHarbourDiesel && !Station.BeaconPowered && Evac.CaptureResumeState() == checkpoint,
            "Restoring the engaged clutch did not restore the diesel objective and shift clock.");
    }

    private async Task CheckAct2CoresAndInterference()
    {
        Vector3 beltWorld = Game.Voyage.LocalPosition(new(-560f, 2f, 1260f));
        float initialInterference = Station.MagneticField.SampleAtWorld(beltWorld).ElectromagneticInterference;
        Require(initialInterference >= 0.70f,
            $"Expected strong electromagnetic anomaly belt interference >= 0.70, got {initialInterference:F2}.");

        // Extract climate datasets from all 3 distinct weather instruments in non-sequential order: SPIT -> LEGACY -> KITTIWAKE.
        await CheckCampaignBeaconFilter(expectedLoggedCallsign: null);
        await ExtractIslandInstrument("spit_shoal", EvacuationDirector.FactCoreSpit,
            ClimateInstrumentKind.CoastalHydrographWinch, new(860f, 140f), verifyDrySpit: true);
        await WaitFor(() => Objectives.CurrentObjectiveId == "retrieve_cores" &&
            Objectives.GetSubItemStrikeProgress("core_spit") >= 0.99f,
            "Extracting SPIT did not strike through core_spit on the top-left objective tracker.");
        Require(Objectives.GetSubItemStrikeProgress("core_legacy") == 0f && Objectives.GetSubItemStrikeProgress("core_kittiwake") == 0f,
            "Uncollected Act 2 sub-items must remain unstruck after SPIT extraction.");
        await CheckCampaignBeaconFilter(expectedLoggedCallsign: "SPIT");
        float afterOne = Station.MagneticField.SampleAtWorld(Game.Voyage.LocalPosition(new(-560f, 2f, 1260f))).ElectromagneticInterference;
        Require(afterOne < initialInterference - 0.12f,
            $"Extracting 1st climate dataset must lower interference ({initialInterference:F2} -> {afterOne:F2}).");

        await ExtractIslandInstrument("legacy_watch", EvacuationDirector.FactCoreLegacy,
            ClimateInstrumentKind.WindShearAnemometer, new(-1120f, 860f), verifyDrySpit: false);
        Require(Evac.Music.TargetStage == EvacuationMusicStage.Stage3ClosingStorm,
            $"Expected Stage3ClosingStorm after 2/3 cores, got {Evac.Music.TargetStage}.");
        Require(Game.Voyage.SaveForExit() == VoyageRuntime.SaveOutcome.Saved, "Mid-campaign voyage save failed.");
        if (_saveAtAct2Only) return;

        await ExtractIslandInstrument("kittiwake", EvacuationDirector.FactCoreKittiwake,
            ClimateInstrumentKind.BarographConsole, new(0f, 1660f), verifyDrySpit: false);
        Require(Evac.CollectedCoreCount == 3 && Evac.Phase == EvacuationPhase.RaceToWatch,
            $"Expected RaceToWatch with 3 datasets, got {Evac.Phase} ({Evac.CollectedCoreCount}/3).");
        await WaitFor(() => Objectives.CurrentObjectiveId == "race_home",
            "Collecting all 3 cores did not refresh the top-left objective to 'race_home'.");
        Require(Evac.Music.TargetStage == EvacuationMusicStage.Stage4RaceToWatch,
            $"Expected Stage4RaceToWatch with all 3 cores, got {Evac.Music.TargetStage}.");
        Require(Station.MagneticField.StoryOverrideCount == 0,
            "All evacuation magnetic story overrides must clear once all 3 climate datasets are aboard.");
        float adjustedWall = Station.Ocean.CloudWallDistanceAt(Station.GlobalPosition);
        Require(adjustedWall <= 2600f, $"Expected elastic tail-chase wall pull <= 2600 m, got {adjustedWall:F0} m.");
        GD.Print($"Act 2 verified: 3/3 climate instruments extracted (SPIT->LEGACY->KITTIWAKE), interference {initialInterference:F2}->{afterOne:F2}->0, wall pulled to {adjustedWall:F0}m.");
    }

    private async Task ExtractIslandInstrument(string coastId, string factId, ClimateInstrumentKind expectedKind,
        Vector2 chartCenter, bool verifyDrySpit)
    {
        var sectors = Game.Voyage.GetNode<VoyageStreaming>("Sectors");
        await TeleportBoatToChart(chartCenter + new Vector2(0f, -150f), 0f);
        await WaitFor(() => sectors.RequiredReady(chartCenter) && Evac.Interactables.TryGetInstrument(factId, out _),
            $"Climate instrument {factId} did not mount on {coastId}.");
        Require(Evac.Interactables.TryGetInstrument(factId, out var instrument), $"Missing mounted instrument {factId}.");
        Require(instrument.Kind == expectedKind,
            $"Expected {expectedKind} at {coastId}, got {instrument.Kind}.");
        Require(!instrument.IsExtracted && instrument.HasCanisterMounted,
            $"Instrument {factId} must start unextracted with its data canister mounted.");
        if (verifyDrySpit)
        {
            Require(instrument.Position.Y >= 1.5f, $"SPIT instrument local height {instrument.Position.Y:F2} m is too low (tide risk).");
            Require(instrument.HasOpticBeacon && instrument.PublishedOpticIntensity >= 0.20f,
                $"SPIT climate instrument must show an active pulsing Fresnel beacon before extraction (optic={instrument.HasOpticBeacon}, intensity={instrument.PublishedOpticIntensity:F2}).");
        }

        Vector3 approach = expectedKind == ClimateInstrumentKind.BarographConsole
            ? new(0f, 0f, -1f)
            : instrument.GlobalBasis.Z;
        float standOffsetY = expectedKind == ClimateInstrumentKind.BarographConsole ? -1.05f : 0.08f;
        await PlacePlayerFacing(instrument.GlobalPosition, 1.85f, approach,
            aimHeight: instrument.AimPointWorld.Y - instrument.GlobalPosition.Y, standOffsetY: standOffsetY);
        Require(Player.InteractionFocus.Kind == PatrolInteractionKind.ExtractClimateData,
            $"Expected ExtractClimateData focus at {coastId}, got {Player.InteractionFocus.Kind}.");
        string label = PatrolInteractionLabel.For(PatrolInteractionKind.ExtractClimateData, instrument);
        Require(!string.IsNullOrWhiteSpace(label) && label != PatrolInteractionLabel.For(PatrolInteractionKind.ExtractClimateData, null),
            $"Expected specific instrument action label at {coastId}, got '{label}'.");
        if (_capture && RenderingServer.GetRenderingDevice() != null)
        {
            if (verifyDrySpit) await CaptureSpitBeaconApproach(instrument);
            await CaptureViewport($"evac-inst-{coastId}-before.png");
        }
        await Tap("patrol_interact");
        await Ticks(4);
        Require(Evac.Interactables.TryGetInstrument(factId, out var retained) && ReferenceEquals(retained, instrument),
            $"Climate instrument {factId} must remain mounted on {coastId} after data extraction.");
        Require(instrument.IsExtracted && !instrument.HasCanisterMounted,
            $"Climate instrument {factId} did not transition to extracted state with its canister removed.");
        if (verifyDrySpit)
            Require(instrument.PublishedOpticIntensity <= 0.001f,
                $"SPIT Fresnel beacon must extinguish after extraction (intensity={instrument.PublishedOpticIntensity:F2}).");
        Require(Player.InteractionFocus.Kind != PatrolInteractionKind.ExtractClimateData,
            $"Extracted climate instrument {factId} must not remain interactable.");
        if (_capture && RenderingServer.GetRenderingDevice() != null)
            await CaptureViewport($"evac-inst-{coastId}-after.png");
    }

    private async Task CheckAct3AndAct4BlackoutBroadcast()
    {
        await TeleportBoatToChart(new(-42f, 62f), 0f);
        await WaitFor(() => Evac.Phase == EvacuationPhase.BlackoutBypass,
            "Returning to WATCH in Act 3 did not trigger Act 4 blackout.");
        Require(!Station.BeaconPowered && Station.TowerGridPower.BasePower == 0f,
            "Act 4 blackout must extinguish both beacon and tower lighting.");
        Require(Evac.Music.LastStinger == EvacuationMusicStinger.BlackoutDrop,
            $"Expected BlackoutDrop stinger on tower blackout, got {Evac.Music.LastStinger}.");
        await WaitForHomeReady();

        // Floor 1 EmergencyCutoff breaker.
        await WaitFor(() => Evac.Interactables.EmergencyCutoff != null, "EmergencyCutoff did not load.");
        var breaker = Evac.Interactables.EmergencyCutoff;
        await PlacePlayerFacing(breaker.GlobalPosition, 1.35f, new(0f, 0f, 1f));
        Require(Player.InteractionFocus.Kind == PatrolInteractionKind.ToggleEmergencyBreaker,
            $"Expected ToggleEmergencyBreaker focus, got {Player.InteractionFocus.Kind}.");
        await Tap("patrol_interact");
        await WaitFor(() => Evac.Phase == EvacuationPhase.OverloadBroadcast,
            "Pulling Floor 1 emergency breaker did not enable overload backup power.");
        Require(Station.TowerGridPower.BasePower is > 0.25f and < 0.50f && Station.TowerGridPower.OverloadJitter >= 0.70f,
            $"Expected flickering overload grid power, got {Station.TowerGridPower}.");
        CheckBreakerResume();

        // Floor 2 Telegraph 8-second continuous hold.
        await WaitFor(() => Evac.Interactables.Telegraph != null, "Telegraph did not load.");
        var telegraph = Evac.Interactables.Telegraph;
        await PlacePlayerFacing(telegraph.GlobalPosition, 1.35f, new(0f, 0f, 1f));
        Require(Player.InteractionFocus.Kind == PatrolInteractionKind.HoldEvacTelegraph,
            $"Expected HoldEvacTelegraph focus, got {Player.InteractionFocus.Kind}.");
        Require(Player.InteractionStack.Count == 1,
            $"Expected telegraph to be sole desk choice during blackout (count={Player.InteractionStack.Count}).");

        PressInteractKey(true);
        try
        {
            await Ticks(PhysicsFps * 3);
            Require(Evac.TelegraphProgress > 0.30f && Evac.TelegraphProgress < 0.60f,
                $"Expected ~37% telegraph progress after 3s hold, got {Evac.TelegraphProgress:P0}.");
            Require(Evac.Music.TargetStage == EvacuationMusicStage.Stage5BlackoutEightSeconds && Evac.Music.TensionBoostDb > 0.4f,
                $"Expected Stage5BlackoutEightSeconds with rising tension boost during 8s hold (stage={Evac.Music.TargetStage}, boost={Evac.Music.TensionBoostDb:F2}dB).");
            await WaitFor(() => Evac.Phase == EvacuationPhase.Epilogue,
                $"Holding E for 8s did not complete telegraph broadcast (progress={Evac.TelegraphProgress:P0}).");
        }
        finally { ReleaseInteractKey(); }

        Require(Station.TowerGridPower.BasePower == 0f && !Station.BeaconPowered,
            "Tower must drop to complete dark silence after broadcast finishes.");
        Require(Game.EpilogueOverlay.CurrentPhase == ShiftEpilogueOverlay.Phase.HoldingSilence,
            $"Expected HoldingSilence immediately after broadcast, got {Game.EpilogueOverlay.CurrentPhase}.");
        Require(Objectives.IsFinishingClear || Objectives.CurrentPhase == ObjectiveTrackerHud.DisplayPhase.Hidden,
            $"Final objective must clear into silence on epilogue, got phase={Objectives.CurrentPhase}.");
        Require(Evac.Music.TargetStage == EvacuationMusicStage.Silence && Evac.Music.TensionBoostDb == 0f,
            $"Expected immediate Silence hard cut on epilogue (stage={Evac.Music.TargetStage}, boost={Evac.Music.TensionBoostDb:F2}dB).");
        GD.Print("Act 4 verified: blackout -> Floor 1 breaker -> Floor 2 8s telegraph hold -> silent darkness.");
    }

    private void CheckBreakerResume()
    {
        var checkpoint = Evac.CaptureResumeState();
        Require(checkpoint.EmergencyBreakerClosed, "The overload checkpoint lost the emergency breaker state.");
        Evac.RestoreResumeState(checkpoint with { EmergencyBreakerClosed = false });
        Require(Evac.Phase == EvacuationPhase.BlackoutBypass && Station.TowerGridPower.BasePower == 0f,
            "Restoring an open breaker left the emergency grid powered.");
        Evac.RestoreResumeState(checkpoint);
        Require(Evac.Phase == EvacuationPhase.OverloadBroadcast && Station.TowerGridPower.BasePower > 0f &&
            !Station.BeaconPowered && Evac.CaptureResumeState() == checkpoint,
            "Restoring the closed breaker did not restore overload power and the shift clock.");
    }

    private async Task CheckEpilogueTransitions()
    {
        var epilogue = Game.EpilogueOverlay;
        int frames = 0;
        while (epilogue.CurrentPhase != ShiftEpilogueOverlay.Phase.ShowingEpilogue)
        {
            Require(++frames <= PhysicsFps * 20,
                $"Epilogue fade stalled in phase {epilogue.CurrentPhase} after {frames} frames.");
            await ToSignal(this, SignalName.ProcessFrame);
        }
        var openLogbook = epilogue.GetNode<Button>("Epilogue/Card/Page/Actions/OpenLogbook");
        var freeRoam = epilogue.GetNode<Button>("Epilogue/Card/Page/Actions/FreeRoam");
        await WaitFor(() => !openLogbook.Disabled, "Epilogue buttons did not become enabled after card fade.");
        Require(Objectives.CurrentPhase == ObjectiveTrackerHud.DisplayPhase.Hidden && !Objectives.Visible && !Objectives.IsProcessing(),
            $"Objective tracker must stay hidden and idle during Epilogue (phase={Objectives.CurrentPhase}, vis={Objectives.Visible}, proc={Objectives.IsProcessing()}).");
        if (_capture && RenderingServer.GetRenderingDevice() != null) await CaptureViewport("evac-04-epilogue.png");

        Require(Root.GuiGetFocusOwner() == openLogbook, "The epilogue did not give keyboard focus to Logbook.");
        TapKey(Key.Enter);
        await Ticks(2);
        Require(epilogue.CurrentPhase == ShiftEpilogueOverlay.Phase.Hidden, "Epilogue did not hide for logbook.");
        SendKey(Key.Escape, true);
        SendKey(Key.Escape, false);
        await Ticks(2);
        Require(epilogue.CurrentPhase == ShiftEpilogueOverlay.Phase.ShowingEpilogue,
            "Closing logbook did not return to ShowingEpilogue.");

        TapKey(Key.Tab);
        Require(Root.GuiGetFocusOwner() == freeRoam, "Tab did not advance keyboard focus to Continue.");
        TapKey(Key.Down);
        Require(Root.GuiGetFocusOwner()?.Name == "RestartShift", "Down did not advance keyboard focus to Restart.");
        TapKey(Key.Up);
        Require(Root.GuiGetFocusOwner() == freeRoam, "Up did not move keyboard focus back to Continue.");
        TapKey(Key.Space);
        await Ticks(3);
        Require(Evac.Phase == EvacuationPhase.FreeRoam && Station.BeaconPowered && !Station.Ocean.CloudWallActive &&
            Station.Ocean.BaselineEscalation == null && Station.Ocean.ControlMode == WeatherControlMode.Automatic,
            "Free Roam did not restore tower power, clear the Cloud Wall/escalation, and resume automatic weather.");
        Require(Player.HasControlInput, "Free Roam did not return player control.");
        Require(Objectives.CurrentPhase == ObjectiveTrackerHud.DisplayPhase.Hidden && !Objectives.Visible && !Objectives.IsProcessing(),
            $"Objective tracker must stay hidden and idle in Free Roam (phase={Objectives.CurrentPhase}, vis={Objectives.Visible}, proc={Objectives.IsProcessing()}).");
        Require(Evac.Music.TargetStage == EvacuationMusicStage.Stage2MidnightVoyage,
            $"Expected FreeRoam to resume Stage2MidnightVoyage, got {Evac.Music.TargetStage}.");
        await CheckFreeRoamBeaconsUnlocked();
    }

    private async Task CheckCampaignBeaconFilter(string expectedLoggedCallsign)
    {
        if (!Player.Piloting) Player.TakeHelm(Game.Voyage.Boat.Seat, Game.Voyage.Boat.GlobalRotation.Y, 0f);
        await Ticks(3);
        var seen = new System.Collections.Generic.List<string>(4);
        var prompt = Game.Voyage.GetNode<CanvasLayer>("VoyagePrompts").GetChildren().OfType<Label>().Single();
        var callsign = Game.Voyage.Boat.BearingReceiver.GetNode<Label3D>("Callsign");
        for (int i = 0; i < 4; i++)
        {
            await Tap("voyage_beacon");
            await Ticks(2);
            seen.Add(callsign.Text);
            Require(callsign.Text is "WATCH" or "KITTIWAKE" or "LEGACY" or "SPIT",
                $"Evacuation RDF cycled unexpected non-campaign callsign '{callsign.Text}'.");
            Require(prompt.Text.Contains(callsign.Text, StringComparison.Ordinal) && prompt.Text.Contains('·'),
                $"Expected bilingual island name alongside callsign '{callsign.Text}', got '{prompt.Text}'.");
            if (callsign.Text == "SPIT")
            {
                bool hasSpitName = prompt.Text.Contains("浅潮沙嘴", StringComparison.Ordinal) ||
                    prompt.Text.Contains("Spit Shoal", StringComparison.Ordinal);
                Require(hasSpitName, $"SPIT destination notice must name Spit Shoal explicitly, got '{prompt.Text}'.");
            }
            if (expectedLoggedCallsign != null && callsign.Text == expectedLoggedCallsign)
            {
                bool markedDone = prompt.Text.Contains("已采集", StringComparison.Ordinal) ||
                    prompt.Text.Contains("Logged", StringComparison.Ordinal);
                Require(markedDone, $"Collected station '{callsign.Text}' must show logged status, got '{prompt.Text}'.");
            }
        }
        Require(seen.Distinct().Count() == 4,
            $"Expected 4 distinct campaign RDF beacons (WATCH/KITTIWAKE/LEGACY/SPIT), got [{string.Join(", ", seen)}].");
    }

    private async Task CheckFreeRoamBeaconsUnlocked()
    {
        if (!Player.Piloting) Player.TakeHelm(Game.Voyage.Boat.Seat, Game.Voyage.Boat.GlobalRotation.Y, 0f);
        await Ticks(3);
        var seen = new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
        var callsign = Game.Voyage.Boat.BearingReceiver.GetNode<Label3D>("Callsign");
        for (int i = 0; i < 6; i++)
        {
            await Tap("voyage_beacon");
            await Ticks(2);
            seen.Add(callsign.Text);
        }
        Require(seen.Count == 6 && seen.Contains("WRACK") && seen.Contains("SHOAL"),
            $"Free Roam must unlock all 6 chart beacons including WRACK and SHOAL, got [{string.Join(", ", seen)}].");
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

    private FacilityBench FindWatchDiesel() =>
        Station.FindChildren("*", "Marker3D", true, false)
            .OfType<FacilityBench>()
            .FirstOrDefault(bench => bench.Test == FacilityBench.Equipment.Diesel);

    private async Task WaitForHomeReady()
    {
        var berth = Game.Voyage.Chart.HomeBerth.Land;
        var sectors = Game.Voyage.GetNode<VoyageStreaming>("Sectors");
        await WaitFor(() => sectors.RequiredReady(new(berth.X, berth.Z)), "WATCH home berth did not stream in.");
    }

    private async Task WaitTicksForDieselCooldown() => await Ticks(PhysicsFps * 2);

    private static void PressInteractKey(bool pressed)
    {
        using var key = new InputEventKey { PhysicalKeycode = Key.E, Pressed = pressed };
        Input.ParseInputEvent(key);
        Input.FlushBufferedEvents();
    }

    private static void ReleaseInteractKey() => PressInteractKey(false);

    private async Task Ticks(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(this, SignalName.PhysicsFrame);
    }

    private async Task WaitFor(Func<bool> condition, string failure)
    {
        var timer = Stopwatch.StartNew();
        while (!condition())
        {
            if (timer.Elapsed > StreamTimeout) throw new TimeoutException(failure);
            await ToSignal(this, SignalName.PhysicsFrame);
        }
    }

    private async Task CaptureColdOpenViews()
    {
        await MeasureSteadyFrames("cold_open_bow", 120);
        await CaptureViewport("evac-01-cold-open-bow.png");
        var eye = Player.Lens;
        var sternCam = new Camera3D { Fov = eye.Fov, Far = eye.Far, Near = eye.Near, Environment = eye.Environment, Compositor = eye.Compositor };
        Game.AddChild(sternCam);
        Vector3 pos = eye.GlobalPosition + Vector3.Up * 0.4f;
        sternCam.LookAtFromPosition(pos, pos + new Vector3(-0.707f, 0.08f, 0.707f) * 500f, Vector3.Up);
        sternCam.MakeCurrent();
        await CaptureViewport("evac-02-cold-open-stern.png");
        eye.MakeCurrent();
        sternCam.QueueFree();
    }

    private async Task MeasureSteadyFrames(string label, int frameCount)
    {
        for (int i = 0; i < 12; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var deltas = new double[frameCount];
        long prev = Stopwatch.GetTimestamp();
        for (int i = 0; i < frameCount; i++)
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            long now = Stopwatch.GetTimestamp();
            deltas[i] = Stopwatch.GetElapsedTime(prev, now).TotalMilliseconds;
            prev = now;
        }
        Array.Sort(deltas);
        double p50 = deltas[frameCount / 2];
        double p95 = deltas[(int)(frameCount * 0.95)];
        double p99 = deltas[Math.Min(frameCount - 1, (int)(frameCount * 0.99))];
        double max = deltas[^1];
        GD.Print($"FrameTiming {label}: n={frameCount} P50={p50:F2}ms P95={p95:F2}ms P99={p99:F2}ms Max={max:F2}ms");
    }

    private async Task CaptureViewport(string fileName)
    {
        for (int i = 0; i < 6; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        string dir = ProjectSettings.GlobalizePath("res://.godot/validation/evac-captures");
        System.IO.Directory.CreateDirectory(dir);
        using var img = Root.GetTexture().GetImage();
        img.SavePng(System.IO.Path.Combine(dir, fileName));
    }

    private async Task CaptureSpitBeaconApproach(EvacuationClimateInstrument instrument)
    {
        var eye = Player.Lens;
        var cam = new Camera3D { Fov = eye.Fov, Far = eye.Far, Near = eye.Near, Environment = eye.Environment, Compositor = eye.Compositor };
        Game.AddChild(cam);
        Vector3 beaconTop = instrument.GlobalPosition + Vector3.Up * 2.68f;
        Vector3 stand = instrument.GlobalPosition + new Vector3(-28f, 3.2f, 22f);
        cam.LookAtFromPosition(stand, beaconTop - Vector3.Up * 0.4f, Vector3.Up);
        cam.MakeCurrent();
        await CaptureViewport("evac-inst-spit_shoal-beacon-approach.png");
        eye.MakeCurrent();
        cam.QueueFree();
    }

    private async Task CaptureTowerWakeFrame(string fileName, Vector3 dieselWorld)
    {
        var eye = Player.Lens;
        var cam = new Camera3D { Fov = eye.Fov, Far = eye.Far, Near = eye.Near, Environment = eye.Environment, Compositor = eye.Compositor };
        Game.AddChild(cam);
        Vector3 beacon = Station.Beacon.GlobalPosition;
        Vector3 stand = dieselWorld + new Vector3(-8f, 3.5f, 12f);
        cam.LookAtFromPosition(stand, beacon - Vector3.Up * 5.0f, Vector3.Up);
        cam.MakeCurrent();
        await CaptureViewport(fileName);
        eye.MakeCurrent();
        cam.QueueFree();
    }

    private async Task CheckReloadedAct2ToEnd()
    {
        await WaitFor(() => !Game.Voyage.IsPlacing && Player.HasControlInput, "Saved Act 2 reload did not settle.");
        Require(Evac.Phase == EvacuationPhase.RetrieveCores && Evac.CollectedCoreCount == 2,
            $"Expected RetrieveCores with 2/3 cores after cold reload, got {Evac.Phase} ({Evac.CollectedCoreCount}/3).");
        Require(Objectives.CurrentObjectiveId == "retrieve_cores" &&
            Objectives.CurrentPhase == ObjectiveTrackerHud.DisplayPhase.Settled && !Objectives.IsProcessing() &&
            Objectives.GetSubItemStrikeProgress("core_spit") >= 0.99f &&
            Objectives.GetSubItemStrikeProgress("core_legacy") >= 0.99f &&
            Objectives.GetSubItemStrikeProgress("core_kittiwake") == 0f,
            $"Cold reload did not silently restore Act 2 objective state (id='{Objectives.CurrentObjectiveId}', phase={Objectives.CurrentPhase}, proc={Objectives.IsProcessing()}).");
        Require(Station.BeaconPowered && Station.TowerGridPower.BasePower >= 0.99f,
            "Reloaded Act 2 tower must stay awake.");
        Require(Station.Ocean.BaselineEscalation != null,
            "Reloaded Act 2 must restore evacuation baseline wind/rain escalation.");
        float reloadedInterference = Station.MagneticField.SampleAtWorld(Game.Voyage.LocalPosition(new(-560f, 2f, 1260f))).ElectromagneticInterference;
        Require(reloadedInterference is > 0.10f and < 0.55f,
            $"Expected 1/3 remaining electromagnetic interference after cold reload, got {reloadedInterference:F2}.");
        GD.Print($"Cold process reload verified: phase={Evac.Phase}, datasets={Evac.CollectedCoreCount}/3, interference={reloadedInterference:F2}.");
        await ExtractIslandInstrument("kittiwake", EvacuationDirector.FactCoreKittiwake,
            ClimateInstrumentKind.BarographConsole, new(0f, 1660f), verifyDrySpit: false);
        Require(Evac.CollectedCoreCount == 3 && Evac.Phase == EvacuationPhase.RaceToWatch,
            $"Expected RaceToWatch with 3/3 datasets, got {Evac.Phase}.");
        await CheckAct3AndAct4BlackoutBroadcast();
        await CheckEpilogueTransitions();
        GD.Print("Cold-process save/reload -> Act 3 -> Act 4 -> Epilogue verified.");
    }

    private static bool TryReadArg(string[] args, string prefix, out string value)
    {
        foreach (string arg in args)
        {
            if (arg.StartsWith(prefix, StringComparison.Ordinal))
            {
                value = arg[prefix.Length..];
                return true;
            }
        }
        value = null;
        return false;
    }

    private void SendKey(Key key, bool pressed)
    {
        using var input = new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = pressed };
        Input.ParseInputEvent(input);
        Input.FlushBufferedEvents();
    }

    private void TapKey(Key key)
    {
        SendKey(key, true);
        SendKey(key, false);
    }
}
