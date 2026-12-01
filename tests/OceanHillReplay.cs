using Godot;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

public partial class OceanHillReplay : AsyncSceneTest
{
    private const float WavePhase = 32.375f;
    private const int Seed = 40352;
    private const double LightHour = 16.5;
    private const string Throttle = "survey_forward";
    private Main _game;
    private string _output;
    private Ocean Sea => _game.Station.Ocean.Sea;
    private IslandClock Clock => _game.Station.Clock;
    private VoyageRuntime Voyage => _game.Voyage;
    private SurveyBoat Boat => Voyage.Boat;
    private Camera3D Eye => _game.Player.Lens;
    private Vector3 Lamp => _game.Station.Ocean.Atmosphere.CaptureOffshore().Position;

    protected override async Task RunTest()
    {
        var args = OS.GetCmdlineUserArgs();
        if (args.Length != 2 || args[0] is not ("capture" or "sail" or "ridges" or "timing-full" or "timing-waves"))
            throw new ArgumentException("Use -- capture|sail|ridges|timing-full|timing-waves OUTPUT_DIRECTORY.");
        bool timing = args[0].StartsWith("timing-", StringComparison.Ordinal);
        SetDisplay(timing);
        _output = Directory.CreateDirectory(ProjectSettings.GlobalizePath(args[1])).FullName;
        if (File.Exists(Path.Combine(_output, "conditions.json"))) throw new IOException("Choose a fresh replay directory.");
        OpenGame();
        try
        {
            await SetConditions();
            var route = SurveyRoute();
            ReportConditions(route);
            if (timing) await MeasureTiming(route, args[0] == "timing-full");
            else if (args[0] == "sail") await SailRoute(route);
            else if (args[0] == "ridges") await CaptureRidges(route);
            else await CaptureReference(route);
        }
        finally { await CloseGame(); }
        Quit();
    }

