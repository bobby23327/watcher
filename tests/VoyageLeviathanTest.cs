using Godot;
using System;
using System.IO;
using System.Threading.Tasks;
using Watcher.Domain.Voyage;

public partial class VoyageLeviathanTest : AsyncSceneTest
{
    private const string GameScene = "res://game/main.tscn";
    private const float ProbeTide = 0.2f;
    private readonly string _savePath = $"user://leviathan-test-{Guid.NewGuid():N}.json";
    private Main _game;

    protected override async Task RunTest()
    {
        bool capture = Array.IndexOf(OS.GetCmdlineUserArgs(), "--capture") >= 0;
        string outputDir = ProjectSettings.GlobalizePath("res://.godot/leviathan-qa");
        if (capture) Directory.CreateDirectory(outputDir);

        try
        {
            CheckConfigResource();
            await CheckLiveVoyageLeviathan(capture, outputDir);
            GD.Print("VoyageLeviathanTest PASSED all lighthouse trigger, 1->3 escalation, breach parabola, 360 ring wave, boat roll, false-bottom sounding, debug panel, and lifecycle checks.");
        }
        finally
        {
            if (GodotObject.IsInstanceValid(_game))
            {
                var exiting = _game;
                if (RenderingServer.GetRenderingDevice() != null) RenderingServer.ForceSync();
                exiting.QueueFree();
                await ToSignal(exiting, Node.SignalName.TreeExited);
                await ToSignal(this, SceneTree.SignalName.ProcessFrame);
                if (RenderingServer.GetRenderingDevice() != null) RenderingServer.ForceSync();
                _game = null;
            }
            string path = ProjectSettings.GlobalizePath(_savePath);
            if (File.Exists(path)) File.Delete(path);
            if (File.Exists(path + ".bak")) File.Delete(path + ".bak");
        }
        Quit();
    }

    private static void CheckConfigResource()
    {
        var dyn = VoyageDynamicsConfig.LoadDefault();
        Check(dyn.LeviathanEnabled, "Default voyage dynamics config must enable Leviathan.");
        var cfg = dyn.ResolveLeviathan();
        var settings = cfg.ToSettings();
        Check(settings.Enabled && cfg.RequireLighthouseLit && cfg.MaxBeastCount == 3,
            "Leviathan default config must require lighthouse ignition and cap at 3 beasts.");
    }

