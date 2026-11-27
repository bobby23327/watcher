using Godot;
using System;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;

public partial class TwinCoastReference : AsyncSceneTest
{
    private const string Evidence = "res://.godot/twin-coast-reference";
    private const string CurrentStation = "watch_station", HistoricStation = "legacy_watch";
    private const int SettlingFrames = 40, SampleFrames = 24, StreamingFrameLimit = 900;
    private const double AfternoonHour = 14.5;
    private const float Tide = -0.9f, EyeHeight = 1.62f, VerticalFov = 74f;
    private static readonly Vector2I Resolution = new(960, 540);
    private static readonly Vector3 SeaEye = new(30, 5.5f, 108), SeaAim = new(-18, 13.5f, 10);
    private static readonly Vector3 HarbourAim = new(-2, 25, 0), BridgeAim = new(-4, 25, 1);
    private Main _game;
    private Camera3D _lens;

    protected override async Task RunTest()
    {
        PrepareWindow();
        StartPatrol();
        await CaptureCoast(CurrentStation);
        await CaptureCoast(HistoricStation);
        _game.QueueFree();
        _lens.QueueFree();
        await ToSignal(this, SignalName.ProcessFrame);
        Quit();
    }

    private void PrepareWindow()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new NotSupportedException("Reference views require a Forward+ graphics device.");
        var result = DirAccess.MakeDirRecursiveAbsolute(ProjectSettings.GlobalizePath(Evidence));
        if (result != Error.Ok) throw new InvalidOperationException($"Cannot create {Evidence}: {result}.");
        Root.HdrOutputRequested = false;
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Viewport;
        Root.ContentScaleAspect = Window.ContentScaleAspectEnum.Keep;
        Root.ContentScaleSize = Resolution;
        Root.Size = Resolution;
        Root.Scaling3DScale = 1f;
    }

    private void StartPatrol()
    {
        GD.Seed(56281);
        _game = GD.Load<PackedScene>("res://game/main.tscn").Instantiate<Main>();
        _game.SuspendOnFocusLoss = false;
        _game.VoyageSavePath = $"user://twin-coast-reference-{Guid.NewGuid():N}.json";
        var station = _game.GetNode<WatchStation>("WatchStation");
        station.InitialProcess = null;
        station.InitialPreset = WeatherPreset.SeaBreeze;
        Root.AddChild(_game);
        _game.Voyage.SetPlayerActive(false);
        if (station.Clock.SetHour(AfternoonHour) != Error.Ok || station.Clock.SetRateMultiplier(0) != Error.Ok)
            throw new InvalidOperationException("Could not freeze the review light.");
        station.Ocean.Sea.SetTideLevel(Tide);
        foreach (var layer in _game.FindChildren("*", "CanvasLayer", true, false).OfType<CanvasLayer>())
            layer.Hide();
        _lens = (Camera3D)_game.Player.Lens.Duplicate();
        _lens.Fov = VerticalFov;
        Root.AddChild(_lens);
        _lens.MakeCurrent();
    }

    private async Task CaptureCoast(string id)
    {
        var coast = _game.Voyage.Chart.Coasts.Single(candidate => candidate.Id == id);
        await EnterCoast(coast);
        var origin = _game.Voyage.Origin;
        var center = new Vector3(coast.Center.X - origin.X, 0f, coast.Center.Y - origin.Y);
        var harbour = coast.Landing - new Vector3(origin.X, 0f, origin.Y) + Vector3.Up * EyeHeight;
        var bridge = id == CurrentStation
            ? _game.Station.RequireFixture<CoastalRopeBridge>("coastal_rope_bridge")
            : _game.Voyage.FindChildren("*", "", true, false).OfType<LegacyWatchCoast>()
                .Single().GetNode<CoastalRopeBridge>("BasaltIsland/RopeBridge");
        await Capture($"{id}-sea", center + SeaEye, center + SeaAim);
        await Capture($"{id}-port", harbour, center + HarbourAim);
        await Capture($"{id}-bridge", bridge.SampleDeckPosition(0.5f) + Vector3.Up * EyeHeight, center + BridgeAim);
    }

    private async Task EnterCoast(VoyageCoastDefinition coast)
    {
        var origin = _game.Voyage.Origin;
        _game.Player.PlaceVoyager(coast.Landing - new Vector3(origin.X, 0f, origin.Y), coast.Heading, 0f, Vector3.Zero);
        var sectors = _game.Voyage.GetNode<VoyageStreaming>("Sectors");
        for (int frame = 0; frame < StreamingFrameLimit; frame++)
        {
            await ToSignal(this, SignalName.PhysicsFrame);
            if (sectors.RequiredReady(coast.Center)) return;
        }
        throw new InvalidOperationException($"{coast.Id}: {sectors.BlockedReason(coast.Center)}.");
    }

    private async Task Capture(string name, Vector3 eye, Vector3 target)
    {
        _lens.LookAtFromPosition(eye, target);
        _lens.MakeCurrent();
        for (int frame = 0; frame < SettlingFrames; frame++) await NextDraw();
        var samples = new double[SampleFrames];
        for (int i = 0; i < samples.Length; i++)
        {
            long start = Stopwatch.GetTimestamp();
            await NextDraw();
            samples[i] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        }
        if (Root.GetCamera3D() != _lens || !_lens.GlobalPosition.IsEqualApprox(eye))
            throw new InvalidOperationException($"The review camera moved during {name}.");
        using var image = SdrReferenceCapture.Read(Root);
        if (image.GetSize() != Resolution || image.SavePng($"{Evidence}/{name}.png") != Error.Ok)
            throw new InvalidOperationException($"Could not capture {name} at {Resolution}.");
        Array.Sort(samples);
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        GD.Print($"Reference {name}: eye={eye}, aim={target}, draw interval P50={samples[SampleFrames / 2]:F2}ms, " +
            $"P95={samples[(int)Math.Ceiling(SampleFrames * 0.95) - 1]:F2}ms, working set={process.WorkingSet64 / 1048576}MiB.");
    }

    private SignalAwaiter NextDraw() => ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
}
