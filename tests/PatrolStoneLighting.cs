using Godot;
using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

public partial class PatrolStoneLighting : AsyncSceneTest
{
    private readonly record struct View(string Name, Vector3 Eye, Vector3 Target);
    private static readonly View[] Views =
    [
        new("tower", new(1.6f, 23.4f, 8.4f), new(0, 28.2f, 0)),
        new("stairs", new(-3.9f, 18.85f, 14), new(0.5f, 21.05f, 10.2f)),
        new("cliff", new(-9.4f, 7.2f, 22.05f), new(-0.5f, 13.8f, 13)),
    ];
    private const string Output = "res://.godot/patrol-stone-light";
    private const float Hour = 14.5f;
    private const int WarmupFrames = 120;
    private const int Samples = 600;
    private Main _game;
    private View _view;
    private bool _reference;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new NotSupportedException("Stone lighting requires the Forward+ renderer.");
        var reference = OS.GetCmdlineUserArgs().SingleOrDefault(arg => arg.StartsWith("--reference-pack=", StringComparison.Ordinal));
        _reference = reference != null;
        if (reference != null && !ProjectSettings.LoadResourcePack(reference["--reference-pack=".Length..]))
            throw new ArgumentException($"Cannot mount {reference}.");
        LoadPatrol();
        ConfigureViewport();
        await NextDraw();
        using (var buffer = Root.GetTexture().GetImage())
            if (buffer.GetSize() != Root.ContentScaleSize || Root.Scaling3DScale != 1.0f)
                throw new InvalidOperationException($"Native 1080p required, got {buffer.GetSize()} at {Root.Scaling3DScale}.");
        bool measure = OS.GetCmdlineUserArgs().Contains("--benchmark");
        RenderingServer.ViewportSetMeasureRenderTime(Root.GetViewportRid(), measure);
        if (!measure && DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(Output)) != Error.Ok)
            throw new InvalidOperationException($"Cannot create {Output}.");
        foreach (var view in Views) await Visit(view, measure);
        Root.FocusEntered -= HoldLens;
        Root.FocusExited -= HoldLens;
        await ReleasePatrol();
        Quit();
    }

    private void ConfigureViewport()
    {
        Root.HdrOutputRequested = false;
        var size = new Vector2I(1920, 1080);
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Viewport;
        Root.ContentScaleAspect = Window.ContentScaleAspectEnum.Keep;
        Root.ContentScaleSize = size;
        Root.Size = size;
        Root.Scaling3DScale = 1.0f;
    }

    private void LoadPatrol()
    {
        GD.Seed(5281);
        _game = GD.Load<PackedScene>("res://game/main.tscn").Instantiate<Main>();
        var station = _game.GetNode<WatchStation>("WatchStation");
        station.InitialProcess = null;
        station.InitialPreset = WeatherPreset.SeaBreeze;
        Root.AddChild(_game);
        _game.Player.ProcessMode = Node.ProcessModeEnum.Disabled;
        _game.Display.Hide();
        _view = Views[0];
        Root.FocusEntered += HoldLens;
        Root.FocusExited += HoldLens;
        HoldLens();
    }

    private void HoldLens()
    {
        // Main restores the walking pose on focus changes, even with player physics disabled.
        _game.Player.SetControlled(false);
        Input.MouseMode = Input.MouseModeEnum.Visible;
        _game.Player.Lens.LookAtFromPosition(_view.Eye, _view.Target);
    }

    private async Task ReleasePatrol()
    {
        foreach (AudioStreamPlayer3D voice in _game.FindChildren("*", "AudioStreamPlayer3D", true, false)) voice.Stop();
        foreach (AudioStreamPlayer voice in _game.FindChildren("*", "AudioStreamPlayer", true, false)) voice.Stop();
        _game.QueueFree();
        ulong deadline = Time.GetTicksMsec() + 600;
        while (Time.GetTicksMsec() < deadline) await ToSignal(this, SceneTree.SignalName.ProcessFrame);
        // Drain managed Godot wrappers before the renderer shuts down.
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }

    private async Task Visit(View view, bool measure)
    {
        var clock = _game.Station.Clock;
        if (clock.SetHour(Hour) != Error.Ok || clock.SetRateMultiplier(measure ? 1 : 0) != Error.Ok)
            throw new InvalidOperationException("Could not stage island time.");
        var eye = _game.Player.Lens;
        _view = view;
        HoldLens();
        var pose = eye.GlobalTransform;
        for (int i = 0; i < WarmupFrames; i++) await NextDraw();
        if (measure) await Measure(view.Name);
        else Capture(view.Name);
        if (eye != Root.GetCamera3D() || !eye.GlobalTransform.IsEqualApprox(pose))
            throw new InvalidOperationException($"Player lens moved during {view.Name}.");
    }

    private void Capture(string name)
    {
        using var image = SdrReferenceCapture.Read(Root);
        if (image.SavePng($"{Output}/{name}.png") != Error.Ok)
            throw new InvalidOperationException($"Cannot save {name}.");
        if (name != "tower") return;
        // Adjacent limewash patches straddle the top of the cliff volume and avoid the iron bands.
        float upper = PatchLuma(image, 947, 200), lower = PatchLuma(image, 947, 248);
        GD.Print($"Tower sky-fill boundary: {upper:F3} / {lower:F3} SDR.");
        if (!_reference && Mathf.Abs(upper - lower) > 0.10f)
            throw new InvalidOperationException("The cliff probe left a visible band across the tower.");
    }

    private static float PatchLuma(Image image, int x, int y)
    {
        float sum = 0f;
        for (int dy = -2; dy <= 2; dy++)
        for (int dx = -5; dx <= 5; dx++)
            sum += image.GetPixel(x + dx, y + dy).Luminance;
        return sum / 55f;
    }

    private async Task Measure(string name)
    {
        var wall = new double[Samples];
        var gpu = new double[Samples];
        var viewport = Root.GetViewportRid();
        long previous = Stopwatch.GetTimestamp();
        for (int i = 0; i < Samples; i++)
        {
            await NextDraw();
            long now = Stopwatch.GetTimestamp();
            wall[i] = Stopwatch.GetElapsedTime(previous, now).TotalMilliseconds;
            gpu[i] = RenderingServer.ViewportGetMeasuredRenderTimeGpu(viewport);
            previous = now;
        }
        Array.Sort(wall);
        Array.Sort(gpu);
        int p95 = (int)Math.Ceiling(Samples * 0.95) - 1;
        GD.Print($"{name} n={Samples} mean_fps={1000 / wall.Average():F1} frame_p95_ms={wall[p95]:F2} main_gpu_p95_ms={gpu[p95]:F2}");
    }

    private SignalAwaiter NextDraw() => ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
}
