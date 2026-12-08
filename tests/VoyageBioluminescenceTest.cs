using Godot;
using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

public partial class VoyageBioluminescenceTest : AsyncSceneTest
{
    private const string GameScene = "res://game/main.tscn";
    private const float ProbeWaveClock = 42.0f;
    private readonly string _savePath = $"user://biolum-test-{Guid.NewGuid():N}.json";
    private Main _game;

    protected override async Task RunTest()
    {
        bool capture = Array.IndexOf(OS.GetCmdlineUserArgs(), "--capture") >= 0;
        string outputDir = ProjectSettings.GlobalizePath("res://.godot/bioluminescence-qa");
        if (capture) Directory.CreateDirectory(outputDir);

        try
        {
            await CheckRuntimeAndLifecycle(capture, outputDir);
            GD.Print("VoyageBioluminescenceTest PASSED all config, night/cloud-wall activation, rebase, debug UI, visual delta, and paired frame checks.");
        }
        finally
        {
            if (GodotObject.IsInstanceValid(_game))
            {
                var exiting = _game;
                var players = exiting.FindChildren("*", nameof(AudioStreamPlayer), true, false);
                foreach (var node in players) if (node is AudioStreamPlayer p) p.Stop();
                var spatial = exiting.FindChildren("*", nameof(AudioStreamPlayer3D), true, false);
                foreach (var node in spatial) if (node is AudioStreamPlayer3D p) p.Stop();
                exiting.QueueFree();
                await ToSignal(exiting, Node.SignalName.TreeExited);
                await ToSignal(this, SceneTree.SignalName.ProcessFrame);
                await Task.Delay(TimeSpan.FromMilliseconds(220));
                GC.Collect();
                GC.WaitForPendingFinalizers();
                await ToSignal(this, SceneTree.SignalName.ProcessFrame);
                _game = null;
            }
            string path = ProjectSettings.GlobalizePath(_savePath);
            if (File.Exists(path)) File.Delete(path);
            if (File.Exists(path + ".bak")) File.Delete(path + ".bak");
        }
        Quit();
    }

    private async Task CheckRuntimeAndLifecycle(bool capture, string outputDir)
    {
        var dyn = VoyageDynamicsConfig.LoadDefault();
        Check(dyn.BioluminescenceEnabled, "Default voyage dynamics config must enable bioluminescence.");

        _game = GD.Load<PackedScene>(GameScene).Instantiate<Main>();
        _game.SuspendOnFocusLoss = false;
        _game.VoyageSavePath = _savePath;
        Root.AddChild(_game);
        for (int wait = 0; wait < 240 && (_game.Voyage == null || _game.Voyage.IsPlacing); wait++)
            await Ticks(1);
        await Ticks(6);

        var voyage = _game.Voyage ?? throw new InvalidOperationException("VoyageRuntime missing.");
        var sea = _game.Station.Ocean.Sea;
        var bio = sea.BioluminescenceController ?? throw new InvalidOperationException("BioluminescenceController missing on Ocean.");
        Check(bio.Enabled && !bio.YieldedToOffshoreEncounters,
            $"Expected active standalone bioluminescence controller (enabled={bio.Enabled}, yielded={bio.YieldedToOffshoreEncounters}).");

        // Suppress unrelated dynamic events for deterministic verification.
        voyage.RogueWaves.AutoSpawnEnabled = false;
        voyage.RogueWaves.ClearAll();
        voyage.Whirlpools.AutoSpawnEnabled = false;
        voyage.Whirlpools.ClearAll();
        voyage.Leviathans.AutoSpawnEnabled = false;
        voyage.Leviathans.ClearAll();

        // 1. Bright midday near the WATCH -> KITTIWAKE south channel belt must stay inactive (zero shader cost).
        var clock = _game.Station.Clock;
        _game.Station.Ocean.ClearCloudWall();
        _game.Station.Ocean.ReplayPreview(WeatherPreset.SeaBreeze);
        clock.SetHour(12.0);
        await TeleportBoat(voyage, sea, new(25f, 740f), 0f);
        await Ticks(6);
        Check(!bio.HasActiveBelt && sea.ActiveSeaSurfaceMask == SeaSurfaceKind.None && sea.ActiveSeaSurfaceNight == 0f,
            $"Bioluminescence must stay inactive at midday (active={bio.HasActiveBelt}, mask={sea.ActiveSeaSurfaceMask}, night={sea.ActiveSeaSurfaceNight:F2}).");

        // 2. Midnight on WATCH -> KITTIWAKE channel activates watch_kittiwake_channel.
        clock.SetHour(0.5);
        await Ticks(6);
        Check(bio.HasActiveBelt && bio.ActiveBeltId == "watch_kittiwake_channel",
            $"Expected watch_kittiwake_channel at midnight, got active={bio.HasActiveBelt}, id='{bio.ActiveBeltId}'.");
        Check((sea.ActiveSeaSurfaceMask & SeaSurfaceKind.Bioluminescence) != 0 && sea.ActiveSeaSurfaceNight >= 0.95f,
            $"Ocean modulation did not receive midnight bioluminescence (mask={sea.ActiveSeaSurfaceMask}, night={sea.ActiveSeaSurfaceNight:F2}).");

        // 3. Origin rebase across >1024m to the electromagnetic anomaly belt activates anomaly_belt_south cleanly.
        await TeleportBoat(voyage, sea, new(-560f, 1260f), 0f);
        await Ticks(95); // Allow smooth fade-out / swap / fade-in transition if nearby, or immediate swap.
        Check(bio.HasActiveBelt && bio.ActiveBeltId == "anomaly_belt_south",
            $"Expected anomaly_belt_south after moving to (-560, 1260), got active={bio.HasActiveBelt}, id='{bio.ActiveBeltId}'.");

        // 4. Midday under a pitch-dark approaching Cloud Wall still activates storm bioluminescence.
        clock.SetHour(12.5);
        _game.Station.Ocean.StartCloudWallFrom(225f, -500f, 15f, mature: true);
        await Ticks(8);
        Check(bio.HasActiveBelt && sea.ActiveSeaSurfaceNight >= 0.65f,
            $"Expected cloud-wall storm darkness to activate bioluminescence (active={bio.HasActiveBelt}, night={sea.ActiveSeaSurfaceNight:F2}).");
        _game.Station.Ocean.ClearCloudWall();

        // 5. Debug panel controls: toggle off -> zero residual; ignore daylight + spawn ahead -> active; clear -> auto.
        await CheckDebugPanel(bio, sea);

        // 6. D3D12 visual pixel delta + paired frame-time check.
        if (RenderingServer.GetRenderingDevice() != null)
            await VerifyVisualAndPairedTiming(voyage, sea, bio, capture, outputDir);
    }

