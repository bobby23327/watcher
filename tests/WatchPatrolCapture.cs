using Godot;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class WatchPatrolCapture : WatchStartupTest
{
    private const float CaptureHour = 14.5f, ReviewFov = 74f, TideHeight = 0f;
    private const int WarmupFrames = 24;
    private const string NeedlePath = "Instruments/CalibrationNeedle";
    private static readonly TimeSpan LandmarkTimeout = TimeSpan.FromSeconds(90);
    private Camera3D _camera;
    private string _output;
    private readonly record struct View(string Name, Vector3 Eye, Vector3 Target);
    private static readonly View[] CoastalViews =
    [
        new("sea", new(24, 6, 211), new(-23, 42, -8)),
        new("harbour", new(-42, 3.12f, 52), new(-34, 47, 1)),
        new("coast-oblique", new(85, 47, 110), new(-24, 40, -6)),
    ];

    protected override async Task RunTest()
    {
        var args = OS.GetCmdlineUserArgs();
        Require(args.Length == 1 && args[0] is "before" or "after", "Specify the comparison revision, before or after.");
        Require(RenderingServer.GetRenderingDevice() != null, "Production capture requires Forward+.");
        _output = ProjectSettings.GlobalizePath($"res://.godot/watch-window/{args[0]}");
        Directory.CreateDirectory(_output);
        ConfigureViewport();
        await OpenFromStartup();
        try
        {
            PrepareCamera();
            foreach (var view in CoastalViews) await Capture(view);
            await WaitForLandmarks(args[0] == "after");
            await CaptureLandmarks();
            if (args[0] == "after") await CaptureBridge();
            GD.Print($"Production F5 capture {Game.SceneFilePath}: {_output}");
        }
        finally { await ClosePatrol(); }
        Quit();
    }

    private async Task WaitForLandmarks(bool captureBridge)
    {
        if (Station.Beacon == null)
            Require(Station.RequestFacility(WindowStationRegions.SummitPath), "Cannot request the summit for capture.");
        if (captureBridge && !Station.HasNode(NeedlePath))
            Require(Station.RequestFacility(WindowStationRegions.InstrumentsPath), "Cannot request the instruments for capture.");

        var wait = Stopwatch.StartNew();
        while (Station.Beacon == null || (captureBridge && !Station.HasNode(NeedlePath)))
        {
            if (wait.Elapsed >= LandmarkTimeout) throw new TimeoutException("The requested landmark regions did not stream for capture.");
            await ToSignal(this, SignalName.ProcessFrame);
        }
    }

    private async Task CaptureLandmarks()
    {
        const float eyeHeight = 1.62f;
        var dock = Game.Voyage.Chart.HomeBerth.Land + Vector3.Up * eyeHeight;
        var lamp = Station.RequireFixture<LighthouseBeacon>("lighthouse_beacon").GlobalPosition;
        var approachFocus = dock.Lerp(lamp, 0.55f);
        approachFocus.Y -= (lamp.Y - dock.Y) * 0.18f;
        await Capture(new("landing", dock, approachFocus));
        var gallery = Station.RequireFixture("lighthouse_gallery");
        var eye = gallery.ToGlobal(new(0, eyeHeight, 0));
        await Capture(new("gallery", eye, eye + new Vector3(-14, -4, 60)));
        await Capture(new("lantern", eye, lamp));
    }

    private async Task CaptureBridge()
    {
        var island = Station.Coast.Island;
        var crossing = island.GetNode<Marker3D>("StationStructures/BridgeCenter");
        var eye = crossing.GlobalPosition + Vector3.Up * 1.62f;
        var lamp = Station.RequireFixture<LighthouseBeacon>("lighthouse_beacon").GlobalPosition;
        await Capture(new("bridge-tower", eye, eye.Lerp(lamp, 0.6f) - Vector3.Up * 13f));
        var needle = Station.GetNode<Node3D>(NeedlePath);
        await Capture(new("bridge-needle", eye, needle.GlobalPosition + Vector3.Up * 7f));
        _camera.Fov = 64f;
        await Capture(new("cliff-oblique", new(-101, 14, 116), new(-42, 50, -1)));
    }

    private void ConfigureViewport()
    {
        Root.HdrOutputRequested = false;
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Viewport;
        Root.ContentScaleAspect = Window.ContentScaleAspectEnum.Keep;
        Root.ContentScaleSize = new Vector2I(1280, 720);
        Root.Size = Root.ContentScaleSize;
        Root.Scaling3DScale = 1f;
        GD.Seed(56281);
    }

    private void PrepareCamera()
    {
        Game.Voyage.SetPlayerActive(false);
        foreach (var layer in Game.FindChildren("*", "CanvasLayer", true, false).OfType<CanvasLayer>()) layer.Hide();
        Require(Station.SetWeatherPreset(WeatherPreset.SeaBreeze) == Error.Ok, "Cannot select the shared sea-breeze preset.");
        Require(Station.Clock.SetRateMultiplier(0) == Error.Ok && Station.Clock.SetHour(CaptureHour) == Error.Ok,
            "Cannot stage afternoon light.");
        Station.Ocean.Sea.SetTideLevel(TideHeight);
        _camera = (Camera3D)Player.Lens.Duplicate();
        Game.AddChild(_camera);
        _camera.Fov = ReviewFov;
        _camera.MakeCurrent();
    }

    private async Task Capture(View view)
    {
        _camera.LookAtFromPosition(view.Eye, view.Target);
        _camera.ResetPhysicsInterpolation();
        var transform = _camera.GlobalTransform;
        for (int frame = 0; frame < WarmupFrames; frame++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        Require(Root.GetCamera3D() == _camera && _camera.GlobalTransform.IsEqualApprox(transform),
            $"The camera moved during {view.Name}.");
        using var image = SdrReferenceCapture.Read(Root);
        var path = Path.Combine(_output, view.Name + ".png");
        Require(image.SavePng(path) == Error.Ok, $"Unable to write {path}.");
        GD.Print($"{view.Name}: {image.GetWidth()}x{image.GetHeight()} | eye {view.Eye} | target {view.Target}");
    }
}
