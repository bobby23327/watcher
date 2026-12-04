using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

public partial class ReleaseShoalAudit : Node
{
    private const int WarmupFrames = 24;
    private const int SteadyFrames = 120;
    private const double Budget60Ms = 16.67;
    private const double BudgetP99Ms = 22.22;
    private const double BudgetHitchMs = 33.33;
    private readonly string _isolatedPath = $"user://shoal-audit-{Guid.NewGuid():N}";
    private Rid _viewportRid;

    private readonly record struct WindowStats(
        string Label, int Frames, double WallP50, double WallP95, double WallP99, double WallMax,
        int Over16, int Over22, int Over33, double Over33TotalMs,
        int ValidGpuFrames, double GpuP50, double GpuP95, double GpuP99,
        double Draws, double Prims, double TexVramMiB, double ManagedMiB, int GcCollections);

    public override void _Ready()
    {
        if (RenderingServer.GetRenderingDevice() == null)
        {
            GD.PushError("ReleaseShoalAudit requires Forward+ D3D12.");
            GetTree().Quit(1);
            return;
        }
        GetTree().Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        GetTree().NodeAdded += IsolatePatrol;
        GetTree().SceneChanged += OnSceneChanged;
    }

    private void IsolatePatrol(Node node)
    {
        if (node is not Main patrol) return;
        patrol.SuspendOnFocusLoss = false;
        patrol.VoyageSavePath = _isolatedPath + ".json";
        patrol.GetNode<SettingsPanel>("SettingsPanel").ConfigPath = _isolatedPath + ".cfg";
    }

    private async void OnSceneChanged()
    {
        var tree = GetTree();
        if (tree.CurrentScene is not Main patrol) return;
        tree.NodeAdded -= IsolatePatrol;
        tree.SceneChanged -= OnSceneChanged;
        try
        {
            await RunAudit(patrol);
            tree.Quit(0);
        }
        catch (Exception ex)
        {
            GD.PushError($"ReleaseShoalAudit FAILED: {ex}");
            tree.Quit(1);
        }
    }

    private async Task RunAudit(Main patrol)
    {
        var root = GetTree().Root;
        _viewportRid = root.GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(_viewportRid, true);

        // Wait for formal opening cover to clear and player lens to draw first frame.
        do { await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw); }
        while (root.Disable3D || root.GetCamera3D() != patrol.Player.Lens);
        await WaitFrames(20);

        GD.Print($"ShoalAudit Config: viewport={root.Size.X}x{root.Size.Y} scale={root.Scaling3DScale:F2} msaa={root.Msaa3D} driver={RenderingServer.GetCurrentRenderingDriverName()} gpu={RenderingServer.GetVideoAdapterName()}");

        patrol.Player.SetControlled(false);
        foreach (var layer in patrol.FindChildren("*", "CanvasLayer", true, false).OfType<CanvasLayer>())
            layer.Hide();
        var camera = patrol.Player.Lens;
        patrol.Player.BeginDebugFlight(camera, camera.GlobalTransform);
        patrol.Player.SetDebugFlightInput(false);
        camera.Fov = 68f;
        camera.Near = 0.2f;
        camera.Far = 4500f;

        patrol.Station.Clock.SetHour(14.5);
        patrol.Station.Clock.SetRateMultiplier(0f);
        patrol.Station.SetWeatherPreset(WeatherPreset.SeaBreeze);
        var streaming = patrol.Voyage.GetNode<VoyageStreaming>("Sectors");
        await WaitFrames(15);

        // 0. WATCH harbour looking east toward Spit Shoal (0.87 km HLOD horizon baseline).
        await PlaceView(patrol, Vector2.Zero, new Vector3(12f, 16f, 175f), new Vector3(860f, 2f, 140f), 0.0f);
        await WaitFrames(WarmupFrames);
        PrintStats(await MeasureWindow("watch_horizon_spit_hlod", SteadyFrames));

        // 1. Cold approach & steady audit: Spit Shoal (860, 140)
        await AuditIsland(patrol, streaming, "spit_shoal", new Vector2(860f, 140f),
            new Vector2(-340f, 0f), new Vector3(-34f, 2.8f, -24f), new Vector3(-46f, 1.8f, -38f),
            -0.75f, WeatherPreset.SeaBreeze, "spit_shoal_breeze");