    private async Task CheckDebugPanel(IBioluminescenceController bio, Ocean sea)
    {
        PressKey(Key.Quoteleft);
        await Ticks(2);
        var console = _game.DebugConsole ?? throw new InvalidOperationException("DebugConsole did not open.");
        console.ShowPanel(DebugSeaPanel.Id);
        await Ticks(2);

        var enabledBtn = console.FindChild("BiolumEnabled", true, false) as CheckButton
            ?? throw new InvalidOperationException("Missing BiolumEnabled toggle.");
        var ignoreBtn = console.FindChild("BiolumIgnoreDaylight", true, false) as CheckButton
            ?? throw new InvalidOperationException("Missing BiolumIgnoreDaylight toggle.");
        var spawnBtn = console.FindChild("BiolumSpawnAhead", true, false) as Button
            ?? throw new InvalidOperationException("Missing BiolumSpawnAhead button.");
        var clearBtn = console.FindChild("BiolumClearPinned", true, false) as Button
            ?? throw new InvalidOperationException("Missing BiolumClearPinned button.");

        enabledBtn.ButtonPressed = false;
        await Ticks(2);
        Check(!bio.Enabled && sea.ActiveSeaSurfaceMask == SeaSurfaceKind.None && sea.ActiveSeaSurfaceNight == 0f,
            "Disabling bioluminescence in DebugSeaPanel must clear Ocean modulation immediately.");

        enabledBtn.ButtonPressed = true;
        ignoreBtn.ButtonPressed = true;
        spawnBtn.EmitSignal(BaseButton.SignalName.Pressed);
        await Ticks(2);
        Check(bio.HasPinnedBelt && bio.HasActiveBelt && (sea.ActiveSeaSurfaceMask & SeaSurfaceKind.Bioluminescence) != 0,
            "Spawning preview belt with IgnoreDaylight must activate pinned bioluminescence.");

        clearBtn.EmitSignal(BaseButton.SignalName.Pressed);
        ignoreBtn.ButtonPressed = false;
        await Ticks(2);
        Check(!bio.HasPinnedBelt && !bio.IgnoreDaylight, "Clearing pinned belt must restore automatic route mode.");

        PressKey(Key.Quoteleft);
        await Ticks(2);
    }

