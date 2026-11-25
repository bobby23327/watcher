using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class WindRibbonRender : AsyncSceneTest
{
    private const int WarmupFrames = 150;
    private const int SampleFrames = 180;
    private static readonly Vector2I CaptureSize = new(960, 540);

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new NotSupportedException("Wind ribbon rendering requires Forward+.");

        var arguments = OS.GetCmdlineUserArgs();
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.Size = CaptureSize;
        RenderingServer.ViewportSetMeasureRenderTime(Root.GetViewportRid(), true);
        if (arguments.Contains("--coast"))
            await CaptureCoast(arguments);
        else if (arguments.Contains("--station"))
            await CaptureStation(arguments);
        else
            await MeasureRibbons(arguments);
        Quit();
    }

    private async Task MeasureRibbons(string[] arguments)
    {
        var stage = new Node3D();
        Root.AddChild(stage);
        var wind = GD.Load<PackedScene>("res://world/weather/wind/wind_effects.tscn").Instantiate<WindEffects>();
        stage.AddChild(wind);
        var tower = new Marker3D();
        stage.AddChild(tower);
        AddCamera(stage, new Vector3(0, 9, 26), new Vector3(0, 10, 0));
        stage.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-50, -25, 0) });
        wind.BindIsland(tower, tower, tower);
        using var heights = Image.CreateEmpty(WindObstacleSurvey.TestGridSide, WindObstacleSurvey.TestGridSide,
            false, Image.Format.Rh);
        heights.Fill(Colors.Black);
        wind.BindObstacleMap(heights, Transform3D.Identity, WindObstacleSurvey.TestCellMeters);
        ConfigureSeeds(wind);
        await Observe(wind, 0);
        Capture(arguments, "calm");
        await Observe(wind, 4);
        Capture(arguments, "breeze");
        await Observe(wind, 18);
        Capture(arguments, "gale");
        await Observe(wind, 40);
        await Observe(wind, 0);
    }

    private async Task CaptureStation(string[] arguments)
    {
        var station = GD.Load<PackedScene>("res://world/watch_station.tscn").Instantiate<WatchStation>();
        AddCamera(Root, new Vector3(-23, 30, 25), new Vector3(0, 28, 0));
        Root.AddChild(station);
        var wind = station.Ocean.Wind;
        ConfigureSeeds(wind);
        station.Clock.SetHour(15.5);
        foreach (float speed in new[] { 4f, 18f })
        {
            station.Ocean.SetConditions(new AirConditions(270, speed, 0));
            wind.GetNode<Node3D>("GrassAndFeathers").Hide();
            await Frames(WarmupFrames);
            Capture(arguments, speed < 10 ? "station-breeze" : "station-gale");
        }
    }

    private async Task CaptureCoast(string[] arguments)
    {
        var station = GD.Load<PackedScene>("res://world/watch_station.tscn").Instantiate<WatchStation>();
        AddCamera(Root, new Vector3(-44, 7.2f, 12), new Vector3(-30, 6.8f, -2));
        Root.AddChild(station);
        var weather = station.Ocean;
        ConfigureSeeds(weather.Wind);
        station.Clock.SetHour(12.0);
        weather.SetWeather(WatchStation.SeaState.Squall);
        weather.SetConditions(new AirConditions(270, 24, 0));
        await Frames(2 * WarmupFrames);
        for (int i = 0; i < 4; i++)
        {
            Capture(arguments, $"cliff-{i + 1}");
            await Frames(12);
        }
        station.QueueFree();
        await Frames(2);
    }

    private static void AddCamera(Node parent, Vector3 position, Vector3 target)
    {
        var camera = new Camera3D { Current = true };
        parent.AddChild(camera);
        camera.LookAtFromPosition(position, target, Vector3.Up);
    }

    private static void ConfigureSeeds(WindEffects wind)
    {
        foreach (var ribbon in wind.GetChildren().OfType<GpuParticles3D>())
        {
            ribbon.UseFixedSeed = true;
            ribbon.Seed = 33491;
        }
    }

    private async Task Observe(WindEffects wind, float speed)
    {
        wind.SetWind(Vector2.Right * speed);
        wind.GetNode<Node3D>("GrassAndFeathers").Hide();
        var times = new double[SampleFrames];
        var viewport = Root.GetViewportRid();
        for (int frame = 0; frame < WarmupFrames + times.Length; frame++)
        {
            wind.SetMotionTime(frame / 60f);
            await DrawFrame();
            if (frame >= WarmupFrames)
                times[frame - WarmupFrames] = RenderingServer.ViewportGetMeasuredRenderTimeGpu(viewport);
        }
        Array.Sort(times);
        if (times[0] <= 0) throw new InvalidOperationException("Missing wind test GPU timestamps.");
        int p95 = (int)Math.Ceiling(times.Length * 0.95) - 1;
        GD.Print($"Wind {speed:g} m/s ({times.Length} frames): viewport GPU median {times[times.Length / 2]:F3} ms, P95 {times[p95]:F3} ms.");
    }

    private void Capture(string[] arguments, string name)
    {
        string destination = arguments.FirstOrDefault(argument => argument.StartsWith("--output=", StringComparison.Ordinal));
        if (destination == null) return;
        using var image = Root.GetTexture().GetImage();
        string path = $"{destination["--output=".Length..]}-{name}.png";
        if (image.SavePng(path) != Error.Ok) throw new InvalidOperationException($"Cannot save {path}.");
        GD.Print($"Saved {path}.");
    }

    private async Task Frames(int count)
    {
        for (int i = 0; i < count; i++) await DrawFrame();
    }

    private async Task DrawFrame() => await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
}
