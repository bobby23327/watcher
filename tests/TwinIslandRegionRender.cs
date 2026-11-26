using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class TwinIslandRegionRender : AsyncSceneTest
{
    private const string Output = "res://.godot/twin-island-review";
    private const float ReviewHour = 14.5f, EyeHeight = 1.62f;
    private const float LowWater = -0.9f, HighWater = 0.9f;
    private const int WarmupFrames = 24;
    private Main _game;
    private WatchStation Station => _game.Station;
    private Camera3D _lens;
    private readonly record struct View(string Name, Vector3 Eye, Vector3 Target);

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new NotSupportedException("Twin-island review requires Forward+.");
        ConfigureViewport();
        LoadPatrol();
        var result = DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(Output));
        if (result != Error.Ok) throw new InvalidOperationException($"Cannot create {Output}: {result}.");
        await Capture(new("sea-approach", new(20, 8.5f, 93), new(-23, 11, 20)));
        await Capture(new("island-overview", new(35, 75, 57), new(-25, 9, 16)));
        await CheckBridge();
        await Capture(new("satellite-fork", new(-36.1f, 16.65f, 30.1f), new(-37.55f, 15.05f, 33.4f)));
        foreach (var site in IslandRegionsTest.Sites)
            await Capture(FromApproach(Station.GetNode<DeviceSite>(site.Path)));
        await CaptureTidePair();
        GD.Print($"Twin-island images: {ProjectSettings.GlobalizePath(Output)}");
        _lens.QueueFree();
        _game.QueueFree();
        await ToSignal(this, SignalName.ProcessFrame);
        Quit();
    }

    private void ConfigureViewport()
    {
        Root.HdrOutputRequested = false;
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Viewport;
        Root.ContentScaleAspect = Window.ContentScaleAspectEnum.Keep;
        Root.ContentScaleSize = new Vector2I(1280, 720);
        Root.Size = Root.ContentScaleSize;
        Root.Scaling3DScale = 1f;
    }

    private void LoadPatrol()
    {
        GD.Seed(56281);
        _game = GD.Load<PackedScene>("res://game/main.tscn").Instantiate<Main>();
        _game.SuspendOnFocusLoss = false;
        _game.VoyageSavePath = $"user://island-region-review-{Guid.NewGuid():N}.json";
        var station = _game.GetNode<WatchStation>("WatchStation");
        station.InitialProcess = null;
        station.InitialPreset = WeatherPreset.SeaBreeze;
        Root.AddChild(_game);
        _game.Voyage.SetPlayerActive(false);
        _game.Player.SetControlled(false);
        foreach (var layer in _game.FindChildren("*", "CanvasLayer", true, false).OfType<CanvasLayer>())
            layer.Hide();
        Input.MouseMode = Input.MouseModeEnum.Visible;
        _lens = (Camera3D)_game.Player.Lens.Duplicate();
        Root.AddChild(_lens);
        _lens.MakeCurrent();
        if (Station.Clock.SetHour(ReviewHour) != Error.Ok || Station.Clock.SetRateMultiplier(0) != Error.Ok)
            throw new InvalidOperationException("Could not stage afternoon light for review.");
        Station.Ocean.Sea.SetTideLevel(LowWater);
    }

    private async Task CheckBridge()
    {
        var bridge = Station.RequireFixture<CoastalRopeBridge>("coastal_rope_bridge");
        var eye = bridge.SampleDeckPosition(0.48f) + Vector3.Up * EyeHeight;
        var main = bridge.SampleDeckPosition(0f);
        var outer = bridge.SampleDeckPosition(1f);
        await Capture(new("bridge-main", eye, main + Vector3.Up * 4.5f));
        await Capture(new("bridge-outer", eye, outer + Vector3.Up * 4.5f));
    }

    private static View FromApproach(DeviceSite site)
    {
        float offset = site.Name == "BridgeOverhang" ? 4.1f : site.Footprint.Y / 2 + DeviceSite.OperationClearance * 0.6f;
        var eye = site.ToGlobal(new(0f, EyeHeight, -offset));
        float focusHeight = site.Name == "BridgeOverhang" ? 2.1f : 0.70f;
        var focus = site.ToGlobal(new(0, focusHeight, site.Footprint.Y / 4));
        return new(site.Name, eye, focus);
    }

    private async Task CaptureTidePair()
    {
        var satellite = Station.GetNode<Node3D>("BasaltIsland/Satellite");
        var reef = satellite.GetNode<DeviceSite>("DeviceSites/LowTideReef");
        var lowest = IslandRegions.SatelliteTide.OrderBy(point => point.Y).Take(2).ToArray();
        var middle = satellite.ToGlobal((lowest[0] + lowest[1]) / 2);
        var view = new View("tide-low", reef.GlobalPosition + Vector3.Up * EyeHeight, middle);
        await Capture(view);
        Station.Ocean.Sea.SetTideLevel(HighWater);
        await Capture(view with { Name = "tide-high" });
    }

    private async Task Capture(View view)
    {
        _lens.LookAtFromPosition(view.Eye, view.Target);
        _lens.MakeCurrent();
        var pose = _lens.GlobalTransform;
        for (int frame = 0; frame < WarmupFrames; frame++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        if (Root.GetCamera3D() != _lens || !_lens.GlobalTransform.IsEqualApprox(pose))
            throw new InvalidOperationException($"The patrol camera moved during {view.Name}.");
        using var image = SdrReferenceCapture.Read(Root);
        var result = image.SavePng($"{Output}/{view.Name}.png");
        if (result != Error.Ok) throw new InvalidOperationException($"Cannot capture {view.Name}: {result}.");
    }
}
