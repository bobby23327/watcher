using Godot;
using System;
using System.IO;
using System.Threading.Tasks;
using Watcher.Domain.Voyage;

public partial class VoyageDynamicsTest : AsyncSceneTest
{
    private const string GameScene = "res://game/main.tscn";
    private const float ProbeClock = 24.5f;
    private const float ProbeTide = 0.2f;
    private readonly string _savePath = $"user://dynamics-test-{Guid.NewGuid():N}.json";
    private Main _game;

    protected override async Task RunTest()
    {
        bool capture = Array.IndexOf(OS.GetCmdlineUserArgs(), "--capture") >= 0;
        string outputDir = ProjectSettings.GlobalizePath("res://.godot/dynamics-qa");
        if (capture) Directory.CreateDirectory(outputDir);

        try
        {
            CheckConfigResources();
            CheckPlacementRules();
            CheckOceanSurfaceAndRebase();
            await CheckLiveVoyageAndModules(capture, outputDir);
            GD.Print("VoyageDynamicsTest PASSED all config, placement, ocean surface/drift, rebase, pluggable module, wave rhythm, debug UI, and lifecycle checks.");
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

    private static void CheckConfigResources()
    {
        var dyn = VoyageDynamicsConfig.LoadDefault();
        Check(dyn.WaveRhythmEnabled && dyn.RogueWavesEnabled, "Default voyage dynamics config must enable wave rhythm and rogue waves.");
        var rhythm = dyn.ResolveWaveRhythm().ToSettings();
        Check(rhythm.Enabled && rhythm.MaxSurfSpeedMetersPerSecond > BoatDrive.CruiseMetersPerSecond,
            "Wave rhythm surfing cap must exceed standard cruise speed.");
        var rogue = dyn.ResolveRogueWaves().ToSettings();
        Check(rogue.Enabled && rogue.MonsterWall.HeightMeters.Max > rogue.CrossSwell.HeightMeters.Max,
            "Rogue wave heights must scale monotonically across tiers.");
        GD.Print($"Dynamics Config OK: surf cap={rhythm.MaxSurfSpeedMetersPerSecond:0.0} m/s, monster height={rogue.MonsterWall.HeightMeters}.");
    }

    private static void CheckPlacementRules()
    {
        var chart = VoyageChart.Load();
        var settings = RogueWaveSettings.Default;
        var placement = new RogueWavePlacement(chart, p => chart.DepthAt(p) + ProbeTide);

        Vector2 berthPos = new(chart.HomeBerth.Boat.X, chart.HomeBerth.Boat.Z);
        Check(!placement.IsClear(berthPos, Vector2.Right, 80f, 12f, in settings, out _), "Placement must reject home berth.");

        Vector2 islandCenter = chart.Coasts[0].Center;
        Check(!placement.IsClear(islandCenter, Vector2.Right, 80f, 12f, in settings, out _), "Placement must reject island interior.");

        Vector2 obstaclePos = chart.Obstacles[0].Center;
        Check(!placement.IsClear(obstaclePos, Vector2.Right, 80f, 12f, in settings, out _), "Placement must reject megastructure/reef.");

        Vector2 openSite = FindOpenDeepWater(chart, placement, settings, 120f, 22f);
        Check(placement.IsClear(openSite, Vector2.Right, 120f, 22f, in settings, out _), "Expected clear deep water site.");
    }

    private void CheckOceanSurfaceAndRebase()
    {
        var sea = OceanWaterline.Ocean.Instantiate<Ocean>();
        var cam = new Camera3D();
        try
        {
            Root.AddChild(sea);
            Root.AddChild(cam);
            sea.SetProcess(false);
            sea.EnableVoyage();
            sea.SetTideLevel(ProbeTide);
            sea.SetAirVelocity(Vector2.Zero);
            sea.SetOffshoreSwell(OffshoreSwellState.Fair);

            Vector2 center = new(600f, 800f);
            cam.Position = new Vector3(center.X, 12f, center.Y);
            sea.UpdateSurfaceObserver(cam);
            sea.RestoreVoyageWaveTime(ProbeClock);

            float baselineHeight = sea.SampleVoyageHeight(center);
            Vector2 baselineDrift = sea.SampleVoyageDrift(center).Velocity;

            var slot = new RogueWaveSlot(
                Id: 9, Tier: RogueWaveTier.MonsterWall, ChartX: center.X, ChartZ: center.Y,
                DirX: 1f, DirZ: 0f, HalfLength: 135f, HalfThickness: 30f, Height: 5.2f, TroughDepth: 2.3f,
                Strength: 1f, Phase: 1.4f, SeedFraction: 0.31f, Steepness: 0.88f, SpeedMps: 14.5f,
                FoamIntensity: 1.75f, SprayIntensity: 1.75f, ChopIntensity: 1.35f, WaveBoost: 0.55f,
                HazardSeverity: 1.35f, AudioRangeMeters: 600f);
            RogueWaveSlot[] slots = [slot];
            sea.PublishRogueWaves(slots);

            var (bend, _) = RogueWaveField.SampleCrestRibbon(in slot, 0f);
            Vector2 crestPos = center + new Vector2(bend, 0f);
            float crestHeight = sea.SampleVoyageHeight(crestPos);
            float renderedHeight = sea.SampleRenderedHeight(crestPos);
            float playerHeight = sea.SamplePlayerSurfaceHeight(crestPos);
            Check(crestHeight > baselineHeight + 2.6f, $"Expected >=2.6 m crest lift at center, got baseline={baselineHeight:F3}, crest={crestHeight:F3}.");
            float peakCrest = crestHeight;
            for (float tm = -60f; tm <= 60f; tm += 10f)
            {
                var (tb, _) = RogueWaveField.SampleCrestRibbon(in slot, tm);
                peakCrest = Mathf.Max(peakCrest, sea.SampleVoyageHeight(center + new Vector2(tb, tm)));
            }
            Check(peakCrest > baselineHeight + 4.5f, $"Expected >=4.5 m peak sub-lobe along MonsterWall crest, got {peakCrest:F3}.");
            Check(Mathf.Abs(renderedHeight - playerHeight) < 0.015f, $"Rendered ({renderedHeight:F3}) and player ({playerHeight:F3}) heights diverged.");

            Vector2 crestDrift = sea.SampleVoyageDrift(crestPos).Velocity - baselineDrift;
            Check(crestDrift.X > 3.5f, $"Expected forward +X surge at rogue wave crest, got {crestDrift}.");

            // Real Voyage origin rebase: station/sea shifts by -origin while voyage origin advances by +origin.
            Vector2 shift = new(1024f, -1024f);
            sea.Position = new Vector3(-shift.X, 0f, -shift.Y);
            sea.SetVoyageOrigin(shift);
            Vector2 shiftedCrest = crestPos - shift;
            cam.Position = new Vector3(shiftedCrest.X, 12f, shiftedCrest.Y);
            sea.UpdateSurfaceObserver(cam);
            float rebasedHeight = sea.SampleVoyageHeight(shiftedCrest);
            Check(Mathf.Abs(rebasedHeight - crestHeight) < 0.02f, $"Height changed across origin rebase: before={crestHeight:F3}, after={rebasedHeight:F3}.");

            // Clear restores exact baseline.
            sea.Position = Vector3.Zero;
            sea.SetVoyageOrigin(Vector2.Zero);
            cam.Position = new Vector3(center.X, 12f, center.Y);
            sea.UpdateSurfaceObserver(cam);
            sea.ClearRogueWaves();
            float restoredHeight = sea.SampleVoyageHeight(center);
            Check(Mathf.Abs(restoredHeight - baselineHeight) < 0.01f, $"Clearing rogue waves did not restore baseline ({restoredHeight:F3} vs {baselineHeight:F3}).");
        }
        finally
        {
            sea.Free();
            cam.Free();
        }
    }

    private async Task CheckLiveVoyageAndModules(bool capture, string outputDir)
    {
        _game = GD.Load<PackedScene>(GameScene).Instantiate<Main>();
        _game.SuspendOnFocusLoss = false;
        _game.VoyageSavePath = _savePath;
        Root.AddChild(_game);
        await Ticks(4);

        var voyage = _game.Voyage;
        var sea = _game.Station.Ocean.Sea;
        Check(voyage.WaveRhythm != null && ReferenceEquals(sea.WaveRhythmController, voyage.WaveRhythm),
            "WaveRhythm modifier must be registered and exposed on Sea.WaveRhythmController.");
        Check(voyage.RogueWaves != null && ReferenceEquals(sea.RogueWaveController, voyage.RogueWaves),
            "RogueWave module must be registered and exposed on Sea.RogueWaveController.");

        voyage.Whirlpools.AutoSpawnEnabled = false;
        voyage.Whirlpools.ClearAll();
        voyage.RogueWaves.AutoSpawnEnabled = false;
        voyage.RogueWaves.ClearAll();

        // Test pluggable module add/remove without affecting live voyage.
        var dummy = new DummySeaModule();
        voyage.RegisterSeaModule(dummy);
        await Ticks(2);
        Check(dummy.Initialized && dummy.PhysicsSteps > 0, "Pluggable sea module must initialize and step cleanly.");
        Check(voyage.RemoveSeaModule(dummy.Id) && dummy.Released, "Pluggable sea module must remove and release cleanly.");

        // Place boat in open water and test broadside rogue wave impact + down-wave surfing.
        var placement = new RogueWavePlacement(voyage.Chart, p => voyage.Chart.DepthAt(p) + sea.TideLevel);
        Vector2 openChart = FindOpenDeepWater(voyage.Chart, placement, voyage.RogueWaves.Config.ToSettings(), 130f, 22f);
        Vector2 openLocal = openChart - voyage.Origin;

        voyage.Boat.Place(new Vector3(openLocal.X, sea.GlobalPosition.Y + sea.TideLevel, openLocal.Y),
            0f, new Vector2(0f, -8.5f), BoatMooring.Free, Vector2.Zero, 0f);
        _game.Player.TakeHelm(voyage.Boat.Seat, 0f, -0.06f);
        await Ticks(4);

        // Spawn a lateral FreakWave rolling right onto the boat from starboard.
        openLocal = openChart - voyage.Origin;
        bool spawned = voyage.RogueWaves.TrySpawnAtWorld(RogueWaveTier.MonsterWall,
            openLocal + new Vector2(78f, -15f), new Vector2(-1f, 0f), ignoreClearance: true, out _, out string reason);
        Check(spawned, $"Failed to spawn lateral MonsterWall: {reason}");

        _game.Station.Clock.SetRateMultiplier(4.0);
        float maxRollSeen = 0f;
        for (int f = 0; f < 90; f++)
        {
            await Ticks(1);
            maxRollSeen = Mathf.Max(maxRollSeen, Mathf.Abs(voyage.Boat.GlobalRotation.Z));
        }
        _game.Station.Clock.SetRateMultiplier(1.0);
        Check(maxRollSeen > Mathf.DegToRad(5f), $"Expected noticeable hull roll when lateral rogue wave passes, maxRoll={Mathf.RadToDeg(maxRollSeen):F1} deg.");

        if (capture && RenderingServer.GetRenderingDevice() != null)
        {
            await CaptureVisualReview(voyage, sea, openChart, outputDir);
        }

        await CheckDebugPanelControls(voyage);

        voyage.RogueWaves.ClearAll();
        await Ticks(3);
        Check(sea.ActiveRogueWaveCount == 0, "Expected 0 active rogue waves after ClearAll().");
    }

    private async Task CaptureVisualReview(VoyageRuntime voyage, Ocean sea, Vector2 openChart, string outputDir)
    {
        var clock = _game.Station.Clock;
        voyage.RogueWaves.ClearAll();
        voyage.Whirlpools.ClearAll();
        _game.Station.Ocean.ReplayPreview(WeatherPreset.Squall);
        clock.SetHour(15.2);
        await Ticks(8);

        Vector2 boatLocal = openChart - voyage.Origin;
        voyage.Boat.Tie(new Vector3(boatLocal.X, sea.GlobalPosition.Y + sea.TideLevel, boatLocal.Y), 0f);
        _game.Player.TakeHelm(voyage.Boat.Seat, 0f, -0.05f);
        await Ticks(6);

        // Shot 1: Helm view facing a massive breaking MonsterWall approaching diagonally from starboard bow!
        Vector2 dir1 = new Vector2(-0.42f, 0.91f).Normalized();
        voyage.RogueWaves.TrySpawnAtWorld(RogueWaveTier.MonsterWall,
            boatLocal + new Vector2(22f, -68f) - dir1 * 48f, dir1, ignoreClearance: true, out _, out _);
        clock.SetRateMultiplier(6.0);
        await Ticks(38);
        clock.SetRateMultiplier(1.0);
        await Ticks(8);
        await CaptureShot(Path.Combine(outputDir, "01_helm_approaching_rogue_wall.png"));

        // Shot 2: Close-up crest & foam detail right in front of the bow.
        clock.SetRateMultiplier(2.5);
        await Ticks(24);
        clock.SetRateMultiplier(1.0);
        await Ticks(6);
        await CaptureShot(Path.Combine(outputDir, "02_helm_close_breaking_crest.png"));

        // Shot 3: Elevated 3/4 view showing jagged non-sinusoidal crest line, foam curtains, trailing wake & spindrift veils!
        var cam = new Camera3D { Current = true, Fov = 62f };
        Root.AddChild(cam);
        try
        {
            voyage.RogueWaves.ClearAll();
            Vector2 localOrigin = openChart - voyage.Origin;
            voyage.RogueWaves.TrySpawnAtWorld(RogueWaveTier.MonsterWall, localOrigin, new Vector2(0f, 1f), ignoreClearance: true, out _, out _);
            clock.SetRateMultiplier(6.0);
            await Ticks(55);
            clock.SetRateMultiplier(1.0);
            await Ticks(10);

            Vector2 liveCenter = new Vector2(voyage.RogueWaves.Slots[0].ChartX, voyage.RogueWaves.Slots[0].ChartZ) - voyage.Origin;
            float baseY = sea.GlobalPosition.Y + sea.TideLevel;
            cam.GlobalPosition = new Vector3(liveCenter.X + 46f, baseY + 26f, liveCenter.Y + 62f);
            cam.LookAt(new Vector3(liveCenter.X - 10f, baseY + 2.5f, liveCenter.Y), Vector3.Up);
            await Ticks(12);
            await CaptureShot(Path.Combine(outputDir, "03_elevated_jagged_wall_and_spray.png"));

            // Shot 4: Low water-level side/oblique shot highlighting steep front wall vs long surfable back slope & dense crest spray!
            cam.GlobalPosition = new Vector3(liveCenter.X + 52f, baseY + 6.5f, liveCenter.Y + 18f);
            cam.LookAt(new Vector3(liveCenter.X - 24f, baseY + 3.2f, liveCenter.Y - 4f), Vector3.Up);
            await Ticks(10);
            await CaptureShot(Path.Combine(outputDir, "04_low_oblique_steep_profile.png"));

            // Shot 5: Daylight fair-weather CrossSwell to verify crisp teal crest translucency & lacy whitewater foam!
            _game.Station.Ocean.ReplayPreview(WeatherPreset.SeaBreeze);
            clock.SetHour(14.0);
            voyage.RogueWaves.ClearAll();
            voyage.RogueWaves.TrySpawnAtWorld(RogueWaveTier.FreakWave, localOrigin, new Vector2(0.35f, 0.94f).Normalized(), ignoreClearance: true, out _, out _);
            clock.SetRateMultiplier(6.0);
            await Ticks(55);
            clock.SetRateMultiplier(1.0);
            await Ticks(12);
            liveCenter = new Vector2(voyage.RogueWaves.Slots[0].ChartX, voyage.RogueWaves.Slots[0].ChartZ) - voyage.Origin;
            cam.GlobalPosition = new Vector3(liveCenter.X + 34f, baseY + 11f, liveCenter.Y + 46f);
            cam.LookAt(new Vector3(liveCenter.X, baseY + 2.2f, liveCenter.Y), Vector3.Up);
            await Ticks(10);
            await CaptureShot(Path.Combine(outputDir, "05_daylight_freak_wave_foam.png"));
        }
        finally
        {
            cam.Current = false;
            cam.QueueFree();
            _game.Player.Lens.MakeCurrent();
            await Ticks(3);
        }
    }

    private async Task CaptureShot(string path)
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var img = Root.GetTexture().GetImage();
        var err = img.SavePng(path);
        Check(err == Error.Ok, $"Failed to save screenshot {path}: {err}");
        GD.Print($"Saved QA screenshot: {path}");
    }

    private async Task CheckDebugPanelControls(VoyageRuntime voyage)
    {
        PressKey(Key.Quoteleft);
        await Ticks(2);
        var console = _game.DebugConsole ?? throw new InvalidOperationException("DebugConsole did not open.");
        console.ShowPanel(DebugSeaPanel.Id);
        await Ticks(1);

        var wrToggle = console.FindChild("WaveRhythmEnabled", true, false) as CheckButton
            ?? throw new InvalidOperationException("Missing WaveRhythmEnabled toggle.");
        var rwAuto = console.FindChild("RogueWaveAuto", true, false) as CheckButton
            ?? throw new InvalidOperationException("Missing RogueWaveAuto toggle.");
        var rwClear = console.FindChild("RogueWaveClear", true, false) as Button
            ?? throw new InvalidOperationException("Missing RogueWaveClear button.");

        wrToggle.ButtonPressed = false;
        await Ticks(1);
        Check(!voyage.WaveRhythm.Enabled, "Debug panel toggle must disable WaveRhythm.");
        wrToggle.ButtonPressed = true;
        await Ticks(1);
        Check(voyage.WaveRhythm.Enabled, "Debug panel toggle must re-enable WaveRhythm.");

        rwAuto.ButtonPressed = false;
        rwClear.EmitSignal(BaseButton.SignalName.Pressed);
        await Ticks(2);
        Check(voyage.RogueWaves.ActiveCount == 0, "Debug panel clear button must clear all rogue waves.");

        PressKey(Key.Quoteleft);
        await Ticks(2);
    }

    private void PressKey(Key key)
    {
        using var input = new InputEventKey { Keycode = key, PhysicalKeycode = key, Pressed = true };
        Root.PushInput(input);
        input.Pressed = false;
        Root.PushInput(input);
    }

    private static Vector2 FindOpenDeepWater(VoyageChart chart, RogueWavePlacement placement, RogueWaveSettings settings, float halfLen, float minDepth)
    {
        for (int gx = -4; gx <= 4; gx++)
        for (int gz = -4; gz <= 4; gz++)
        {
            Vector2 p = new(gx * 700f + 350f, gz * 700f + 350f);
            if (placement.IsClear(p, Vector2.Right, halfLen, minDepth, in settings, out _)) return p;
        }
        throw new InvalidOperationException("No clear deep water site found for rogue wave test.");
    }

    private async Task Ticks(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(this, SceneTree.SignalName.PhysicsFrame);
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class DummySeaModule : IVoyageSeaModule
    {
        public string Id => "dummy_test_module";
        public bool Enabled { get; set; } = true;
        internal bool Initialized { get; private set; }
        internal int PhysicsSteps { get; private set; }
        internal bool Released { get; private set; }
        public void Initialize(VoyageSeaModuleContext context) => Initialized = true;
        public void StepPhysics(float delta, float envDelta, in VoyageSeaModuleFrame frame) => PhysicsSteps++;
        public void Present(float delta, Camera3D camera, in VoyageSeaModuleFrame frame) { }
        public void Rebase(Vector3 shift) { }
        public void Reset() { }
        public void Release() => Released = true;
    }
}