    private async Task CheckLiveVoyageLeviathan(bool capture, string outputDir)
    {
        _game = GD.Load<PackedScene>(GameScene).Instantiate<Main>();
        _game.SuspendOnFocusLoss = false;
        _game.VoyageSavePath = _savePath;
        Root.AddChild(_game);
        await Ticks(6);

        var voyage = _game.Voyage;
        var sea = _game.Station.Ocean.Sea;
        var leviathans = voyage.Leviathans ?? throw new InvalidOperationException("Leviathan director missing.");
        Check(ReferenceEquals(sea.LeviathanController, leviathans), "Sea.LeviathanController must reference voyage leviathan director.");

        voyage.Whirlpools.AutoSpawnEnabled = false;
        voyage.Whirlpools.ClearAll();
        voyage.RogueWaves.AutoSpawnEnabled = false;
        voyage.RogueWaves.ClearAll();

        // 1. Verify lighthouse gate: dormant before lighthouse is lit, awakens Beast #1 when lit!
        _game.Station.SetBeaconPowered(false);
        leviathans.BypassLighthouse = false;
        leviathans.Reset();
        await Ticks(4);
        Check(!leviathans.IsUnlocked && leviathans.ActiveBeastCount == 0,
            $"Leviathans must stay dormant before lighthouse ignition (unlocked={leviathans.IsUnlocked}, count={leviathans.ActiveBeastCount}).");

        _game.Station.SetBeaconPowered(true);
        await Ticks(6);
        Check(leviathans.IsUnlocked && leviathans.TargetBeastCount == 1,
            $"Lighting the lighthouse must unlock TargetBeastCount=1 (unlocked={leviathans.IsUnlocked}, target={leviathans.TargetBeastCount}).");
        Check(leviathans.ActiveBeastCount == 1,
            $"Expected 1 active leviathan immediately after lighting the lighthouse, got {leviathans.ActiveBeastCount}.");

        // 2. Verify late-game 1 -> 2 -> 3 population escalation via campaign cores.
        var journal = voyage.Investigation ?? throw new InvalidOperationException("Voyage investigation journal missing.");
        journal.RecordFact("evac.tower-awake", "watch-04.evac-wake", 960);
        journal.RecordFact("evac.core-legacy", "legacy.relay-core", 965);
        await Ticks(3);
        Check(leviathans.TargetBeastCount == 2, $"Expected TargetBeastCount=2 after 1st core, got {leviathans.TargetBeastCount}.");
        journal.RecordFact("evac.core-kittiwake", "kittiwake.relay-core", 970);
        await Ticks(3);
        Check(leviathans.TargetBeastCount == 3, $"Expected TargetBeastCount=3 after 2nd core, got {leviathans.TargetBeastCount}.");
        journal.RecordFact("evac.core-spit", "spit.relay-core", 975);
        await Ticks(3);
        Check(leviathans.TargetBeastCount == 3 && leviathans.Escalation01 >= 0.99f,
            $"Expected max 3 beasts and full escalation at 3 cores, got target={leviathans.TargetBeastCount}, esc={leviathans.Escalation01:F2}.");

        // 3. Open deep water test: natural breach arc -> splashdown -> 360° giant ring wave -> boat roll.
        leviathans.AutoSpawnEnabled = false;
        leviathans.ClearAll();
        Vector2 openChart = FindOpenDeepWater(voyage.Chart, leviathans.Config, sea.TideLevel);
        Vector2 openLocal = openChart - voyage.Origin;
        voyage.Boat.Place(new Vector3(openLocal.X, sea.GlobalPosition.Y + sea.TideLevel, openLocal.Y),
            0f, Vector2.Zero, BoatMooring.Free, Vector2.Zero, 0f);
        _game.Player.TakeHelm(voyage.Boat.Seat, 0f, -0.04f);
        await Ticks(6);

        openLocal = openChart - voyage.Origin;
        bool spawned = leviathans.TrySpawnActionAtWorld(LeviathanActionKind.BreachSlam,
            openLocal + new Vector2(0f, -72f), Vector2.Right, openLocal, ignoreClearance: true, out _, out string reason);
        Check(spawned, $"Failed to spawn BreachSlam: {reason}");

        float maxBeastHeight = -20f;
        float maxSpineArch = 0f;
        bool sawRingWave = false;
        float peakRingLift = 0f;
        float maxBoatRoll = 0f;
        for (int f = 0; f < 560; f++)
        {
            await Ticks(1);
            if (TryPrimaryView(leviathans, out var primary))
            {
                maxBeastHeight = Mathf.Max(maxBeastHeight, primary.HeightMeters);
                maxSpineArch = Mathf.Max(maxSpineArch, primary.SpineArch);
            }
            if (TryPrimaryRing(sea, out var slot))
            {
                sawRingWave = true;
                peakRingLift = Mathf.Max(peakRingLift, slot.Height * slot.Strength);
            }
            maxBoatRoll = Mathf.Max(maxBoatRoll, Mathf.Abs(voyage.Boat.GlobalRotation.Z));
            if (sawRingWave && maxBoatRoll > Mathf.DegToRad(4.5f) && f > 420) break;
        }
        Check(maxBeastHeight > 12f, $"Expected natural airborne breach peak > 12 m, got {maxBeastHeight:F2} m.");
        Check(maxSpineArch > 0.25f, $"Expected realistic parabolic spine arch > 0.25, got {maxSpineArch:F2}.");
        Check(sawRingWave && peakRingLift > 2.5f, $"Expected splashdown to create a giant 360° ring wave > 2.5 m (seen={sawRingWave}, peak={peakRingLift:F2}).");
        Check(maxBoatRoll > Mathf.DegToRad(3.5f), $"Expected expanding 360° ring wave to noticeably roll the boat, got {Mathf.RadToDeg(maxBoatRoll):F2} deg.");
        GD.Print($"Breach & RingWave OK: peakHeight={maxBeastHeight:F1}m, spineArch={maxSpineArch:F2}, ringHeight={peakRingLift:F2}m, boatRoll={Mathf.RadToDeg(maxBoatRoll):F1}deg.");

        // 4. False-bottom sounding check during UnderHullStalk.
        leviathans.ClearAll();
        openLocal = openChart - voyage.Origin;
        Check(leviathans.TrySpawnActionAtWorld(LeviathanActionKind.UnderHullStalk,
            openLocal + new Vector2(0f, -12f), Vector2.Down, openLocal, ignoreClearance: true, out _, out reason),
            $"Failed to spawn UnderHullStalk: {reason}");
        bool sawFalseBottom = false;
        for (int f = 0; f < 180; f++)
        {
            await Ticks(1);
            if (leviathans.TrySampleFalseBottomDepth(openChart, out float backDepth) && backDepth is >= 4.5f and <= 9.6f)
            {
                sawFalseBottom = true;
                break;
            }
        }
        Check(sawFalseBottom, "Expected UnderHullStalk beneath the boat to report a shallow false-bottom sounding.");

        // 5. Visual QA capture if requested on D3D12.
        if (capture && RenderingServer.GetRenderingDevice() != null)
            await CaptureVisualReview(voyage, sea, leviathans, openChart, outputDir);

        // 6. Debug panel integration check.
        await CheckDebugPanel(leviathans);

        leviathans.ClearAll();
        await Ticks(4);
        Check(leviathans.ActiveBeastCount == 0 && sea.ActiveRingWaveCount == 0,
            "Expected full convergence to 0 beasts and 0 ring waves after ClearAll().");
    }