        // 2. Cold approach & steady audit: Wrack Cove (1580, -340) — Fair Breeze
        await AuditIsland(patrol, streaming, "wrack_cove", new Vector2(1580f, -340f),
            new Vector2(-360f, 220f), new Vector3(14f, 3.8f, 42f), new Vector3(42f, 2.0f, 22f),
            -0.50f, WeatherPreset.SeaBreeze, "wrack_cove_breeze");

        // 3. Worst-case weather audit: Wrack Cove in Squall Rain + High Tide (+0.9m)
        patrol.Station.SetWeatherPreset(WeatherPreset.Squall);
        await PlaceView(patrol, new Vector2(1580f, -340f), new Vector3(-16f, 3.6f, 18f), new Vector3(6f, 2.4f, -14f), +0.9f);
        await WaitFrames(WarmupFrames + 12);
        PrintStats(await MeasureWindow("wrack_cove_squall_hightide", SteadyFrames));
        patrol.Station.SetWeatherPreset(WeatherPreset.SeaBreeze);

        // 4. Cold approach & steady audit: Shoal Atoll (560, -1480)
        await AuditIsland(patrol, streaming, "shoal_atoll", new Vector2(560f, -1480f),
            new Vector2(-220f, 360f), new Vector3(16f, 4.2f, -52f), new Vector3(58f, 2.2f, -68f),
            -0.65f, WeatherPreset.SeaBreeze, "shoal_atoll_breeze");

        // 5. Unload into open sea >750m away from all shoal islands, verify bounded residency.
        var openSea = new Vector2(2400f, -1400f);
        await PlaceView(patrol, openSea, new Vector3(0f, 18f, 0f), new Vector3(-80f, 4f, 40f), 0.0f);
        ulong unloadStart = Time.GetTicksMsec();
        while (streaming.GetChildren().OfType<ShoalIslandCoast>().Any())
        {
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            if (Time.GetTicksMsec() - unloadStart > 15_000)
                throw new TimeoutException("ShoalIslandCoast nodes did not unload after moving >750m offshore.");
        }
        await WaitFrames(20);
        double unloadVram = Performance.GetMonitor(Performance.Monitor.RenderTextureMemUsed) / (1024.0 * 1024.0);
        double unloadManaged = GC.GetTotalMemory(false) / (1024.0 * 1024.0);
        GD.Print(string.Format(CultureInfo.InvariantCulture,
            "ShoalAudit Unload: activeShoals=0 cached={0} installed={1} texVRAM={2:F1}MiB managed={3:F1}MiB",
            streaming.Metrics.Cached, streaming.Metrics.Installed, unloadVram, unloadManaged));

        // 6. Hot return to Wrack Cove (from LRU cache) — verify hot handoff window & steady budget.
        await AuditIsland(patrol, streaming, "wrack_cove", new Vector2(1580f, -340f),
            new Vector2(360f, -220f), new Vector3(14f, 3.8f, 42f), new Vector3(42f, 2.0f, 22f),
            -0.50f, WeatherPreset.SeaBreeze, "wrack_cove_hot_return");

