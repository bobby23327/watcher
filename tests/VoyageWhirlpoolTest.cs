using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using Watcher.Domain.Voyage;

public partial class VoyageWhirlpoolTest : AsyncSceneTest
{
    private const string GameScene = "res://game/main.tscn";
    private const float ProbeClock = 24.5f;
    private const float ProbeTide = 0.2f;
    private readonly string _savePath = $"user://whirlpool-test-{Guid.NewGuid():N}.json";
    private Main _game;

    protected override async Task RunTest()
    {
        bool capture = Array.IndexOf(OS.GetCmdlineUserArgs(), "--capture") >= 0;
        string outputDir = ProjectSettings.GlobalizePath("res://.godot/whirlpool-qa");
        if (capture) Directory.CreateDirectory(outputDir);

        try
        {
            CheckConfigResource();
            CheckPlacementRules();
            CheckOceanSurfaceAndRebase();
            await CheckLiveVoyageAndPhysics(capture, outputDir);
            GD.Print("VoyageWhirlpoolTest PASSED all config, placement, ocean surface/drift, rebase, boat/swimmer physics, and lifecycle checks.");
        }
        finally
        {
            if (GodotObject.IsInstanceValid(_game))
            {
                var exiting = _game;
                exiting.QueueFree();
                await ToSignal(exiting, Node.SignalName.TreeExited);
                await ToSignal(this, SceneTree.SignalName.ProcessFrame);
                _game = null;
            }
            GC.Collect();
            GC.WaitForPendingFinalizers();
            string path = ProjectSettings.GlobalizePath(_savePath);
            if (File.Exists(path)) File.Delete(path);
            if (File.Exists(path + ".bak")) File.Delete(path + ".bak");
        }
        Quit();
    }

    private static void CheckConfigResource()
    {
        var config = WhirlpoolConfig.LoadDefault();
        var settings = config.ToSettings();
        Check(settings.Enabled, "Default whirlpool config must be enabled.");
        Check(settings.Small.DiameterMeters.Max < settings.Medium.DiameterMeters.Min, "Tier diameters must increase monotonically.");
        Check(settings.Medium.DiameterMeters.Max < settings.Large.DiameterMeters.Min, "Medium/Large diameters must increase monotonically.");
        Check(settings.Large.DiameterMeters.Max < settings.ExtraLarge.DiameterMeters.Min, "Large/ExtraLarge diameters must increase monotonically.");
        Check(settings.ExtraLarge.DepthMeters.Max >= 24f, "ExtraLarge depth must reach deep funnel scale.");
        GD.Print($"Config OK: Small {settings.Small.DiameterMeters}, Med {settings.Medium.DiameterMeters}, Large {settings.Large.DiameterMeters}, XL {settings.ExtraLarge.DiameterMeters}.");
    }