    private async Task CaptureVisualReview(VoyageRuntime voyage, Ocean sea, VoyageLeviathanDirector leviathans,
        Vector2 openChart, string outputDir)
    {
        var clock = _game.Station.Clock;
        _game.Station.Ocean.ReplayPreview(WeatherPreset.Squall);
        clock.SetHour(14.5);
        leviathans.ClearAll();
        voyage.RogueWaves.ClearAll();
        voyage.Whirlpools.ClearAll();
        await Ticks(10);

        Vector2 boatLocal = openChart - voyage.Origin;
        float seaY = sea.GlobalPosition.Y + sea.TideLevel;
        voyage.Boat.Tie(new Vector3(boatLocal.X, seaY, boatLocal.Y), 0f);
        _game.Player.TakeHelm(voyage.Boat.Seat, 0f, -0.02f);
        await Ticks(6);

        var cam = new Camera3D { Current = true, Fov = 60f };
        Root.AddChild(cam);
        try
        {
            // Shot 1: Near-apex mid-air 38m articulated soft-body leviathan forming a full living rainbow arch!
            boatLocal = openChart - voyage.Origin;
            Vector2 breachStart = boatLocal + new Vector2(-18f, -92f);
            leviathans.TrySpawnActionAtWorld(LeviathanActionKind.BreachSlam, breachStart, Vector2.Right, boatLocal, true, out _, out _);
            bool savedApex = false;
            bool savedDive = false;
            for (int f = 0; f < 420; f++)
            {
                await Ticks(1);
                if (!TryPrimaryView(leviathans, out var primary)) continue;
                Vector2 liveLocal = new Vector2(primary.ChartX, primary.ChartZ) - voyage.Origin;
                if (!savedApex && primary.IsAirborne && primary.HeightMeters > 14.2f && primary.VelocityY <= 3.0f)
                {
                    cam.GlobalPosition = new Vector3(liveLocal.X + 14f, seaY + 13f, liveLocal.Y + 62f);
                    cam.LookAt(new Vector3(liveLocal.X, seaY + primary.HeightMeters * 0.68f, liveLocal.Y), Vector3.Up);
                    await Ticks(2);
                    await CaptureShot(Path.Combine(outputDir, "01_breach_airborne_arc.png"));
                    savedApex = true;
                }
                else if (savedApex && !savedDive && primary.VelocityY < -11.0f && primary.HeightMeters > 3.5f)
                {
                    cam.GlobalPosition = new Vector3(liveLocal.X + 18f, seaY + 12f, liveLocal.Y + 62f);
                    cam.LookAt(new Vector3(liveLocal.X, seaY + 7.5f, liveLocal.Y), Vector3.Up);
                    await Ticks(2);
                    await CaptureShot(Path.Combine(outputDir, "05_breach_dive_tail_arch.png"));
                    savedDive = true;
                    break;
                }
            }

            // Shot 2: Colossal splashdown water column, spray crown & freshly forming 360° ring wave!
            for (int f = 0; f < 240; f++)
            {
                await Ticks(1);
                if (TryPrimaryRing(sea, out var ring) && ring.RadiusMeters >= 24f)
                {
                    Vector2 rc = new Vector2(ring.ChartX, ring.ChartZ) - voyage.Origin;
                    cam.GlobalPosition = new Vector3(rc.X + 42f, seaY + 22f, rc.Y + 86f);
                    cam.LookAt(new Vector3(rc.X, seaY + 4.5f, rc.Y), Vector3.Up);
                    await Ticks(2);
                    await CaptureShot(Path.Combine(outputDir, "02_splashdown_crown_and_ring.png"));
                    break;
                }
            }

            // Shot 3: Helm view facing the towering expanding 360° ring wave wall rolling toward the boat!
            cam.Current = false;
            _game.Player.Lens.MakeCurrent();
            for (int f = 0; f < 220; f++)
            {
                await Ticks(1);
                if (TryPrimaryRing(sea, out var ring) && ring.RadiusMeters >= 60f)
                {
                    await Ticks(3);
                    await CaptureShot(Path.Combine(outputDir, "03_helm_expanding_ring_wave.png"));
                    break;
                }
            }

            // Shot 4: Three simultaneous breaching leviathans (late-game max 3 beasts!).
            cam.MakeCurrent();
            leviathans.ClearAll();
            boatLocal = openChart - voyage.Origin;
            leviathans.TrySpawnActionAtWorld(LeviathanActionKind.BreachSlam, boatLocal + new Vector2(-55f, -110f), Vector2.Right, boatLocal, true, out _, out _);
            await Ticks(18);
            leviathans.TrySpawnActionAtWorld(LeviathanActionKind.BreachSlam, boatLocal + new Vector2(40f, -125f), Vector2.Left, boatLocal, true, out _, out _);
            await Ticks(18);
            leviathans.TrySpawnActionAtWorld(LeviathanActionKind.BreachSlam, boatLocal + new Vector2(0f, -155f), new Vector2(0.7f, 0.7f).Normalized(), boatLocal, true, out _, out _);
            for (int f = 0; f < 240; f++)
            {
                await Ticks(1);
                if (CountAirborneBeasts(leviathans) >= 2 && leviathans.ActiveBeastCount >= 3)
                {
                    cam.GlobalPosition = new Vector3(boatLocal.X, seaY + 26f, boatLocal.Y + 12f);
                    cam.LookAt(new Vector3(boatLocal.X, seaY + 8f, boatLocal.Y - 125f), Vector3.Up);
                    await Ticks(3);
                    await CaptureShot(Path.Combine(outputDir, "04_three_leviathans_breach.png"));
                    break;
                }
            }
        }
        finally
        {
            cam.Current = false;
            cam.QueueFree();
            _game.Player.Lens.MakeCurrent();
            await Ticks(3);
        }
    }

