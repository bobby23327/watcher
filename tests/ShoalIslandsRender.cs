using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class ShoalIslandsRender : AsyncSceneTest
{
    private const string GamePath = "res://game/main.tscn";
    private const string OutputDir = "res://.godot/shoal-verify";
    private const int FrameSampleCount = 45;

    private Main _game;
    private VoyageStreaming _streaming;
    private Camera3D _camera;
    private Rid _viewportRid;
    private string _outAbs;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new NotSupportedException("ShoalIslandsRender requires Forward+ D3D12.");

        _outAbs = ProjectSettings.GlobalizePath(OutputDir);
        Directory.CreateDirectory(_outAbs);

        DisplayServer.WindowRequestHdrOutput(false);
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        Root.Size = new Vector2I(1280, 720);
        Root.Scaling3DScale = 1f;
        Root.Msaa3D = Viewport.Msaa.Msaa2X;
        _viewportRid = Root.GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(_viewportRid, true);

        _game = GD.Load<PackedScene>(GamePath).Instantiate<Main>();
        _game.EnableVoyage = true;
        _game.SuspendOnFocusLoss = false;
        _game.VoyageSavePath = Path.Combine(_outAbs, $"shoal-render-{Guid.NewGuid():N}.json");
        Root.AddChild(_game);

        // Wait for opening/voyage setup to settle.
        for (int i = 0; i < 30; i++) await ToSignal(this, SignalName.ProcessFrame);

        _streaming = _game.Voyage.GetNode<VoyageStreaming>("Sectors");
        _camera = _game.Player.Lens;
        _game.Player.SetControlled(false);
        foreach (var layer in _game.FindChildren("*", "CanvasLayer", true, false).OfType<CanvasLayer>())
            layer.Hide();
        _game.Player.BeginDebugFlight(_camera, _camera.GlobalTransform);
        _game.Player.SetDebugFlightInput(false);
        _camera.Fov = 68f;
        _camera.Near = 0.2f;
        _camera.Far = 4500f;

        _game.Station.Clock.SetHour(14.5);
        _game.Station.Clock.SetRateMultiplier(0f);
        _game.Station.SetWeatherPreset(WeatherPreset.SeaBreeze);
        await WaitFrames(15);

        // 14. WATCH main island south sandy cove close-up — capture FIRST while WATCH is in full Near detail!
        await CaptureAt("watch_station", Vector2.Zero, new Vector3(-58f, 3.0f, 51.5f), new Vector3(-71f, 0.5f, 42.5f),
            -0.45f, WeatherPreset.SeaBreeze, "14_watch_beach_upgraded.png", measureFrames: false);

        // 1. WATCH harbour sightline looking east toward Spit Shoal (0.87 km) — tests Far/Mid HLOD silhouette.
        await CaptureAt(null, Vector2.Zero, new Vector3(12f, 16f, 175f), new Vector3(860f, 2f, 140f),
            0.0f, WeatherPreset.SeaBreeze, "01_watch_horizon_spit.png", measureFrames: false);

        // 2-4. Island 1: Spit Shoal (860, 140) — Full Near tier!
        await TravelToIsland("spit_shoal", new Vector2(860f, 140f));
        await CaptureAt("spit_shoal", new Vector2(860f, 140f), new Vector3(-92f, 38f, 44f), new Vector3(-6f, 1.5f, -4f),
            -0.9f, WeatherPreset.SeaBreeze, "02_spit_aerial_low_tide.png", measureFrames: true);
        await CaptureAt("spit_shoal", new Vector2(860f, 140f), new Vector3(-92f, 38f, 44f), new Vector3(-6f, 1.5f, -4f),
            +0.9f, WeatherPreset.SeaBreeze, "03_spit_aerial_high_tide.png", measureFrames: false);
        await CaptureAt("spit_shoal", new Vector2(860f, 140f), new Vector3(-34f, 2.8f, -24f), new Vector3(-46f, 1.8f, -38f),
            -0.75f, WeatherPreset.SeaBreeze, "04_spit_closeup_pilings_nets.png", measureFrames: true);

        // 5-7. Island 2: Wrack Cove (1580, -340) — Fair Weather Full Near tier!
        await TravelToIsland("wrack_cove", new Vector2(1580f, -340f));
        await CaptureAt("wrack_cove", new Vector2(1580f, -340f), new Vector3(-110f, 58f, 118f), new Vector3(8f, 2.5f, -8f),
            -0.9f, WeatherPreset.SeaBreeze, "05_wrack_aerial_low_tide.png", measureFrames: true);
        await CaptureAt("wrack_cove", new Vector2(1580f, -340f), new Vector3(-110f, 58f, 118f), new Vector3(8f, 2.5f, -8f),
            +0.9f, WeatherPreset.SeaBreeze, "06_wrack_aerial_high_tide.png", measureFrames: false);
        await CaptureAt("wrack_cove", new Vector2(1580f, -340f), new Vector3(14f, 3.8f, 42f), new Vector3(42f, 2.0f, 22f),
            -0.5f, WeatherPreset.SeaBreeze, "07_wrack_closeup_buoys_driftwood.png", measureFrames: true);
        await CaptureAt("wrack_cove", new Vector2(1580f, -340f), new Vector3(-6f, 6.2f, -32f), new Vector3(16f, 5.2f, -54f),
            -0.3f, WeatherPreset.SeaBreeze, "13_wrack_closeup_dune_grass_net.png", measureFrames: false);

        // 8-11. Island 3: Shoal Atoll (560, -1480) — Fair Weather Full Near tier!
        await TravelToIsland("shoal_atoll", new Vector2(560f, -1480f));
        await CaptureAt("shoal_atoll", new Vector2(560f, -1480f), new Vector3(-148f, 82f, 198f), new Vector3(-10f, 3.0f, -15f),
            -0.9f, WeatherPreset.SeaBreeze, "08_atoll_aerial_low_tide.png", measureFrames: true);
        await CaptureAt("shoal_atoll", new Vector2(560f, -1480f), new Vector3(-148f, 82f, 198f), new Vector3(-10f, 3.0f, -15f),
            +0.9f, WeatherPreset.SeaBreeze, "09_atoll_aerial_high_tide.png", measureFrames: false);
        await CaptureAt("shoal_atoll", new Vector2(560f, -1480f), new Vector3(16f, 4.2f, -52f), new Vector3(58f, 2.2f, -68f),
            -0.65f, WeatherPreset.SeaBreeze, "10_atoll_closeup_lagoon_wrecks.png", measureFrames: true);
        await CaptureAt("shoal_atoll", new Vector2(560f, -1480f), new Vector3(-104f, 21.8f, -50f), new Vector3(28f, 1.5f, 16f),
            -0.4f, WeatherPreset.SeaBreeze, "11_atoll_summit_overlook.png", measureFrames: true);
        // 16. Sunlit WSW close-up of shoal_atoll's sculpted NW rocky headland, stunted salt pines, gorse & 10-species dune grass.
        await CaptureAt("shoal_atoll", new Vector2(560f, -1480f), new Vector3(-128f, 19.2f, -44f), new Vector3(-114f, 16.4f, -64.5f),
            -0.45f, WeatherPreset.SeaBreeze, "16_atoll_headland_pines_gorse.png", measureFrames: true);

        // 15. LEGACY twin island beach close-up — upgraded North Sea wind-rippled sand & wet swash.
        await TravelToIsland("legacy_watch", new Vector2(-1120f, 860f));
        await CaptureAt("legacy_watch", new Vector2(-1120f, 860f), new Vector3(-18.5f, 3.6f, 36.5f), new Vector3(-8.5f, 0.6f, 29.5f),
            -0.45f, WeatherPreset.SeaBreeze, "15_legacy_beach_upgraded.png", measureFrames: false);

        // 12. Squall Storm Rain shot on Wrack Cove (last so storm weather never bleeds into fair-weather shots!)
        await TravelToIsland("wrack_cove", new Vector2(1580f, -340f));
        await CaptureAt("wrack_cove", new Vector2(1580f, -340f), new Vector3(-16f, 3.6f, 18f), new Vector3(6f, 2.4f, -14f),
            +0.2f, WeatherPreset.Squall, "12_wrack_squall_rain.png", measureFrames: true);

        _game.QueueFree();
        await WaitFrames(3);
        GD.Print($"ShoalIslandsRender COMPLETE: 16 captures saved to {_outAbs}");
        Quit();
    }

    private async Task TravelToIsland(string id, Vector2 center)
    {
        // Place the flying player at the island so VoyageRuntime itself rebases, streams Near, binds shelf, and promotes HLOD to Near!
        Vector3 localAnchor = _game.Voyage.LocalPosition(new Vector3(center.X, 18f, center.Y));
        _game.Player.RelocateDebugFlight(new Transform3D(Basis.Identity, localAnchor));
        ulong started = Time.GetTicksMsec();
        ulong lastLog = started;
        while (true)
        {
            await ToSignal(this, SignalName.PhysicsFrame);
            await ToSignal(this, SignalName.ProcessFrame);
            var hlod = _streaming.GetHlodStatus(id);
            if (_streaming.RequiredReady(center) && hlod.Displayed == IslandVisualTier.Near && !hlod.IsTransitioning)
                break;
            ulong now = Time.GetTicksMsec();
            if (now - lastLog > 5_000)
            {
                lastLog = now;
                var m = _streaming.Metrics;
                GD.Print($"  [Wait {id}] {(now - started) / 1000.0:F1}s displayed={hlod.Displayed} desired={hlod.Desired} ready={_streaming.RequiredReady(center)} blocked='{_streaming.BlockedReason(center)}' R={m.Reading} P={m.Prepared} I={m.Installed}");
            }
            if (now - started > 60_000)
            {
                var m = _streaming.Metrics;
                throw new TimeoutException($"Timed out entering Near tier for {id} (displayed={hlod.Displayed}, desired={hlod.Desired}, ready={_streaming.RequiredReady(center)}, blocked='{_streaming.BlockedReason(center)}', R={m.Reading}, P={m.Prepared}, I={m.Installed}).");
            }
        }
        await WaitFrames(15);
    }

    private async Task CaptureAt(string expectedNearId, Vector2 islandCenter, Vector3 localEye, Vector3 localTarget,
        float tide, WeatherPreset preset, string fileName, bool measureFrames)
    {
        _game.Station.SetWeatherPreset(preset);
        _game.Station.Ocean.Sea.SetTideLevel(tide);

        Vector3 eye = _game.Voyage.LocalPosition(new Vector3(islandCenter.X + localEye.X, localEye.Y, islandCenter.Y + localEye.Z));
        Vector3 target = _game.Voyage.LocalPosition(new Vector3(islandCenter.X + localTarget.X, localTarget.Y, islandCenter.Y + localTarget.Z));
        var view = new Transform3D(Basis.LookingAt((target - eye).Normalized(), Vector3.Up), eye);
        _game.Player.RelocateDebugFlight(view);
        _camera.MakeCurrent();

        // Wait a few physics frames in case relocating triggered a VoyageRuntime rebase, then re-align exact view.
        for (int i = 0; i < 6; i++)
        {
            await ToSignal(this, SignalName.PhysicsFrame);
            await ToSignal(this, SignalName.ProcessFrame);
        }
        eye = _game.Voyage.LocalPosition(new Vector3(islandCenter.X + localEye.X, localEye.Y, islandCenter.Y + localEye.Z));
        target = _game.Voyage.LocalPosition(new Vector3(islandCenter.X + localTarget.X, localTarget.Y, islandCenter.Y + localTarget.Z));
        view = new Transform3D(Basis.LookingAt((target - eye).Normalized(), Vector3.Up), eye);
        _game.Player.RelocateDebugFlight(view);
        _game.Station.Ocean.Sea.UpdateSurfaceObserver(_camera);

        foreach (var shoal in _streaming.GetChildren().OfType<ShoalIslandCoast>())
            shoal.ApplyTideForPreview(tide);

        if (expectedNearId != null)
        {
            ulong started = Time.GetTicksMsec();
            while (true)
            {
                var status = _streaming.GetHlodStatus(expectedNearId);
                bool watchReady = expectedNearId != "watch_station" || _game.Station.CanApproach(eye);
                if (status.Displayed == IslandVisualTier.Near && !status.IsTransitioning && watchReady) break;
                await ToSignal(this, SignalName.ProcessFrame);
                if (Time.GetTicksMsec() - started > 15_000)
                    throw new InvalidOperationException($"{fileName}: expected {expectedNearId} in Near tier, got {status.Displayed} (watchReady={watchReady}).");
            }
        }

        await WaitFrames(22);

        if (measureFrames)
        {
            var wallMs = new List<double>(FrameSampleCount);
            var gpuMs = new List<double>(FrameSampleCount);
            long prev = Stopwatch.GetTimestamp();
            for (int i = 0; i < FrameSampleCount; i++)
            {
                await ToSignal(this, SignalName.ProcessFrame);
                long now = Stopwatch.GetTimestamp();
                wallMs.Add((now - prev) * 1000.0 / Stopwatch.Frequency);
                prev = now;
                double gpu = RenderingServer.ViewportGetMeasuredRenderTimeGpu(_viewportRid);
                if (gpu > 0.0) gpuMs.Add(gpu);
            }
            wallMs.Sort();
            gpuMs.Sort();
            double w50 = Percentile(wallMs, 0.50);
            double w95 = Percentile(wallMs, 0.95);
            double g50 = gpuMs.Count > 0 ? Percentile(gpuMs, 0.50) : 0.0;
            double g95 = gpuMs.Count > 0 ? Percentile(gpuMs, 0.95) : 0.0;
            double draws = Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame);
            double prims = Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame);
            double texMib = Performance.GetMonitor(Performance.Monitor.RenderTextureMemUsed) / (1024.0 * 1024.0);
            GD.Print($"  [Perf] {fileName}: wall P50={w50:F2}ms P95={w95:F2}ms | gpu P50={g50:F2}ms P95={g95:F2}ms | draws={draws:F0} prims={prims:F0} texVRAM={texMib:F1}MiB");
        }

        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var img = Root.GetTexture().GetImage();
        string full = Path.Combine(_outAbs, fileName);
        img.SavePng(full);
        GD.Print($"  [Shot] {fileName} saved ({img.GetWidth()}x{img.GetHeight()})");
    }

    private async Task WaitFrames(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(this, SignalName.ProcessFrame);
    }

    private static double Percentile(List<double> sorted, double p)
    {
        if (sorted.Count == 0) return 0.0;
        int idx = Math.Clamp((int)Math.Ceiling(p * sorted.Count) - 1, 0, sorted.Count - 1);
        return sorted[idx];
    }
}