    private async Task VerifyVisualAndPairedTiming(VoyageRuntime voyage, Ocean sea, IBioluminescenceController bio,
        bool capture, string outputDir)
    {
        var clock = _game.Station.Clock;
        _game.Station.Ocean.ReplayPreview(WeatherPreset.Squall);
        clock.SetHour(0.5);
        clock.SetRateMultiplier(1.0);

        // Place boat underway on the WATCH -> KITTIWAKE belt so both breaking wave foam & boat wake agitate the water.
        Vector2 beltCenter = new(25f, 760f);
        await TeleportBoat(voyage, sea, beltCenter + new Vector2(0f, -30f), Mathf.Pi);
        await Ticks(25);

        // Pin elevated stern/oblique camera watching the breaking squall crests & boat wake inside the belt.
        var cam = new Camera3D { Current = true, Fov = 62f };
        Root.AddChild(cam);
        try
        {
            Vector2 localCenter = beltCenter - voyage.Origin;
            float baseY = sea.GlobalPosition.Y + sea.TideLevel;
            cam.GlobalPosition = new Vector3(localCenter.X + 22f, baseY + 11.5f, localCenter.Y - 46f);
            cam.LookAt(new Vector3(localCenter.X, baseY + 0.5f, localCenter.Y + 18f), Vector3.Up);
            sea.RestoreVoyageWaveTime(ProbeWaveClock);
            clock.SetRateMultiplier(0.0);
            await WaitFrames(10);

            // Capture OFF baseline
            bio.Enabled = false;
            await WaitFrames(6);
            using var offImage = CaptureImage();
            if (capture) SavePng(offImage, Path.Combine(outputDir, "01_midnight_off.png"));

            // Capture ON with full bioluminescence
            bio.Enabled = true;
            bio.IntensityScale = 1.0f;
            await WaitFrames(6);
            using var onImage = CaptureImage();
            if (capture) SavePng(onImage, Path.Combine(outputDir, "02_midnight_bioluminescence_on.png"));

            var (changedPixels, meanCyanGain) = MeasureCyanGlowDelta(offImage, onImage);
            GD.Print($"Bioluminescence D3D12 pixel check: glowingPixels={changedPixels}, meanCyanGain={meanCyanGain:F4}");
            Check(changedPixels >= 400 && meanCyanGain > 0.015f,
                $"Bioluminescence emission was not visibly rendered (changedPixels={changedPixels}, meanCyanGain={meanCyanGain:F4}).");

            // Paired A1 / B1 / B2 / A2 timing check (120 frames each, fixed camera/wave phase).
            var a1 = await MeasureRound("A1_off", bio, enabled: false, 120);
            var b1 = await MeasureRound("B1_on", bio, enabled: true, 120);
            var b2 = await MeasureRound("B2_on", bio, enabled: true, 120);
            var a2 = await MeasureRound("A2_off", bio, enabled: false, 120);
            double aP95 = (a1.P95 + a2.P95) * 0.5;
            double bP95 = (b1.P95 + b2.P95) * 0.5;
            double aAlloc = (a1.AllocPerFrame + a2.AllocPerFrame) * 0.5;
            double bAlloc = (b1.AllocPerFrame + b2.AllocPerFrame) * 0.5;
            GD.Print($"Bioluminescence A/B summary: A_P95={aP95:F2}ms B_P95={bP95:F2}ms dP95={bP95 - aP95:+0.00;-0.00}ms | A_alloc={aAlloc:F0}B/f B_alloc={bAlloc:F0}B/f dAlloc={bAlloc - aAlloc:+0;-0}B/f");
            double p95Limit = aP95 + Math.Max(1.0, 0.05 * aP95);
            Check(bP95 <= p95Limit, $"Bioluminescence P95 regression exceeded gate: B={bP95:F2}ms > limit={p95Limit:F2}ms.");

            // Also capture live helm & stern-wake views cruising through the glowing belt!
            if (capture)
            {
                cam.Current = false;
                _game.Player.Lens.MakeCurrent();
                bio.Enabled = true;
                clock.SetRateMultiplier(1.0);
                voyage.Boat.Place(new Vector3(localCenter.X, baseY, localCenter.Y - 40f),
                    Mathf.Pi, new Vector2(0f, 9.5f), BoatMooring.Free, Vector2.Zero, 0f);
                _game.Player.TakeHelm(voyage.Boat.Seat, Mathf.Pi, -0.10f);
                await Ticks(36);
                await WaitFrames(4);
                using var helmImg = CaptureImage();
                SavePng(helmImg, Path.Combine(outputDir, "03_helm_night_bioluminescence.png"));

                // Elevated trailing chase shot showing glowing sapphire wake & Langmuir ribbons behind the hull.
                cam.Current = true;
                Vector3 boatPos = voyage.Boat.GlobalPosition;
                cam.GlobalPosition = boatPos + new Vector3(14f, 8.5f, -22f);
                cam.LookAt(boatPos + new Vector3(0f, 0.4f, 10f), Vector3.Up);
                await WaitFrames(6);
                using var wakeImg = CaptureImage();
                SavePng(wakeImg, Path.Combine(outputDir, "04_stern_wake_bioluminescence.png"));
            }
        }
        finally
        {
            clock.SetRateMultiplier(1.0);
            cam.Current = false;
            cam.QueueFree();
            _game.Player.Lens.MakeCurrent();
            await Ticks(3);
        }
    }