    private async Task CheckDebugPanel(VoyageLeviathanDirector leviathans)
    {
        PressKey(Key.Quoteleft);
        await Ticks(2);
        var console = _game.DebugConsole ?? throw new InvalidOperationException("DebugConsole did not open.");
        console.ShowPanel(DebugSeaPanel.Id);
        await Ticks(1);

        var autoToggle = console.FindChild("LeviathanAuto", true, false) as CheckButton
            ?? throw new InvalidOperationException("Missing LeviathanAuto toggle.");
        var bypassToggle = console.FindChild("LeviathanBypass", true, false) as CheckButton
            ?? throw new InvalidOperationException("Missing LeviathanBypass toggle.");
        var breachBtn = console.FindChild("LeviathanBtn0", true, false) as Button
            ?? throw new InvalidOperationException("Missing LeviathanBtn0 button.");
        var clearBtn = console.FindChild("LeviathanClear", true, false) as Button
            ?? throw new InvalidOperationException("Missing LeviathanClear button.");

        autoToggle.ButtonPressed = false;
        bypassToggle.ButtonPressed = true;
        await Ticks(1);
        Check(!leviathans.AutoSpawnEnabled && leviathans.BypassLighthouse, "Debug panel toggles must update leviathan director.");

        breachBtn.EmitSignal(BaseButton.SignalName.Pressed);
        await Ticks(3);
        Check(leviathans.ActiveBeastCount >= 1, "Debug panel Breach button must spawn a live leviathan.");

        clearBtn.EmitSignal(BaseButton.SignalName.Pressed);
        await Ticks(2);
        Check(leviathans.ActiveBeastCount == 0 && leviathans.ActiveRingWaveCount == 0,
            "Debug panel Clear button must clear all leviathans and ring waves.");

        PressKey(Key.Quoteleft);
        await Ticks(2);
    }

