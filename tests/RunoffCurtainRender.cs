using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class RunoffCurtainRender : AsyncSceneTest
{
    private const string DefaultOutput = "res://.godot/runoff-curtain-review";
    private const int TimingWarmup = 48;
    private const int TimingSamples = 120;
    private static readonly Vector2I CaptureSize = new(1600, 900);
    private static readonly Vector2I TimingSize = new(1920, 1080);

    private Main _game;
    private WatchStation _station;
    private LighthouseBeacon _beacon;
    private RunoffCurtain _lantern;
    private RunoffCurtain _shed;
    private RunoffCurtain _jetty;
    private Camera3D _eye;
    private string _directory;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetCurrentRenderingMethod() != "forward_plus" || RenderingServer.GetRenderingDevice() == null)
            throw new InvalidOperationException("Runoff curtain review needs Forward+ rendering.");
        var args = OS.GetCmdlineUserArgs();
        bool measure = args.Contains("--measure");
        _directory = args.FirstOrDefault(a => a.StartsWith("--output=", StringComparison.Ordinal))?[9..] ?? DefaultOutput;
        Directory.CreateDirectory(ProjectSettings.GlobalizePath(_directory));
        OpenScene(measure ? TimingSize : CaptureSize);
        await DrawFrames(48);
        if (measure) await MeasureCloseUpCost();
        else await CaptureAllViews();
        _game.QueueFree();
        await DrawFrames(8);
        Quit();
    }

    private void OpenScene(Vector2I size)
    {
        Root.HdrOutputRequested = false;
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.Borderless = true;
        Root.Size = size;
        Root.Unresizable = true;
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        GD.Seed(47149);
        _game = GD.Load<PackedScene>("res://game/main.tscn").Instantiate<Main>();
        _game.VoyageSavePath = ProjectSettings.GlobalizePath($"{_directory}/voyage.json");
        _game.PaintProfilePath = $"{_directory}/paint.cfg";
        _game.SuspendOnFocusLoss = false;
        _game.GetNode<SettingsPanel>("SettingsPanel").ConfigPath = $"{_directory}/settings.cfg";
        Root.AddChild(_game);
        _station = _game.Station;
        _beacon = _station.RequireFixture<LighthouseBeacon>(_station.Coast.BeaconFixture);
        _beacon.RotationsPerMinute = 0f;
        _station.Clock.SetHour(22.6);
        _station.Clock.SetRateMultiplier(1.0);
        _game.Voyage.SetPlayerActive(false);
        _eye = (Camera3D)_game.Player.Lens.Duplicate();
        _eye.Fov = 52f;
        _game.AddChild(_eye);
        _eye.MakeCurrent();
        _lantern = _station.GetNode<RunoffCurtain>("LighthouseSite/LanternEave");
        _shed = _station.GetNode<RunoffCurtain>("Runoff/ShedEave");
        _jetty = _station.GetNode<RunoffCurtain>("Runoff/JettyEdge");
        SetStorm(270f, 22f, 65f);
    }

    private void SetStorm(float windFromDeg, float windSpeed, float rainMmH)
    {
        _station.SetWeather(WatchStation.SeaState.Squall);
        _station.Ocean.SetConditions(new AirConditions(windFromDeg, windSpeed, rainMmH));
        foreach (var curtain in new[] { _lantern, _shed, _jetty })
        {
            curtain._Process(2.0);
            curtain._Process(2.0);
        }
    }

    private void Aim(Vector3 eye, Vector3 target, float fov = 52f)
    {
        _eye.Fov = fov;
        _eye.LookAtFromPosition(eye, target);
        _station.Ocean.Rain.Follow(eye, 0f);
    }

    private async Task CaptureAllViews()
    {
        var tower = _station.GetNode<Node3D>("LighthouseSite/Lighthouse");
        Vector3 roofCenter = tower.ToGlobal(new Vector3(0f, 14.3f, 0f));

        // 1. Exterior lantern mid-shot (user screenshot angle) with beam off-axis & sweeping across curtain.
        Aim(tower.ToGlobal(new Vector3(-7.6f, 14.8f, 8.8f)), roofCenter + new Vector3(0.4f, 0.1f, 0f), 46f);
        _beacon.GlobalRotation = new Vector3(0f, Mathf.DegToRad(35f), 0f);
        await SaveFrame("01_exterior_mid_squall");

        _beacon.GlobalRotation = new Vector3(0f, Mathf.DegToRad(140f), 0f);
        await SaveFrame("02_exterior_mid_beam_sweep");

        // 1b. Light rain vs post-rain draining lag on the exact same exterior angle.
        SetStorm(270f, 14f, 8f);
        _beacon.GlobalRotation = new Vector3(0f, Mathf.DegToRad(35f), 0f);
        await SaveFrame("03_exterior_light_rain");

        SetStorm(270f, 22f, 65f);
        _station.Ocean.SetConditions(new AirConditions(270f, 16f, 0f));
        _lantern._Process(2.6);
        await SaveFrame("04_exterior_draining_lag");

        // Restore full storm for remaining viewpoints.
        SetStorm(270f, 22f, 65f);
        _beacon.GlobalRotation = new Vector3(0f, Mathf.DegToRad(110f), 0f);

        // 2. Standing on the Iron Gallery looking along and up through the curtain (leeward & windward).
        Aim(tower.ToGlobal(new Vector3(0.4f, 13.65f, 3.92f)), tower.ToGlobal(new Vector3(3.9f, 14.65f, 0.4f)), 68f);
        await SaveFrame("05_gallery_close_leeward");

        Aim(tower.ToGlobal(new Vector3(-0.6f, 13.65f, 3.85f)), tower.ToGlobal(new Vector3(-3.65f, 14.4f, 0.2f)), 68f);
        await SaveFrame("06_gallery_close_windward");

        // 3. Inside the lantern room looking outward through the glazing at the pouring storm curtain.
        Aim(tower.ToGlobal(new Vector3(0.3f, 14.2f, 1.4f)), tower.ToGlobal(new Vector3(4.5f, 14.0f, 1.4f)), 74f);
        await SaveFrame("07_lantern_inside_out");

        // 4. Harbour Diesel Shed eave & Supply Jetty edge close-ups (at dusk/storm for clarity).
        _station.Clock.SetHour(18.8);
        SetStorm(220f, 18f, 60f);
        var shed = _station.GetNode<Node3D>("Harbour/DieselStation");
        Aim(shed.ToGlobal(new Vector3(-1.8f, 1.75f, -5.8f)), shed.ToGlobal(new Vector3(0.4f, 1.55f, -2.33f)), 58f);
        await SaveFrame("08_harbour_shed_eave");

        var jetty = _station.GetNode<Node3D>("Harbour/SupplyJetty");
        Aim(jetty.ToGlobal(new Vector3(4.6f, 0.55f, 3.2f)), jetty.ToGlobal(new Vector3(1.32f, -0.55f, 2.4f)), 56f);
        await SaveFrame("09_harbour_jetty_edge");

        // 5. Distant/offshore silhouette looking back at lighthouse dome in storm.
        _station.Clock.SetHour(22.6);
        SetStorm(270f, 22f, 65f);
        Aim(tower.ToGlobal(new Vector3(-38f, 10f, 44f)), roofCenter, 36f);
        await SaveFrame("10_offshore_silhouette");
        GD.Print($"Captured 10 runoff curtain inspection views in {_directory}.");
    }

    private async Task MeasureCloseUpCost()
    {
        var tower = _station.GetNode<Node3D>("LighthouseSite/Lighthouse");
        Vector3 roofCenter = tower.ToGlobal(new Vector3(0f, 14.3f, 0f));
        Aim(tower.ToGlobal(new Vector3(-5.8f, 14.6f, 6.2f)), roofCenter, 48f);
        _beacon.GlobalRotation = new Vector3(0f, Mathf.DegToRad(135f), 0f);
        var viewport = Root.GetViewportRid();
        RenderingServer.ViewportSetMeasureRenderTime(viewport, true);

        var gpuByMode = new Dictionary<string, List<double>> { ["off"] = [], ["on"] = [] };
        var wallByMode = new Dictionary<string, List<double>> { ["off"] = [], ["on"] = [] };
        foreach (string phase in new[] { "off-1", "on-1", "on-2", "off-2" })
        {
            bool enabled = phase.StartsWith("on", StringComparison.Ordinal);
            _lantern.Visible = enabled;
            await DrawFrames(TimingWarmup);
            long prev = Stopwatch.GetTimestamp();
            var gpuSamples = new List<double>(TimingSamples);
            var wallSamples = new List<double>(TimingSamples);
            for (int f = 0; f < TimingSamples; f++)
            {
                await DrawFrames(1);
                long now = Stopwatch.GetTimestamp();
                gpuSamples.Add(RenderingServer.ViewportGetMeasuredRenderTimeGpu(viewport));
                wallSamples.Add(Stopwatch.GetElapsedTime(prev, now).TotalMilliseconds);
                prev = now;
            }
            string key = enabled ? "on" : "off";
            gpuByMode[key].AddRange(gpuSamples);
            wallByMode[key].AddRange(wallSamples);
            GD.Print($"RunoffCloseUp {phase}: GPU P50={Percentile(gpuSamples, 0.50):F3} ms P95={Percentile(gpuSamples, 0.95):F3} ms | Wall P50={Percentile(wallSamples, 0.50):F3} ms");
        }
        double deltaGpuP50 = Percentile(gpuByMode["on"], 0.50) - Percentile(gpuByMode["off"], 0.50);
        double deltaGpuP95 = Percentile(gpuByMode["on"], 0.95) - Percentile(gpuByMode["off"], 0.95);
        double deltaWallP50 = Percentile(wallByMode["on"], 0.50) - Percentile(wallByMode["off"], 0.50);
        GD.Print($"RunoffCloseUp summary (1080p): dGPU P50={deltaGpuP50:+0.000;-0.000} ms, dGPU P95={deltaGpuP95:+0.000;-0.000} ms, dWall P50={deltaWallP50:+0.000;-0.000} ms");
    }

    private static double Percentile(List<double> values, double fraction)
    {
        var sorted = values.OrderBy(v => v).ToArray();
        int idx = Math.Clamp((int)Math.Ceiling(fraction * sorted.Length) - 1, 0, sorted.Length - 1);
        return sorted[idx];
    }

    private async Task SaveFrame(string name)
    {
        await DrawFrames(10);
        using var image = SdrReferenceCapture.Read(Root);
        var status = image.SavePng($"{_directory}/{name}.png");
        if (status != Error.Ok) throw new IOException($"Unable to save {name}: {status}.");
    }

    private async Task DrawFrames(int count)
    {
        for (int i = 0; i < count; i++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }
}
