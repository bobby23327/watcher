using Godot;
using System;
using System.Threading.Tasks;

public partial class LighthouseFoghornTest : AsyncSceneTest
{
    private const float Tick = 1f / 60f;
    private const double GameHourSeconds = IslandClock.DaySeconds / IslandClock.HoursPerDay;

    protected override async Task RunTest()
    {
        CheckWatchBoundaryMath();
        await CheckStationScheduleAndSpace();
        await CheckBoatStarterAndRpmResponse();
        GD.Print("LighthouseFoghornTest passed 4-hour schedule, spatial propagation, starter handoff, and RPM audio curves.");
        Quit();
    }

    private static void CheckWatchBoundaryMath()
    {
        Require(LighthouseFoghorn.ContinuousAdvanceMinutes(239, 240) == 1, "Ordinary 1-minute step must count as 1.");
        Require(LighthouseFoghorn.ContinuousAdvanceMinutes(1439, 0) == 1, "23:59 -> 00:00 midnight wrap must count as 1.");
        Require(LighthouseFoghorn.ContinuousAdvanceMinutes(1435, 3) == 8, "Fast-forward midnight wrap must preserve exact minutes.");
        Require(LighthouseFoghorn.ContinuousAdvanceMinutes(720, 720) == 0, "Unchanged minute must count as 0.");
        Require(LighthouseFoghorn.ContinuousAdvanceMinutes(720, 960) == 0, "Large teleport jump must count as 0.");
        Require(LighthouseFoghorn.ContinuousAdvanceMinutes(960, 959) == 0, "Backward jump must count as 0.");
    }