    private async Task CaptureShot(string path)
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var img = Root.GetTexture().GetImage();
        var err = img.SavePng(path);
        Check(err == Error.Ok, $"Failed to save screenshot {path}: {err}");
        GD.Print($"Saved Leviathan QA screenshot: {path}");
    }

    private void PressKey(Key key)
    {
        using var input = new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true };
        Root.PushInput(input);
        input.Pressed = false;
        Root.PushInput(input);
    }

    private static Vector2 FindOpenDeepWater(VoyageChart chart, LeviathanConfig config, float tide)
    {
        var placement = new LeviathanPlacement(chart, p => chart.DepthAt(p) + tide);
        for (int gx = -4; gx <= 4; gx++)
        for (int gz = -4; gz <= 4; gz++)
        {
            Vector2 p = new(gx * 700f + 350f, gz * 700f + 350f);
            if (placement.IsWaterSafe(p, config.MinWaterDepthMeters + 6f, config, out _) &&
                placement.IsWaterSafe(p + new Vector2(0f, -120f), config.MinWaterDepthMeters + 6f, config, out _))
                return p;
        }
        throw new InvalidOperationException("No clear deep water site found for Leviathan test.");
    }

    private async Task Ticks(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(this, SceneTree.SignalName.PhysicsFrame);
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private static bool TryPrimaryView(VoyageLeviathanDirector director, out LeviathanAgentView view)
    {
        var views = director.Views;
        if (views.Length == 0) { view = default; return false; }
        view = views[0];
        return true;
    }

    private static bool TryPrimaryRing(Ocean sea, out RingWaveSlot slot)
    {
        var rings = sea.ActiveRingWaves;
        if (rings.Length == 0) { slot = default; return false; }
        slot = rings[0];
        return true;
    }

    private static int CountAirborneBeasts(VoyageLeviathanDirector director)
    {
        int n = 0;
        var views = director.Views;
        for (int i = 0; i < views.Length; i++) if (views[i].IsAirborne) n++;
        return n;
    }
}
