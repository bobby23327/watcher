using Godot;
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

public partial class ReferenceSeaReplay : AsyncSceneTest
{
    private const int Seed = 40352, WarmupFrames = 180, PhaseStride = 24;
    private const float ReferenceTime = 31.375f, Step = 1f / 60f;
    private static readonly Vector2 Chart = new(12f, 820f);
    private static readonly Vector2 WindBearing = new Vector2(0.81f, -0.586f).Normalized();
    private static readonly (string Name, float Height, float Pitch)[] Views =
        [("near", 5f, 26f), ("transition", 19f, 24f), ("deep", 26f, 15f)];
    private readonly Camera3D _eye = new() { Fov = 57f, Far = 4000f };
    private readonly Node3D _station = new();
    private readonly DirectionalLight3D _sun = new() { RotationDegrees = new(-35f, 128f, 0f) };
    private Ocean _sea;
    private ShaderMaterial _water;
    private string _output;

    protected override async Task RunTest()
    {
        var args = OS.GetCmdlineUserArgs();
        if (args.Length > 0 && args[0] == "glint")
        {
            await ReplayCalmGlint(args);
            Quit();
            return;
        }
        if (args.Length is < 4 or > 5 || args[0] is not ("capture" or "timing" or "motion") || args[2] is not ("2" or "4"))
            throw new ArgumentException("Use -- capture|timing|motion breeze|squall|no-wind|dead-calm 2|4 OUTPUT_DIRECTORY [--ink-pair|--ink-on|--ink-off].");
        var (blend, speed) = Weather(args[1]);
        VerifyClock(args[0]);
        _output = Directory.CreateDirectory(ProjectSettings.GlobalizePath(args[3])).FullName;
        PrepareSea(blend, speed);
        ConfigureInkComparison(args);
        await Advance(WarmupFrames);
        var bands = ReferenceSeaAtlas.CountBands(_water.GetShaderParameter("fft_sea_field").As<Texture2D>());
        Require(bands == int.Parse(args[2]), $"Expected {args[2]} live FFT bands, got {bands}.");
        Write("conditions", new { mode = args[0], weather = args[1], bands, seed = Seed, wind_mps = speed, tide_m = _sea.TideLevel,
            wave_seconds = _sea.VoyageWaveSeconds, start_wave_seconds = ReferenceTime, step = Step, warmup_frames = WarmupFrames,
            chart_x = Chart.X, chart_z = Chart.Y, initial_eye = _eye.GetCameraTransform().ToString(),
            size = Root.GetTexture().GetSize().ToString(), scale = Root.Scaling3DScale, msaa = Root.Msaa3D.ToString(),
            renderer = RenderingServer.GetCurrentRenderingMethod().ToString(), driver = RenderingServer.GetCurrentRenderingDriverName().ToString(),
            gpu = RenderingServer.GetVideoAdapterName(), cpu = OS.GetProcessorName(), godot = Engine.GetVersionInfo()["string"].AsString() });
        await (args[0] switch { "timing" => MeasureTime(), "motion" => RecordMotion(), _ => Capture() });
        _station.QueueFree();
        await ToSignal(_station, Node.SignalName.TreeExited);
        Quit();
    }

    private static (Vector2 Blend, float Speed) Weather(string name) => name switch
    {
        "breeze" => (Vector2.Zero, AirConditions.FairSpeed),
        "squall" => (Vector2.Right, AirConditions.GaleSpeed),
        "no-wind" => (Vector2.Zero, 0f),
        "dead-calm" => (Vector2.Down, 0f),
        _ => throw new ArgumentException($"Unknown sea state {name}."),
    };

    private static void VerifyClock(string mode)
    {
        var engine = System.Environment.GetCommandLineArgs().TakeWhile(a => a != "--").ToArray();
        int index = Array.IndexOf(engine, "--fixed-fps");
        bool fixedClock = index >= 0 || engine.Any(a => a.StartsWith("--fixed-fps=", StringComparison.Ordinal));
        if (mode == "timing" ? fixedClock : index < 0 || index + 1 >= engine.Length || engine[index + 1] != "60")
            throw new ArgumentException("Use --fixed-fps 60 for capture and the real clock for timing.");
        Require(RenderingServer.GetRenderingDevice() != null && RenderingServer.GetCurrentRenderingMethod() == "forward_plus",
            "This replay requires Forward+ with a physical render device.");
    }

    private void PrepareSea(Vector2 blend, float speed, Action<Ocean> configure = null)
    {
        GD.Seed(Seed);
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.Scaling3DScale = 1f;
        Root.HdrOutputRequested = false;
        Root.Msaa3D = Viewport.Msaa.Msaa2X;
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled, Root.GetWindowId());
        Engine.MaxFps = 0;
        _sea = GD.Load<PackedScene>("res://world/weather/ocean.tscn").Instantiate<Ocean>();
        configure?.Invoke(_sea);
        _station.AddChild(_sea);
        Root.AddChild(_station);
        _station.AddChild(_eye);
        Pose(Views[0]);
        _eye.MakeCurrent();
        _sea.SetProcess(false);
        _sea.EnableVoyage();
        _sea.SetSheltered(true);
        Illuminate();
        _sea.SetTideLevel(0f);
        _sea.SetSeaState(blend);
        _sea.SetAirVelocity(WindBearing * speed);
        _sea._Process(120);
        _sea.RestoreVoyageWaveTime(ReferenceTime);
        _sea._Process(0);
        _water = (ShaderMaterial)_sea.MaterialOverride;
    }

    private void Illuminate()
    {
        _eye.Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new(0.46f, 0.57f, 0.65f), AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = new(0.74f, 0.81f, 0.88f), AmbientLightEnergy = 0.72f };
        _station.AddChild(_sun);
        _sea.UpdateScattering(_sun, _eye.Environment);
    }

    private void Pose((string Name, float Height, float Pitch) view)
    {
        _eye.Position = new(Chart.X, view.Height, Chart.Y);
        _eye.RotationDegrees = new(-view.Pitch, 180f, 0f);
        _eye.ResetPhysicsInterpolation();
    }

    private async Task Advance(int frames)
    {
        for (int i = 0; i < frames; i++) { _sea._Process(Step); await Draw(); }
    }

    private async Task Draw() => await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    private void Write(string name, object value) => File.WriteAllText(Path.Combine(_output, name + ".json"),
        JsonSerializer.Serialize(value, new JsonSerializerOptions { WriteIndented = true }));
    private static void Require(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
    }
}
