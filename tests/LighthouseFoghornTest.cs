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
        Require(LighthouseFoghorn.CrossedWatchBoundary(239, 240), "03:59 -> 04:00 must trigger.");
        Require(LighthouseFoghorn.CrossedWatchBoundary(479, 480), "07:59 -> 08:00 must trigger.");
        Require(LighthouseFoghorn.CrossedWatchBoundary(719, 720), "11:59 -> 12:00 must trigger.");
        Require(LighthouseFoghorn.CrossedWatchBoundary(959, 960), "15:59 -> 16:00 must trigger.");
        Require(LighthouseFoghorn.CrossedWatchBoundary(1199, 1200), "19:59 -> 20:00 must trigger.");
        Require(LighthouseFoghorn.CrossedWatchBoundary(1439, 0), "23:59 -> 00:00 midnight wrap must trigger.");
        Require(LighthouseFoghorn.CrossedWatchBoundary(958, 962), "Fast-forward step crossing 16:00 must trigger.");
        Require(!LighthouseFoghorn.CrossedWatchBoundary(720, 721), "Ordinary minute must not trigger.");
        Require(!LighthouseFoghorn.CrossedWatchBoundary(720, 960), "Large teleport jump must not trigger.");
        Require(!LighthouseFoghorn.CrossedWatchBoundary(960, 959), "Backward jump must not trigger.");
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

        int arrived = 0;
        float lastDistance = -1f;
        void OnArrived(float d) { arrived++; lastDistance = d; }
        foghorn.BlastArrived += OnArrived;

        // Place listener 686 m from the lighthouse (~2.0 s speed-of-sound propagation delay).
        Vector3 tower = station.Beacon.GlobalPosition;
        eye.GlobalPosition = tower + Vector3.Right * 686f;
        eye.ForceUpdateTransform();

        // 1. Powered OFF across 16:00 -> must NOT emit.
        station.SetBeaconPowered(false);
        station.Clock.SetHour(15.96);
        AdvanceClock(station.Clock, 0.08);
        Require(!foghorn.HasPendingBlast && !foghorn.IsProcessing(), "Unpowered lighthouse must never sound the foghorn.");

        // 2. Powered ON + SetHour cut onto 16:00 -> cut must NOT false-trigger.
        station.SetBeaconPowered(true);
        station.Clock.SetHour(16.0);
        Require(!foghorn.HasPendingBlast, "Clock teleport / restore must not false-trigger foghorn.");

        // 3. Powered ON + normal progression across 20:00 -> emits and arrives after ~2.0 s!
        station.Clock.SetHour(19.95);
        AdvanceClock(station.Clock, 0.08);
        Require(foghorn.HasPendingBlast && foghorn.IsProcessing(), "Powered lighthouse must emit on crossing 20:00.");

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

        // Verify 24-hour full cycle fires exactly 6 times (every 4 game hours).
        foghorn.BlastArrived -= OnArrived;
        int watchBlasts = 0;
        foghorn.BlastArrived += _ => watchBlasts++;
        eye.GlobalPosition = tower + Vector3.Right * 50f;
        eye.ForceUpdateTransform();
        station.Clock.SetHour(0.01);
        for (int step = 0; step < 24 * 60; step++)
        {
            station.Clock._Process(GameHourSeconds / 60.0);
            if (foghorn.HasPendingBlast) foghorn._Process(0.5);
        }
        Require(watchBlasts == 6, $"Expected exactly 6 blasts in 24 game hours, got {watchBlasts}.");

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