    private async Task CheckStationScheduleAndSpace()
    {
        var station = GD.Load<PackedScene>("res://world/watch_station.tscn").Instantiate<WatchStation>();
        Root.AddChild(station);
        var eye = new Camera3D { PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off };
        Root.AddChild(eye);
        eye.MakeCurrent();
        await ToSignal(this, SceneTree.SignalName.PhysicsFrame);

        var sound = station.GetNode<Soundscape>("Soundscape");
        var foghorn = sound.Foghorn;
        var mix = sound.Audio;
        int busIdx = AudioServer.GetBusIndex(mix.FoghornBus);
        Require(busIdx >= 0 && AudioServer.GetBusSend(busIdx) == mix.WorldEffectsBus,
            "FoghornBus must route through WorldEffectsBus for effects volume, shelter and submersion filters.");
        Require(AudioServer.IsBusBypassingEffects(busIdx), "FoghornBus effects must stay bypassed while idle.");
        Require(!foghorn.HasPendingBlast, "Initial already-powered scene spawn must not false-blast on frame 0.");

        int arrived = 0;
        float lastDistance = -1f;
        void OnArrived(float d) { arrived++; lastDistance = d; }
        foghorn.BlastArrived += OnArrived;

        // Place listener 686 m from the lighthouse (~2.0 s speed-of-sound propagation delay).
        Vector3 tower = station.Beacon.GlobalPosition;
        eye.GlobalPosition = tower + Vector3.Right * 686f;
        eye.ForceUpdateTransform();

        // 1. Powered OFF for 5 game hours -> must stay completely silent.
        station.SetBeaconPowered(false);
        station.Clock.SetHour(10.25);
        AdvanceClock(station.Clock, 5.0);
        Require(!foghorn.HasPendingBlast && !foghorn.IsProcessing(), "Unpowered lighthouse must never sound the foghorn.");

        // 2. Turning lighthouse ON (false -> true) at 15:15 -> MUST emit immediately and start 4-hour timer!
        station.Clock.SetHour(15.25);
        station.SetBeaconPowered(true);
        Require(foghorn.HasPendingBlast && foghorn.IsProcessing(), "Turning the lighthouse ON must emit foghorn immediately.");

        // Verify speed-of-sound propagation delay (~2.0 s at 686 m) and pause freeze.
        foghorn._Process(1.5);
        Require(arrived == 0, "Foghorn arrived before speed-of-sound delay at 686 m.");
        foghorn.EnvironmentRate = 0f;
        foghorn._Process(10.0);
        Require(arrived == 0, "Paused foghorn wavefront must not advance.");
        foghorn.EnvironmentRate = 1f;
        foghorn._Process(0.6);
        Require(arrived == 1 && Mathf.Abs(lastDistance - 686f) < 2f, $"Expected arrival near 686 m, got count={arrived}, d={lastDistance:F1}.");
        Require(!AudioServer.IsBusBypassingEffects(busIdx), "FoghornBus spatial DSP must activate during blast.");

        var direct = foghorn.GetNode<AudioStreamPlayer3D>("DirectBlast");
        var cliff = foghorn.GetNode<AudioStreamPlayer3D>("CliffEcho");
        var sea = foghorn.GetNode<AudioStreamPlayer3D>("SeaTail");
        Require(direct.Bus == mix.FoghornBus && direct.VolumeLinear > 0.05f, "Direct blast must play with audible gain.");
        float midCutoff = ((AudioEffectLowPassFilter)AudioServer.GetBusEffect(busIdx, 0)).CutoffHz;

        // Advance past cliff echo and sea tail delays (~1.6 s) and verify offset 3D spatial anchors.
        foghorn._Process(1.6);
        Require(cliff.Stream != null && sea.Stream != null, "Coastal cliff echo and sea tail must trigger after direct wave.");
        Require(cliff.GlobalPosition.DistanceTo(direct.GlobalPosition) > 40f && sea.GlobalPosition.DistanceTo(cliff.GlobalPosition) > 40f,
            "Spatial echoes must radiate from distinct azimuths around the listener.");

        // Move far offshore (3500 m) and verify air-absorption filter darkens smoothly and level drops.
        float nearVol = direct.VolumeLinear;
        eye.GlobalPosition = tower + Vector3.Right * 3500f;
        eye.ForceUpdateTransform();
        foghorn._Process(0.05);
        float farCutoff = ((AudioEffectLowPassFilter)AudioServer.GetBusEffect(busIdx, 0)).CutoffHz;
        Require(farCutoff < midCutoff * 0.5f && direct.VolumeLinear < nearVol * 0.5f,
            $"Far offshore must attenuate and darken air filter (cutoff {midCutoff:F0}->{farCutoff:F0} Hz, vol {nearVol:F3}->{direct.VolumeLinear:F3}).");

        // 3. Re-calling SetBeaconPowered(true) while already ON must NOT double-blast or reset timer.
        station.SetBeaconPowered(true);
        Require(!foghorn.HasPendingBlast, "Setting BeaconPowered=true when already ON must be idempotent.");

        // 4. Clock teleport / SetHour jump must NOT count toward elapsed 4-hour timer or false-trigger.
        station.Clock.SetHour(19.99);
        Require(!foghorn.HasPendingBlast, "Clock teleport / restore must not false-trigger foghorn.");

        // 5. Timer started at ignition: advancing 3h50m (crossing 20:00 and 00:00!) must NOT trigger yet;
        //    reaching exact 4h00m (240 game minutes) MUST trigger!
        eye.GlobalPosition = tower + Vector3.Right * 50f;
        eye.ForceUpdateTransform();
        station.Clock.SetHour(19.50);
        station.SetBeaconPowered(false);
        station.SetBeaconPowered(true); // immediate blast #0 at 19:30, starts 4-hour timer
        Require(foghorn.HasPendingBlast, "Re-enabling lighthouse must emit immediately.");
        foghorn._Process(0.5); // deliver immediate blast
        int baseline = arrived;

        AdvanceClock(station.Clock, 3.8); // 19:30 -> 23:18 (crosses 20:00, only 3h48m elapsed)
        Require(!foghorn.HasPendingBlast, "Timer must count 4 hours from ignition, not wall-clock 20:00.");
        AdvanceClock(station.Clock, 0.25); // 23:18 -> 23:33 (crosses 4h00m since 19:30!)
        Require(foghorn.HasPendingBlast, "Timer must emit exactly 4 game hours after ignition.");
        foghorn._Process(0.5);
        Require(arrived == baseline + 1, "Expected 4-hour post-ignition blast to arrive.");

        // 6. Turning OFF resets timer; direct Beacon.Powered = true also fires immediately and runs 4-hour cadence (6x in 24h).
        foghorn.BlastArrived -= OnArrived;
        int watchBlasts = 0;
        foghorn.BlastArrived += _ => watchBlasts++;
        station.Beacon.Powered = false;
        station.Clock.SetHour(21.50);
        station.Beacon.Powered = true; // immediate blast #1 at 21:30 via direct LighthouseBeacon.Powered
        foghorn._Process(0.5);
        Require(watchBlasts == 1, $"Expected immediate ignition blast (count=1), got {watchBlasts}.");
        for (int step = 0; step <= 24 * 60; step++)
        {
            station.Clock._Process(GameHourSeconds / 60.0);
            if (foghorn.HasPendingBlast) foghorn._Process(0.5);
        }
        Require(watchBlasts == 7, $"Expected 1 ignition blast + 6 four-hour blasts over 24h (total 7), got {watchBlasts}.");

        station.Free();
        eye.Free();
    }