    private void SetDisplay(bool timing)
    {
        string[] engine = System.Environment.GetCommandLineArgs().TakeWhile(x => x != "--").ToArray();
        int fixedFlag = Array.IndexOf(engine, "--fixed-fps");
        Require(timing ? fixedFlag < 0 : fixedFlag >= 0 && engine.ElementAtOrDefault(fixedFlag + 1) == "60",
            "Visual replay needs --fixed-fps 60, timing needs the real engine clock.");
        Require(RenderingServer.GetRenderingDevice() != null && RenderingServer.GetCurrentRenderingMethod() == "forward_plus",
            "Ocean hill replay requires a Forward+ GPU.");
        int resolutionFlag = Array.IndexOf(engine, "--resolution");
        string[] resolution = engine.ElementAtOrDefault(resolutionFlag + 1)?.Split('x');
        Require(resolutionFlag >= 0 && resolution?.Length == 2, "Set an explicit native --resolution WIDTHxHEIGHT.");
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.Borderless = true;
        Root.Size = new(int.Parse(resolution[0]), int.Parse(resolution[1]));
        Root.Unresizable = true;
        Root.HdrOutputRequested = false;
        Root.Scaling3DScale = 1f;
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled, Root.GetWindowId());
        Engine.MaxFps = 0;
    }

    private void OpenGame()
    {
        GD.Seed(Seed);
        _game = GD.Load<PackedScene>("res://game/main.tscn").Instantiate<Main>();
        _game.StreamStationRegions = true;
        _game.SuspendOnFocusLoss = false;
        _game.VoyageSavePath = Path.Combine(_output, "voyage.json");
        _game.GetNode<SettingsPanel>("SettingsPanel").ConfigPath = Path.Combine(_output, "settings.cfg");
        _game.GetNode<Weather>("WatchStation/Weather").WeatherSeed = Seed;
        Root.AddChild(_game);
        Require(Clock.SetRateMultiplier(0) == Error.Ok, "Could not freeze the environment clock.");
    }

    private async Task SetConditions()
    {
        Require(_game.Station.SetWeatherPreset(WeatherPreset.SeaBreeze) == Error.Ok, "Sea breeze preset unavailable.");
        _game.Station.Ocean.SetWindOverride(AirConditions.DefaultBearing, 0f);
        Clock.RestoreVoyageClock(LightHour, WavePhase);
        Sea.SetPatrolWaves(false, Seed);
        Sea.ClearSpecialWaves();
        Sea.SetTideLevel(0f);
        var home = Voyage.Chart.HomeBerth.Land;
        var sectors = Voyage.GetNode<VoyageStreaming>("Sectors");
        long started = Stopwatch.GetTimestamp();
        while (Voyage.IsPlacing || !sectors.RequiredReady(Xz(home)))
        {
            if (Stopwatch.GetElapsedTime(started) > TimeSpan.FromMinutes(3)) throw new TimeoutException("Home pier streaming.");
            await Draw();
        }
        Sea.RestoreVoyageWaveTime(WavePhase);
        Sea.SetHillStrengthPreview(1f);
        Sea._Process(0);
        await Frames(8);
        Require(Lamp.Y > 30f, "The resident lighthouse did not publish its optical center.");
    }

    private void ReportConditions(HillRoute route) => Write("conditions", new
    {
        scene = _game.SceneFilePath, seed = Seed, hill_seed = Sea.HillConfig.Seed, count = Sea.HillConfig.HillCount,
        wave_seconds = WavePhase, island_hour = Clock.Hour, wind_m_s = _game.Station.Ocean.Conditions.WindSpeed,
        preset = _game.Station.Ocean.Preset.ToString(), full_hill_strength_preview = 1f, route,
        injection_count = 0, oil_paint = _game.Paint.PaintEnabled, chart_lamp = Point(ChartPoint(Lamp)),
        width = Root.Size.X, height = Root.Size.Y, render_scale = Root.Scaling3DScale, msaa = Root.Msaa3D.ToString(),
        gpu = RenderingServer.GetVideoAdapterName(), driver = RenderingServer.GetCurrentRenderingDriverName().ToString(),
        cpu = OS.GetProcessorName(), godot = Engine.GetVersionInfo()["string"].AsString()
    });

    private void SetView(OceanHillView view)
    {
        if (Sea.HillConfig.ViewMode == view) return;
        var config = (OceanHillConfig)Sea.HillConfig.Duplicate();
        config.ViewMode = view;
        Sea.ApplyHillConfig(config);
    }

    private async Task SettleAt(Vector2 chart, Vector2 forward)
    {
        Boat.Freeze = false;
        Vector3 local = Voyage.LocalPosition(new(chart.X, 0, chart.Y));
        float yaw = Mathf.Atan2(-forward.X, -forward.Y);
        Boat.Tie(local with { Y = Sea.SampleVoyageHeight(Xz(local)) }, yaw);
        _game.Player.TakeHelm(Boat.Seat, yaw, Mathf.DegToRad(1));
        Eye.MakeCurrent();
        _game.Station.GetNode<CoastalSubmersion>("Submersion").CameraRelocated(Eye);
        await Frames(120);
        Require(_game.Player.Piloting && Root.GetCamera3D() == Eye, "Lost the production helm camera.");
        Require(Xz(ChartPoint(Boat.GlobalPosition)).DistanceTo(chart) < 0.12f, "The chart-locked hull changed station.");
        Boat.Freeze = true;
        await Frames(3);
    }

    private async Task CloseGame()
    {
        Input.ActionRelease(Throttle);
        RenderingServer.ViewportSetMeasureRenderTime(Root.GetViewportRid(), false);
        _game.QueueFree();
        await ToSignal(_game, Node.SignalName.TreeExited);
        await Draw();
        RenderingServer.ForceSync();
    }

    private async Task Frames(int n)
    {
        for (int i = 0; i < n; i++) await Draw();
    }

    private async Task Draw() => await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    private Vector3 ChartPoint(Vector3 local) => local + new Vector3(Voyage.Origin.X, 0f, Voyage.Origin.Y);
    private Vector2 Local(Vector2 chart) => chart - Voyage.Origin;
    private static Vector2 Xz(Vector3 p) => new(p.X, p.Z);
    private static float[] Point(Vector3 p) => [p.X, p.Y, p.Z];
    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private void Write(string name, object data)
    {
        using var stream = new FileStream(Path.Combine(_output, name + ".json"), FileMode.CreateNew);
        JsonSerializer.Serialize(stream, data, new JsonSerializerOptions { WriteIndented = true });
    }

    private void Picture(string name)
    {
        using var image = SdrReferenceCapture.Read(Root);
        Require(image.GetSize() == Root.Size && image.SavePng(Path.Combine(_output, name + ".png")) == Error.Ok,
            $"Could not save native color {name}.");
    }
}
