using Godot;
using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;

public partial class OffshoreFoamReplay : AsyncSceneTest
{
    private const float Step = 1f / 60f;
    private const int WarmupFrames = 180;
    private const float ReferenceTime = 31.375f;
    private static readonly Vector2 Probe = new(12f, 820f);
    private static readonly Vector2 Wind = new Vector2(0.81f, -0.586f).Normalized();
    private static readonly StringName DomainUniform = "offshore_foam_domain";
    private static readonly StringName HistoryUniform = "offshore_foam_history";
    private static readonly StringName DensityUniform = "offshore_foam_reference_mix";
    private readonly Node3D _station = new();
    private readonly Camera3D _eye = new() { Fov = 57f, Far = 4000f };
    private Ocean _sea;
    private ShaderMaterial _water;
    private bool _storm;
    private string _output;
    private Vector2 _origin;

    protected override async Task RunTest()
    {
        var args = OS.GetCmdlineUserArgs();
        if (args.Length != 3 || args[0] is not ("timing" or "timing-baseline" or "timing-contact" or "material-timing" or "contact" or "capture" or "patches" or "shelf" or "lifecycle" or "hills" or "whitecap-freeze" or "whitecap-motion" or "whitecap-timing")
                || args[1] is not ("breeze" or "squall"))
            throw new ArgumentException("Use -- timing|timing-baseline|timing-contact|material-timing|contact|capture|patches|shelf|lifecycle|hills|whitecap-freeze|whitecap-motion|whitecap-timing breeze|squall OUTPUT_DIRECTORY.");
        bool timing = args[0] is "timing" or "timing-baseline" or "timing-contact" or "material-timing" or "whitecap-timing";
        bool withBuoy = args[0] is "contact" or "timing-contact";
        CheckClock(timing);
        _output = Directory.CreateDirectory(ProjectSettings.GlobalizePath(args[2])).FullName;
        _storm = args[1] == "squall";
        SetUpScene();
        if (args[0].StartsWith("whitecap-", StringComparison.Ordinal)) SetWhitecapPose();
        if (withBuoy) PlaceWarningBuoy();
        await Advance(WarmupFrames);
        WriteJson("conditions", Conditions(args[0]));
        if (withBuoy) CheckBuoyFilm();
        if (args[0] == "whitecap-timing") await MeasureWhitecaps();
        else if (args[0] == "material-timing") await MeasureMaterial();
        else if (timing) await Measure(args[0] == "timing-baseline", withBuoy);
        else if (args[0] == "capture") await Capture();
        else if (args[0] == "patches") await CapturePatches();
        else if (args[0] == "shelf") await CheckShelfFade();
        else if (args[0] == "lifecycle") await CheckLifecycle();
        else if (args[0] == "hills") await CheckHillFoam();
        else if (args[0] == "whitecap-freeze") await CaptureWhitecapFreeze();
        else if (args[0] == "whitecap-motion") await CaptureWhitecapMotion();
        _station.QueueFree();
        await ToSignal(_station, Node.SignalName.TreeExited);
        Quit();
    }

    private static void CheckClock(bool timing)
    {
        var args = System.Environment.GetCommandLineArgs().TakeWhile(arg => arg != "--").ToArray();
        int index = Array.IndexOf(args, "--fixed-fps");
        if (timing ? index >= 0 : index < 0 || args[index + 1] != "60")
            throw new ArgumentException("Screenshots and lifecycle checks use --fixed-fps 60. GPU profiling uses an uncapped real clock.");
        Require(RenderingServer.GetCurrentRenderingMethod() == "forward_plus" && RenderingServer.GetRenderingDevice() != null,
            "The offshore foam replay requires Forward+ and a real GPU.");
    }

    private void SetUpScene()
    {
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.Scaling3DScale = 1f;
        Root.HdrOutputRequested = false;
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled, Root.GetWindowId());
        Engine.MaxFps = 0;
        GD.Seed(40352);
        _eye.Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new(0.46f, 0.57f, 0.65f), AmbientLightSource = Godot.Environment.AmbientSource.Color,
            AmbientLightColor = new(0.74f, 0.81f, 0.88f), AmbientLightEnergy = 0.72f };
        var sun = new DirectionalLight3D { RotationDegrees = new(-35f, 128f, 0f) };
        _station.AddChild(sun);
        _sea = GD.Load<PackedScene>("res://world/weather/ocean.tscn").Instantiate<Ocean>();
        _station.AddChild(_sea);
        Root.AddChild(_station);
        Root.AddChild(_eye);
        Pose(Probe, 5f, 19f);
        _eye.MakeCurrent();
        _sea.SetProcess(false);
        _sea.EnableVoyage();
        _sea.SetSheltered(true); // Isolate water colour and roughness from independent airborne droplets.
        _sea.UpdateScattering(sun, _eye.Environment);
        SetSeaState();
        _water = (ShaderMaterial)_sea.MaterialOverride;
    }

    private void SetSeaState()
    {
        _sea.SetTideLevel(0f);
        _sea.SetSeaState(_storm ? Vector2.Right : Vector2.Zero);
        _sea.SetAirVelocity(Wind * (_storm ? AirConditions.GaleSpeed : AirConditions.FairSpeed));
        _sea._Process(120d);
        _sea.RestoreVoyageWaveTime(ReferenceTime);
        _sea._Process(0);
    }

    private void Pose(Vector2 chart, float height, float pitch, float yaw = 180f)
    {
        var point = chart - _origin;
        _eye.Position = new(point.X, height, point.Y);
        _eye.RotationDegrees = new(-pitch, yaw, 0f);
        _eye.ResetPhysicsInterpolation();
    }

    private async Task Advance(int frames)
    {
        for (int i = 0; i < frames; i++)
        {
            _sea._Process(Step);
            await Draw();
        }
    }

    private async Task Draw() => await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);

    private void WriteJson(string name, object data) =>
        File.WriteAllText(Path.Combine(_output, name + ".json"), JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true }));

    private object Conditions(string mode) => new
    {
        mode, seed = 40352, sea = _storm ? "squall" : "breeze", chart_point = new[] { Probe.X, Probe.Y },
        wind_m_s = _storm ? AirConditions.GaleSpeed : AirConditions.FairSpeed, warmup_frames = WarmupFrames,
        step_seconds = Step, wave_clock = _sea.VoyageWaveSeconds, adaptation_seconds = 120,
        size = Root.GetTexture().GetSize().ToString(), scale = Root.Scaling3DScale, msaa = Root.Msaa3D.ToString(),
        camera = _eye.GetCameraTransform().ToString(), engine = Engine.GetVersionInfo()["string"].AsString(),
        gpu = RenderingServer.GetVideoAdapterName(), renderer = RenderingServer.GetCurrentRenderingMethod().ToString(),
        driver = RenderingServer.GetCurrentRenderingDriverName().ToString(), api = RenderingServer.GetVideoAdapterApiVersion(),
        build = OS.IsDebugBuild() ? "debug" : "release",
    };

    private static void Require(bool valid, string message)
    {
        if (!valid) throw new InvalidOperationException(message);
    }
}