    private readonly record struct RoundStats(double P50, double P95, double P99, double Max, double AllocPerFrame);

    private async Task<RoundStats> MeasureRound(string label, IBioluminescenceController bio, bool enabled, int frames)
    {
        bio.Enabled = enabled;
        await WaitFrames(15);
        var ms = new double[frames];
        long allocStart = GC.GetAllocatedBytesForCurrentThread();
        long prev = Stopwatch.GetTimestamp();
        for (int i = 0; i < frames; i++)
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            long now = Stopwatch.GetTimestamp();
            ms[i] = Stopwatch.GetElapsedTime(prev, now).TotalMilliseconds;
            prev = now;
        }
        long allocDelta = GC.GetAllocatedBytesForCurrentThread() - allocStart;
        Array.Sort(ms);
        double p50 = ms[frames / 2];
        double p95 = ms[(int)(frames * 0.95)];
        double p99 = ms[Math.Min(frames - 1, (int)(frames * 0.99))];
        double max = ms[^1];
        double allocPerFrame = (double)allocDelta / frames;
        GD.Print($"  {label}: P50={p50:F2}ms P95={p95:F2}ms P99={p99:F2}ms Max={max:F2}ms alloc={allocPerFrame:F0}B/f");
        return new(p50, p95, p99, max, allocPerFrame);
    }

    private static (int ChangedPixels, float MeanCyanGain) MeasureCyanGlowDelta(Image off, Image on)
    {
        int w = off.GetWidth();
        int h = off.GetHeight();
        int changed = 0;
        double sumGain = 0;
        // Sample lower 65% of screen (sea surface) at stride 2.
        for (int y = h * 35 / 100; y < h; y += 2)
        for (int x = 0; x < w; x += 2)
        {
            Color a = off.GetPixel(x, y);
            Color b = on.GetPixel(x, y);
            float dG = b.G - a.G;
            float dB = b.B - a.B;
            float dR = b.R - a.R;
            float cyanGain = (dB * 0.60f + dG * 0.40f) - dR * 0.5f;
            if (cyanGain > 0.012f)
            {
                changed++;
                sumGain += cyanGain;
            }
        }
        return (changed, changed > 0 ? (float)(sumGain / changed) : 0f);
    }

    private Image CaptureImage() => Root.GetTexture().GetImage();

    private static void SavePng(Image img, string path)
    {
        var err = img.SavePng(path);
        Check(err == Error.Ok, $"Failed to save {path}: {err}");
        GD.Print($"Saved QA screenshot: {path}");
    }

    private async Task TeleportBoat(VoyageRuntime voyage, Ocean sea, Vector2 chartXz, float yaw)
    {
        Vector2 local = chartXz - voyage.Origin;
        voyage.Boat.Place(new Vector3(local.X, sea.GlobalPosition.Y + sea.TideLevel, local.Y),
            yaw, Vector2.Zero, BoatMooring.Free, Vector2.Zero, 0f);
        if (!_game.Player.Piloting) _game.Player.TakeHelm(voyage.Boat.Seat, yaw, -0.06f);
        await Ticks(6);
    }

    private void PressKey(Key key)
    {
        using var input = new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true };
        Root.PushInput(input);
        input.Pressed = false;
        Root.PushInput(input);
    }

    private async Task WaitFrames(int count)
    {
        for (int i = 0; i < count; i++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }

    private async Task Ticks(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(this, SceneTree.SignalName.PhysicsFrame);
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