        GD.Print("ReleaseShoalAudit COMPLETE.");
    }

    private async Task AuditIsland(Main patrol, VoyageStreaming streaming, string id, Vector2 center,
        Vector2 approachOffset, Vector3 eyeLocal, Vector3 targetLocal, float tide, WeatherPreset preset, string label)
    {
        patrol.Station.SetWeatherPreset(preset);
        patrol.Station.Ocean.Sea.SetTideLevel(tide);

        // Stage just outside near install boundary, then approach across streaming/handoff threshold.
        Vector2 startXz = center + approachOffset;
        await PlaceView(patrol, startXz, new Vector3(0f, 22f, 0f), new Vector3(-approachOffset.X, 2f, -approachOffset.Y), tide);
        await WaitFrames(20);

        // Record entire approach + Near streaming + HLOD handoff + first-draw window.
        var eventWall = new List<double>(256);
        var eventGpu = new List<double>(256);
        int gcStart = GC.CollectionCount(0) + GC.CollectionCount(1) + GC.CollectionCount(2);
        long prev = Stopwatch.GetTimestamp();

        const int approachSteps = 12;
        for (int s = 1; s <= approachSteps; s++)
        {
            float t = s / (float)approachSteps;
            Vector2 p = startXz.Lerp(center + new Vector2(eyeLocal.X, eyeLocal.Z), t);
            Vector3 curEye = patrol.Voyage.LocalPosition(new Vector3(p.X, Mathf.Lerp(22f, eyeLocal.Y, t), p.Y));
            Vector3 curTarget = patrol.Voyage.LocalPosition(new Vector3(center.X + targetLocal.X, targetLocal.Y, center.Y + targetLocal.Z));
            patrol.Player.RelocateDebugFlight(new Transform3D(Basis.LookingAt((curTarget - curEye).Normalized(), Vector3.Up), curEye));
            for (int f = 0; f < 3; f++)
            {
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                long now = Stopwatch.GetTimestamp();
                eventWall.Add((now - prev) * 1000.0 / Stopwatch.Frequency);
                prev = now;
                double gpu = RenderingServer.ViewportGetMeasuredRenderTimeGpu(_viewportRid);
                if (gpu > 0.0) eventGpu.Add(gpu);
            }
        }

        ulong waitStart = Time.GetTicksMsec();
        while (true)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            long now = Stopwatch.GetTimestamp();
            eventWall.Add((now - prev) * 1000.0 / Stopwatch.Frequency);
            prev = now;
            double gpu = RenderingServer.ViewportGetMeasuredRenderTimeGpu(_viewportRid);
            if (gpu > 0.0) eventGpu.Add(gpu);

            var status = streaming.GetHlodStatus(id);
            if (streaming.RequiredReady(center) && status.Displayed == IslandVisualTier.Near && !status.IsTransitioning)
                break;
            if (Time.GetTicksMsec() - waitStart > 30_000)
                throw new TimeoutException($"Timed out entering Near tier for {id} ({label}).");
        }

        // Capture 24 post-handoff first-draw frames inside the event window.
        for (int f = 0; f < 24; f++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            long now = Stopwatch.GetTimestamp();
            eventWall.Add((now - prev) * 1000.0 / Stopwatch.Frequency);
            prev = now;
            double gpu = RenderingServer.ViewportGetMeasuredRenderTimeGpu(_viewportRid);
            if (gpu > 0.0) eventGpu.Add(gpu);
        }
        int gcDelta = (GC.CollectionCount(0) + GC.CollectionCount(1) + GC.CollectionCount(2)) - gcStart;
        PrintStats(Summarize(label + "_stream_handoff", eventWall, eventGpu, gcDelta));

        // Verify live ShoalIslandCoast + subtrees & apply preview tide cleanly.
        await PlaceView(patrol, center, eyeLocal, targetLocal, tide);
        var shoal = streaming.GetChildren().OfType<ShoalIslandCoast>().FirstOrDefault(n => n.Visible);
        if (shoal == null) throw new InvalidOperationException($"{label}: expected visible ShoalIslandCoast in Near tier.");
        shoal.ApplyTideForPreview(tide);
        if (shoal.GetNodeOrNull("WreckageSections") == null || shoal.GetNodeOrNull("DuneVegetation") == null || shoal.GetNodeOrNull("StrandlineMicro") == null)
            throw new InvalidOperationException($"{label}: missing expected ShoalIslandCoast subtrees.");

        await WaitFrames(WarmupFrames);
        PrintStats(await MeasureWindow(label + "_steady", SteadyFrames));
    }

    private async Task PlaceView(Main patrol, Vector2 anchor, Vector3 localEye, Vector3 localTarget, float tide)
    {
        patrol.Station.Ocean.Sea.SetTideLevel(tide);
        Vector3 eye = patrol.Voyage.LocalPosition(new Vector3(anchor.X + localEye.X, localEye.Y, anchor.Y + localEye.Z));
        Vector3 target = patrol.Voyage.LocalPosition(new Vector3(anchor.X + localTarget.X, localTarget.Y, anchor.Y + localTarget.Z));
        patrol.Player.RelocateDebugFlight(new Transform3D(Basis.LookingAt((target - eye).Normalized(), Vector3.Up), eye));
        for (int i = 0; i < 4; i++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.PhysicsFrame);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        eye = patrol.Voyage.LocalPosition(new Vector3(anchor.X + localEye.X, localEye.Y, anchor.Y + localEye.Z));
        target = patrol.Voyage.LocalPosition(new Vector3(anchor.X + localTarget.X, localTarget.Y, anchor.Y + localTarget.Z));
        patrol.Player.RelocateDebugFlight(new Transform3D(Basis.LookingAt((target - eye).Normalized(), Vector3.Up), eye));
        patrol.Station.Ocean.Sea.UpdateSurfaceObserver(patrol.Player.Lens);
    }

    private async Task<WindowStats> MeasureWindow(string label, int frameCount)
    {
        var wall = new List<double>(frameCount);
        var gpu = new List<double>(frameCount);
        int gcStart = GC.CollectionCount(0) + GC.CollectionCount(1) + GC.CollectionCount(2);
        long prev = Stopwatch.GetTimestamp();
        for (int i = 0; i < frameCount; i++)
        {
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            long now = Stopwatch.GetTimestamp();
            wall.Add((now - prev) * 1000.0 / Stopwatch.Frequency);
            prev = now;
            double g = RenderingServer.ViewportGetMeasuredRenderTimeGpu(_viewportRid);
            if (g > 0.0) gpu.Add(g);
        }
        int gcDelta = (GC.CollectionCount(0) + GC.CollectionCount(1) + GC.CollectionCount(2)) - gcStart;
        return Summarize(label, wall, gpu, gcDelta);
    }

    private static WindowStats Summarize(string label, List<double> wall, List<double> gpu, int gcDelta)
    {
        var sw = wall.OrderBy(v => v).ToList();
        var sg = gpu.OrderBy(v => v).ToList();
        int o16 = 0, o22 = 0, o33 = 0;
        double o33Total = 0.0;
        foreach (double v in wall)
        {
            if (v > Budget60Ms) o16++;
            if (v > BudgetP99Ms) o22++;
            if (v > BudgetHitchMs) { o33++; o33Total += v; }
        }
        return new WindowStats(
            label, wall.Count,
            Percentile(sw, 0.50), Percentile(sw, 0.95), Percentile(sw, 0.99), sw.Count > 0 ? sw[^1] : 0.0,
            o16, o22, o33, o33Total,
            sg.Count, Percentile(sg, 0.50), Percentile(sg, 0.95), Percentile(sg, 0.99),
            Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame),
            Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame),
            Performance.GetMonitor(Performance.Monitor.RenderTextureMemUsed) / (1024.0 * 1024.0),
            GC.GetTotalMemory(false) / (1024.0 * 1024.0),
            gcDelta);
    }

    private static void PrintStats(WindowStats s)
    {
        double p16 = s.Frames > 0 ? 100.0 * s.Over16 / s.Frames : 0.0;
        double p22 = s.Frames > 0 ? 100.0 * s.Over22 / s.Frames : 0.0;
        double p33 = s.Frames > 0 ? 100.0 * s.Over33 / s.Frames : 0.0;
        GD.Print(string.Format(CultureInfo.InvariantCulture,
            "ShoalAudit [{0}] n={1} wall P50={2:F2}ms P95={3:F2}ms P99={4:F2}ms Max={5:F2}ms | >16.67={6}({7:F1}%) >22.22={8}({9:F1}%) >33.33={10}({11:F1}%,sum={12:F1}ms) | gpu(n={13}) P50={14:F2}ms P95={15:F2}ms P99={16:F2}ms | draws={17:F0} prims={18:F0} texVRAM={19:F1}MiB managed={20:F1}MiB gc={21}",
            s.Label, s.Frames, s.WallP50, s.WallP95, s.WallP99, s.WallMax,
            s.Over16, p16, s.Over22, p22, s.Over33, p33, s.Over33TotalMs,
            s.ValidGpuFrames, s.GpuP50, s.GpuP95, s.GpuP99,
            s.Draws, s.Prims, s.TexVramMiB, s.ManagedMiB, s.GcCollections));
    }

    private async Task WaitFrames(int count)
    {
        for (int i = 0; i < count; i++)
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }

    private static double Percentile(List<double> sorted, double p)
    {
        if (sorted.Count == 0) return 0.0;
        int idx = Math.Clamp((int)Math.Ceiling(p * sorted.Count) - 1, 0, sorted.Count - 1);
        return sorted[idx];
    }
}