    private static void CheckPlacementRules()
    {
        var chart = VoyageChart.Load();
        var settings = WhirlpoolSettings.Default;
        var placement = new WhirlpoolPlacement(chart, p => chart.DepthAt(p) + ProbeTide);
        Vector2 farAway = new(-7500f, -7500f);

        // Must reject berth.
        Vector2 berthPos = new(chart.HomeBerth.Boat.X, chart.HomeBerth.Boat.Z);
        Check(!placement.IsClear(berthPos, 20f, 12f, in settings, ReadOnlySpan<WhirlpoolSlot>.Empty, farAway, farAway, true, out _),
            "Placement must reject home berth.");

        // Must reject island interior.
        Vector2 islandCenter = chart.Coasts[0].Center;
        Check(!placement.IsClear(islandCenter, 20f, 12f, in settings, ReadOnlySpan<WhirlpoolSlot>.Empty, farAway, farAway, true, out _),
            "Placement must reject island shoreline interior.");

        // Must reject directly on megastructure/reef obstacle.
        Check(chart.Obstacles.Length > 0, "Expected baked obstacles on North Reach chart.");
        Vector2 obstaclePos = chart.Obstacles[0].Center;
        Check(!placement.IsClear(obstaclePos, 25f, 12f, in settings, ReadOnlySpan<WhirlpoolSlot>.Empty, farAway, farAway, true, out _),
            "Placement must reject obstacle position.");

        // Must accept open deep water and reject overlapping second vortex.
        Vector2 openSite = FindOpenDeepWater(chart, placement, settings, 60f, 36f);
        Check(placement.IsClear(openSite, 60f, 36f, in settings, ReadOnlySpan<WhirlpoolSlot>.Empty, farAway, farAway, true, out _),
            "Expected clear deep water site.");

        var spec = settings.Large;
        WhirlpoolSlot[] occupied = [new(1, WhirlpoolTier.Large, openSite.X, openSite.Y, 60f, spec.CoreRadiusRatio,
            6f, 0.8f, 1f, 0f, 1f, 0f, 1f, 4, 0.2f, 8f, 4f, 1.1f, 0.72f, 0.68f, 520f, 0.85f)];
        Check(!placement.IsClear(openSite + new Vector2(80f, 0f), 40f, 22f, in settings, occupied, farAway, farAway, false, out _),
            "Placement must reject overlapping whirlpool.");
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
            Vector2 baselineDrift = sea.SampleVoyageDrift(center + new Vector2(18f, 0f)).Velocity;

            var slot = new WhirlpoolSlot(
                Id: 42, Tier: WhirlpoolTier.Large, ChartX: center.X, ChartZ: center.Y,
                OuterRadius: 55f, CoreRatio: 0.20f, Depth: 6.5f, RimHeight: 0.85f,
                Strength: 1f, Phase: 0.35f, EllipseCos: 1f, EllipseSin: 0f, InvAspect: 1f,
                ArmCount: 4, SeedFraction: 0.25f, SignedSwirlSpeed: 8.5f, RadialSpeed: 4.0f,
                FoamIntensity: 1.15f, WaveDamping: 0.72f, MistIntensity: 0.68f,
                AudioRangeMeters: 520f, HazardSeverity: 0.85f);
            WhirlpoolSlot[] slots = [slot];
            sea.PublishWhirlpools(slots);

            float funnelHeight = sea.SampleVoyageHeight(center);
            float renderedHeight = sea.SampleRenderedHeight(center);
            float playerHeight = sea.SamplePlayerSurfaceHeight(center);
            Check(funnelHeight < baselineHeight - 5.2f, $"Expected >=5.2 m depression at center, got baseline={baselineHeight:F3}, funnel={funnelHeight:F3}.");
            Check(Mathf.Abs(renderedHeight - playerHeight) < 0.01f, $"Rendered ({renderedHeight:F3}) and player ({playerHeight:F3}) heights diverged.");

            Vector2 rimProbe = center + new Vector2(12f, 0f);
            Vector2 swirlDrift = sea.SampleVoyageDrift(rimProbe).Velocity;
            Vector2 deltaDrift = swirlDrift - baselineDrift;
            Check(deltaDrift.Y > 5.0f && deltaDrift.X < -2.0f, $"Expected CCW tangential +Z and inward -X drift, got {deltaDrift}.");

            // Origin rebase (+1024, -1024): local coordinates shift by (-1024, +1024) so chart position stays identical.
            Vector2 shift = new(1024f, -1024f);
            sea.SetVoyageOrigin(shift);
            Vector2 shiftedCenter = center - shift;
            cam.Position = new Vector3(shiftedCenter.X, 12f, shiftedCenter.Y);
            sea.UpdateSurfaceObserver(cam);
            float rebasedHeight = sea.SampleVoyageHeight(shiftedCenter);
            Check(Mathf.Abs(rebasedHeight - funnelHeight) < 0.08f, $"Height changed across origin rebase: before={funnelHeight:F3}, after={rebasedHeight:F3}.");

            // Clear restores exact baseline.
            sea.SetVoyageOrigin(Vector2.Zero);
            cam.Position = new Vector3(center.X, 12f, center.Y);
            sea.UpdateSurfaceObserver(cam);
            sea.ClearWhirlpools();
            float restoredHeight = sea.SampleVoyageHeight(center);
            Check(Mathf.Abs(restoredHeight - baselineHeight) < 0.01f, $"Clearing whirlpools did not restore baseline height ({restoredHeight:F3} vs {baselineHeight:F3}).");
        }
        finally
        {
            sea.Free();
            cam.Free();
        }
    }

    private async Task CheckLiveVoyageAndPhysics(bool capture, string outputDir)
    {
        _game = GD.Load<PackedScene>(GameScene).Instantiate<Main>();
        _game.SuspendOnFocusLoss = false;
        _game.VoyageSavePath = _savePath;
        Root.AddChild(_game);
        await Ticks(4);

        var voyage = _game.Voyage;
        var sea = _game.Station.Ocean.Sea;
        Check(voyage.Whirlpools != null && ReferenceEquals(sea.WhirlpoolController, voyage.Whirlpools),
            "Whirlpools must be active by default in formal Voyage and bound to Sea.WhirlpoolController.");

        voyage.Whirlpools.AutoSpawnEnabled = false;
        voyage.Whirlpools.ClearAll();

        var chart = voyage.Chart;
        var placement = new WhirlpoolPlacement(chart, p => chart.DepthAt(p) + sea.TideLevel);
        Vector2 openChart = FindOpenDeepWater(chart, placement, voyage.Whirlpools.Config.ToSettings(), 130f, 38f);
        Vector2 openLocal = openChart - voyage.Origin;

        // Place boat in open water and spawn a Large whirlpool with boat inside its wall.
        voyage.Boat.Place(new Vector3(openLocal.X + 22f, sea.GlobalPosition.Y + sea.TideLevel, openLocal.Y),
            0f, Vector2.Zero, BoatMooring.Free, Vector2.Zero, 0f);
        _game.Player.PlaceEye(new Vector3(openLocal.X + 22f, sea.GlobalPosition.Y + sea.TideLevel + 25f, openLocal.Y - 40f));
        await Ticks(3);

        // Baseline timing (0 whirlpools) when capturing.
        double idleP95 = capture ? await MeasureFramesMs(60) : 0d;

        openLocal = openChart - voyage.Origin;
        bool ok = voyage.Whirlpools.TrySpawnAtWorld(WhirlpoolTier.Large, openLocal, ignoreStandoff: true, out var spawned, out string reason);
        Check(ok, $"Failed to spawn Large whirlpool in open water: {reason}");

        // Advance simulation past spin-up so full strength is active.
        _game.Station.Clock.SetRateMultiplier(8.0);
        await Ticks(120);
        _game.Station.Clock.SetRateMultiplier(1.0);
        await Ticks(30);

        Vector2 boatVel = voyage.Boat.VelocityXZ;
        Check(boatVel.Length() > 1.2f, $"Expected boat to be swept by Large whirlpool flow, speed={boatVel.Length():F2} m/s.");

        // Test swimmer undertow & core damage.
        _game.Player.VitalityEnabled = true;
        _game.Player.Vitals.Restore(100f);
        Vector2 coreLocal = new Vector2(spawned.ChartX, spawned.ChartZ) - voyage.Origin;
        float coreY = sea.SampleVoyageHeight(coreLocal);
        _game.Player.PlaceEye(new Vector3(coreLocal.X + 2f, coreY + 0.2f, coreLocal.Y));
        await Ticks(120);
        Check(_game.Player.Vitals.Health < 98f, $"Expected swimmer inside Large whirlpool core to take drowning/undertow damage, health={_game.Player.Vitals.Health:F1}.");
        _game.Player.VitalityEnabled = false;
        _game.Player.Vitals.Restore(100f);
        _game.Player.PlaceEye(new Vector3(openLocal.X + 260f, sea.GlobalPosition.Y + sea.TideLevel + 40f, openLocal.Y));

        if (capture && RenderingServer.GetRenderingDevice() != null)
        {
            await CaptureVisualReviewAndTiming(voyage, sea, openChart, outputDir, idleP95);
        }

        await CheckDebugSeaPanelUi(voyage);

        // Clear and verify zero leak.
        voyage.Whirlpools.ClearAll();
        await Ticks(3);
        Check(sea.ActiveWhirlpoolCount == 0, "Expected 0 active whirlpools after ClearAll().");
    }

    private async Task CheckDebugSeaPanelUi(VoyageRuntime voyage)
    {
        var openKey = new InputEventKey { Keycode = Key.Quoteleft, PhysicalKeycode = Key.Quoteleft, Pressed = true };
        Input.ParseInputEvent(openKey);
        await Ticks(2);
        var console = _game.DebugConsole ?? throw new InvalidOperationException("DebugConsole did not open for whirlpool UI check.");
        console.ShowPanel(DebugSeaPanel.Id);
        await Ticks(1);

        var autoBtn = console.FindChild("WhirlpoolAuto", true, false) as CheckButton
            ?? throw new InvalidOperationException("Missing WhirlpoolAuto toggle in DebugSeaPanel.");
        var ringsBtn = console.FindChild("WhirlpoolRings", true, false) as CheckButton
            ?? throw new InvalidOperationException("Missing WhirlpoolRings toggle in DebugSeaPanel.");
        var clearBtn = console.FindChild("WhirlpoolClear", true, false) as Button
            ?? throw new InvalidOperationException("Missing WhirlpoolClear button in DebugSeaPanel.");
        var depthSpin = console.FindChild("WhirlpoolDepthScale", true, false) as SpinBox
            ?? throw new InvalidOperationException("Missing WhirlpoolDepthScale spinbox in DebugSeaPanel.");

        autoBtn.ButtonPressed = true;
        Check(voyage.Whirlpools.AutoSpawnEnabled, "WhirlpoolAuto toggle did not enable auto-spawning.");
        autoBtn.ButtonPressed = false;
        Check(!voyage.Whirlpools.AutoSpawnEnabled, "WhirlpoolAuto toggle did not disable auto-spawning.");

        ringsBtn.ButtonPressed = true;
        Check(voyage.Whirlpools.DebugRingsVisible, "WhirlpoolRings toggle did not enable debug rings.");
        ringsBtn.ButtonPressed = false;
        Check(!voyage.Whirlpools.DebugRingsVisible, "WhirlpoolRings toggle did not disable debug rings.");

        depthSpin.Value = 1.25;
        Check(Mathf.Abs(voyage.Whirlpools.Config.DepthMultiplier - 1.25f) < 0.01f, "WhirlpoolDepthScale did not update Config.DepthMultiplier.");
        depthSpin.Value = 1.0;

        clearBtn.EmitSignal(BaseButton.SignalName.Pressed);
        Check(voyage.Whirlpools.ActiveCount == 0, "WhirlpoolClear button did not clear active whirlpools.");

        Input.ParseInputEvent(openKey);
        await Ticks(1);
    }

    private async Task CaptureVisualReviewAndTiming(VoyageRuntime voyage, Ocean sea, Vector2 openChart, string outputDir, double idleP95)
    {
        var cam = new Camera3D { Fov = 68f, Far = 2400f };
        Root.AddChild(cam);
        cam.MakeCurrent();

        try
        {
            // 1. Fair sunny overhead view of Large whirlpool + boat inside (matching reference composition!).
            _game.Station.Clock.SetHour(13.5);
            voyage.Whirlpools.ClearAll();
            Vector2 local = openChart - voyage.Origin;
            Check(voyage.Whirlpools.TrySpawnAtWorld(WhirlpoolTier.Large, local, ignoreStandoff: true, out var large, out _), "Spawn Large for overhead capture.");
            _game.Station.Clock.SetRateMultiplier(10.0);
            await Ticks(90);
            _game.Station.Clock.SetRateMultiplier(1.0);

            Vector2 center = new Vector2(large.ChartX, large.ChartZ) - voyage.Origin;
            float surf = sea.SampleVoyageHeight(center + new Vector2(large.OuterRadius * 0.25f, 0f));
            voyage.Boat.Place(new Vector3(center.X + large.OuterRadius * 0.24f, surf + 0.1f, center.Y),
                0.5f, Vector2.Zero, BoatMooring.Free, Vector2.Zero, 0f);

            cam.GlobalPosition = new Vector3(center.X, sea.GlobalPosition.Y + 82f, center.Y + 18f);
            cam.LookAt(new Vector3(center.X, sea.GlobalPosition.Y - 4f, center.Y), Vector3.Up);
            await Ticks(8);
            await SaveFrame(Path.Combine(outputDir, "01_overhead_large_boat.png"));

            // 2. Low 2.4m helm-height view looking across Large whirlpool rim & mist veil.
            cam.GlobalPosition = new Vector3(center.X, sea.GlobalPosition.Y + sea.TideLevel + 2.4f, center.Y + large.OuterRadius * 1.18f);
            cam.LookAt(new Vector3(center.X, sea.GlobalPosition.Y + sea.TideLevel + 0.5f, center.Y), Vector3.Up);
            await Ticks(6);
            await SaveFrame(Path.Combine(outputDir, "02_low_angle_helm_large.png"));

            // 3. Oblique 3/4 golden-hour dusk angle looking down into the deep curved funnel (matches reference composition).
            _game.Station.Clock.SetHour(16.6);
            voyage.Boat.Place(new Vector3(center.X + large.OuterRadius * 2.2f, sea.GlobalPosition.Y + sea.TideLevel, center.Y),
                0f, Vector2.Zero, BoatMooring.Free, Vector2.Zero, 0f);
            Vector3 sunDir = _game.Station.Clock.SunDirection();
            Vector2 towardSun = new Vector2(sunDir.X, sunDir.Z);
            if (towardSun.LengthSquared() < 1e-4f) towardSun = new Vector2(-1f, 0f);
            towardSun = towardSun.Normalized();
            Vector2 camOff = -towardSun * (large.OuterRadius * 1.02f) + new Vector2(-towardSun.Y, towardSun.X) * (large.OuterRadius * 0.22f);
            cam.GlobalPosition = new Vector3(center.X + camOff.X, sea.GlobalPosition.Y + sea.TideLevel + large.OuterRadius * 0.56f, center.Y + camOff.Y);
            cam.LookAt(new Vector3(center.X, sea.GlobalPosition.Y + sea.TideLevel - large.Depth * 0.42f, center.Y), Vector3.Up);
            await Ticks(8);
            await SaveFrame(Path.Combine(outputDir, "05_oblique_dusk_large.png"));

            // 4. Debug rings overlay view.
            _game.Station.Clock.SetHour(13.5);
            voyage.Whirlpools.DebugRingsVisible = true;
            cam.GlobalPosition = new Vector3(center.X, sea.GlobalPosition.Y + 95f, center.Y + 65f);
            cam.LookAt(new Vector3(center.X, sea.GlobalPosition.Y - 3f, center.Y), Vector3.Up);
            await Ticks(6);
            await SaveFrame(Path.Combine(outputDir, "03_debug_rings.png"));
            voyage.Whirlpools.DebugRingsVisible = false;

            // 5. Oblique daylight 3/4 view of a Medium whirlpool (verifies smaller tiers stay smooth & stretch-free).
            voyage.Whirlpools.ClearAll();
            Check(voyage.Whirlpools.TrySpawnAtWorld(WhirlpoolTier.Medium, local, ignoreStandoff: true, out var med, out _), "Spawn Medium.");
            _game.Station.Clock.SetRateMultiplier(10.0);
            await Ticks(90);
            _game.Station.Clock.SetRateMultiplier(1.0);
            Vector2 medCenter = new Vector2(med.ChartX, med.ChartZ) - voyage.Origin;
            cam.GlobalPosition = new Vector3(medCenter.X + med.OuterRadius * 0.95f, sea.GlobalPosition.Y + sea.TideLevel + med.OuterRadius * 0.62f, medCenter.Y + med.OuterRadius * 0.72f);
            cam.LookAt(new Vector3(medCenter.X, sea.GlobalPosition.Y + sea.TideLevel - med.Depth * 0.35f, medCenter.Y), Vector3.Up);
            await Ticks(8);
            await SaveFrame(Path.Combine(outputDir, "06_oblique_day_medium.png"));

            // 5b. Steep close-up looking directly down into the pointed rounded-tip funnel throat & swirling ripples.
            cam.GlobalPosition = new Vector3(medCenter.X + med.OuterRadius * 0.42f, sea.GlobalPosition.Y + sea.TideLevel + med.OuterRadius * 0.78f, medCenter.Y + med.OuterRadius * 0.36f);
            cam.LookAt(new Vector3(medCenter.X, sea.GlobalPosition.Y + sea.TideLevel - med.Depth * 0.68f, medCenter.Y), Vector3.Up);
            await Ticks(6);
            await SaveFrame(Path.Combine(outputDir, "07_closeup_pointed_throat.png"));

            // 6. ExtraLarge + Cluster worst-case visual & timing benchmark.
            voyage.Whirlpools.ClearAll();
            Check(voyage.Whirlpools.TrySpawnAtWorld(WhirlpoolTier.ExtraLarge, local, ignoreStandoff: true, out var xl, out _), "Spawn XL.");
            voyage.Whirlpools.TrySpawnClusterAtWorld(local + new Vector2(xl.OuterRadius + 120f, 40f), ignoreStandoff: true, out int clusterCount, out _);
            _game.Station.Clock.SetRateMultiplier(10.0);
            await Ticks(110);
            _game.Station.Clock.SetRateMultiplier(1.0);

            Vector2 xlCenter = new Vector2(xl.ChartX, xl.ChartZ) - voyage.Origin;
            cam.GlobalPosition = new Vector3(xlCenter.X, sea.GlobalPosition.Y + 145f, xlCenter.Y + 185f);
            cam.LookAt(new Vector3(xlCenter.X, sea.GlobalPosition.Y - 8f, xlCenter.Y), Vector3.Up);
            await Ticks(8);
            await SaveFrame(Path.Combine(outputDir, "04_xl_and_cluster.png"));

            double loadedP95 = await MeasureFramesMs(90);
            GD.Print($"Whirlpool visual capture saved to {outputDir}. Active={voyage.Whirlpools.ActiveCount} (XL + {clusterCount} cluster). Idle P95={idleP95:F2} ms, Loaded P95={loadedP95:F2} ms.");
        }
        finally
        {
            _game.Player.Lens.MakeCurrent();
            cam.QueueFree();
        }
    }

    private async Task<double> MeasureFramesMs(int frames)
    {
        var samples = new List<double>(frames);
        long prev = Stopwatch.GetTimestamp();
        for (int i = 0; i < frames; i++)
        {
            await ToSignal(this, SceneTree.SignalName.ProcessFrame);
            long now = Stopwatch.GetTimestamp();
            samples.Add((now - prev) * 1000.0 / Stopwatch.Frequency);
            prev = now;
        }
        samples.Sort();
        int idx = Math.Clamp((int)Math.Ceiling(frames * 0.95) - 1, 0, frames - 1);
        return samples[idx];
    }

    private async Task SaveFrame(string path)
    {
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = Root.GetTexture().GetImage();
        image.SavePng(path);
    }

    private static Vector2 FindOpenDeepWater(VoyageChart chart, WhirlpoolPlacement placement, WhirlpoolSettings settings, float radius, float minDepth)
    {
        Vector2 far = new(-7500f, -7500f);
        for (int gx = -5; gx <= 5; gx++)
        for (int gz = -5; gz <= 5; gz++)
        {
            Vector2 candidate = new(gx * 700f + 350f, gz * 700f + 350f);
            if (placement.IsClear(candidate, radius, minDepth, in settings, ReadOnlySpan<WhirlpoolSlot>.Empty, far, far, false, out _))
                return candidate;
        }
        throw new InvalidOperationException("No open deep water site found on North Reach chart.");
    }

    private async Task Ticks(int count)
    {
        for (int i = 0; i < count; i++)
            await ToSignal(this, SceneTree.SignalName.PhysicsFrame);
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