    private async Task CheckBoatStarterAndRpmResponse()
    {
        var boat = GD.Load<PackedScene>("res://game/voyage/boat/survey_boat.tscn").Instantiate<SurveyBoat>();
        Root.AddChild(boat);
        await ToSignal(this, SceneTree.SignalName.PhysicsFrame);

        var feedback = boat.GetNode<BoatFeedback>("Deck/Feedback");
        var engine = feedback.GetNode<AudioStreamPlayer3D>("Engine");
        var load = feedback.GetNode<AudioStreamPlayer3D>("EngineLoad");
        var starter = feedback.GetNode<AudioStreamPlayer3D>("Starter");
        Require(starter.Stream != null && starter.Stream.GetLength() > 1.0,
            "Boat starter must load the mastered crank+catch audio clip.");

        // 1. Cut engine -> verify wind-down, then crank starter -> verify starter plays & hands off to running idle.
        Require(!boat.ToggleEngine(), "First toggle should turn running engine off.");
        for (int i = 0; i < 45; i++)
            StepMechanical(boat, BoatEngineMode.Off, Mathf.Max(0f, 800f - i * 25f), 0f, feedback);
        Require(!engine.Playing, "Engine must fade out and stop when turned off.");

        Require(boat.ToggleEngine(), "Second toggle must engage starter.");
        Require(starter.Playing, "Starter clip must play on ignition crank.");
        for (int i = 0; i < 15; i++)
            StepMechanical(boat, BoatEngineMode.Starting, 420f, 0f, feedback);
        Require(!engine.Playing, "Idle loop must stay quiet during starter cranking so crank beats stay crisp.");

        for (int i = 0; i < 50; i++)
            StepMechanical(boat, BoatEngineMode.Running, BoatEngine.IdleRpm, 0f, feedback);
        Require(engine.Playing, "Idle loop must fade in smoothly after starter catches.");
        float idleDb = engine.VolumeDb;
        float idlePitch = engine.PitchScale;

        // 2. Ramp RPM from Idle (800) -> Mid (3150) -> Rated (5500) -> Ventilated Overrev (6150).
        for (int i = 0; i < 50; i++)
            StepMechanical(boat, BoatEngineMode.Running, 3150f, 0.5f, feedback);
        float midDb = engine.VolumeDb;
        float midPitch = engine.PitchScale;

        for (int i = 0; i < 50; i++)
            StepMechanical(boat, BoatEngineMode.Running, BoatEngine.RatedRpm, 1f, feedback);
        float ratedDb = engine.VolumeDb;
        float ratedPitch = engine.PitchScale;
        Require(load.Playing && load.PitchScale > midPitch, "High RPM must engage the muscular load layer at higher pitch.");

        for (int i = 0; i < 30; i++)
            StepMechanical(boat, BoatEngineMode.Running, 6150f, 0.2f, feedback);
        float overrevPitch = engine.PitchScale;

        Require(midDb > idleDb + 4f && ratedDb > midDb + 4f,
            $"Volume must rise clearly with RPM (idle {idleDb:F1} -> mid {midDb:F1} -> rated {ratedDb:F1} dB).");
        Require(midPitch > idlePitch + 0.35f && ratedPitch > midPitch + 0.35f && overrevPitch > ratedPitch + 0.08f,
            $"Pitch must rise clearly with RPM (idle {idlePitch:F2} -> mid {midPitch:F2} -> rated {ratedPitch:F2} -> overrev {overrevPitch:F2}).");

        boat.Free();
    }

    private static void StepMechanical(SurveyBoat boat, BoatEngineMode mode, float rpm, float load, BoatFeedback feedback)
    {
        var sample = new BoatTelemetry(0, 0f, 0f, 0f, BoatGear.Neutral, 0f, mode, rpm, load, 1f, 0f, 0f, Vector3.Down, Vector3.Zero, Vector3.Zero);
        feedback.PresentMechanical(sample, shifted: false, leverTremor: 0f, default, scrub: 0f, authority: 1f, surfAudio: 0f, delta: Tick);
    }

    private static void AdvanceClock(IslandClock clock, double gameHours)
    {
        int steps = Math.Max(1, (int)Math.Ceiling(gameHours * 60.0));
        double stepSeconds = gameHours * GameHourSeconds / steps;
        for (int i = 0; i < steps; i++) clock._Process(stepSeconds);
    }

    private static void Require(bool condition, string failure)
    {
        if (!condition) throw new InvalidOperationException(failure);
    }
}
