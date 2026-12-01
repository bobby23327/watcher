using Godot;
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class CoastGeometryBudget : SceneTree
{
    private const int PrimitiveLimit = 500_000;
    private const int DrawLimit = 500;
    private const int SettleFrames = 50;
    private const int SampleFrames = 30;
    private const string OutputOption = "--output=";
    private const float EyeToleranceMeters = 0.03f;
    private static readonly Vector2I ImageSize = new(1920, 1080);
    private static readonly Pose[] Watch =
    [
        new("spawn", new(-42f, 3.1216f, 51.65f), new(-38.666f, 21.267f, 30.587f)),
        new("shore", new(70f, 5f, -65f), new(0f, 20f, 0f)),
        new("lookout", new(-101f, 14f, 116f), new(-38f, 54f, -1f))
    ];
    private static readonly Pose[] Legacy =
    [
        new("berth", new(-3.1f, 2.3f, 41f), new(-8.5f, 8f, 17f)),
        new("walkway", new(-10.5f, 9.7f, 25.7f), new(-6.4f, 17f, 14f)),
        new("rope_bridge", new(-18.5f, 16.7f, 10.8f), new(-42f, 15f, 36f)),
        new("tower", new(-10f, 25f, 10f), new(0f, 28f, 0f)),
        new("skerry", new(-57.5f, 21.5f, 40.5f), new(-33f, 17f, 25f)),
        new("sea", new(30f, 3f, 90f), new(-13f, 7f, 15f))
    ];

    private readonly record struct Pose(string Name, Vector3 Eye, Vector3 Target);
    private Main _game;
    private VoyageRuntime Voyage => _game.Voyage;
    private string _output;

    public override void _Initialize() => Callable.From(Run).CallDeferred();

    private async void Run()
    {
        int status;
        try
        {
            var args = OS.GetCmdlineUserArgs();
            Prepare(args);
            bool withinBudget = await Measure("watch", Watch, Vector2.Zero);
            var legacy = Voyage.Chart.Coasts.Single(coast => coast.Id == "legacy_watch");
            withinBudget &= await Measure("legacy", Legacy, legacy.Center);
            status = withinBudget || args.Contains("--report-only") ? 0 : 1;
        }
        catch (Exception failure)
        {
            GD.PushError(failure.ToString());
            status = 1;
        }
        await ReleaseGame();
        Quit(status);
    }

    private async Task ReleaseGame()
    {
        if (!IsInstanceValid(_game)) return;
        _game.QueueFree();
        await ToSignal(_game, Node.SignalName.TreeExited);
        await ToSignal(this, SignalName.ProcessFrame);
        _game = null;
        // Drain managed wrappers while Godot's script runtimes still exist (godotengine/godot#119984).
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }

    private void Prepare(string[] args)
    {
        if (RenderingServer.GetRenderingDevice() == null || Engine.PhysicsTicksPerSecond != 60)
            throw new InvalidOperationException("Coast geometry budgets require Forward+ and 60 physics ticks per second.");
        string path = args.Single(arg => arg.StartsWith(OutputOption, StringComparison.Ordinal))[OutputOption.Length..];
        _output = ProjectSettings.GlobalizePath(path);
        Directory.CreateDirectory(_output);
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.Size = ImageSize;
        GD.Seed(40352);
        _game = GD.Load<PackedScene>("res://game/main.tscn").Instantiate<Main>();
        _game.SuspendOnFocusLoss = false;
        _game.StreamStationRegions = true;
        string run = Guid.NewGuid().ToString("N");
        _game.VoyageSavePath = Path.Combine(_output, $"voyage-{run}.json");
        _game.GetNode<SettingsPanel>("SettingsPanel").ConfigPath = Path.Combine(_output, $"settings-{run}.cfg");
        Root.AddChild(_game);
        _game.Player.Lens.MakeCurrent();
        _game.Voyage.SetCaptureSuppressed(true);
        _game.Player.DisableMode = CollisionObject3D.DisableModeEnum.KeepActive;
        _game.Player.ProcessMode = Node.ProcessModeEnum.Disabled;
        if (_game.Station.Clock.SetRateMultiplier(0d) != Error.Ok)
            throw new InvalidOperationException("Cannot hold the clock for the coast geometry test.");
        SetWeather(args);
        GD.Print($"Coast geometry budget at {ImageSize}, {RenderingServer.GetCurrentRenderingDriverName()}, " +
            $"{RenderingServer.GetVideoAdapterName()}, {_game.Station.Ocean.Preset}.");
    }

    private void SetWeather(string[] args)
    {
        var weather = args.Contains("--squall") ? WeatherPreset.Squall : WeatherPreset.SeaBreeze;
        double hour = args.Contains("--night") ? 22d : 15d;
        if (_game.Station.SetWeatherPreset(weather) != Error.Ok || _game.Station.Clock.SetHour(hour) != Error.Ok)
            throw new InvalidOperationException("Cannot set the fixed weather and hour for the coast geometry test.");
        if (weather == WeatherPreset.Squall) _game.Station.Ocean.ReplayPreview(weather);
    }

    private async Task<bool> Measure(string coast, Pose[] poses, Vector2 center)
    {
        bool withinBudget = true;
        foreach (var pose in poses)
        {
            Place(pose, center);
            await WaitForCoast(center);
            for (int i = 0; i < SettleFrames; i++) await DrawFrame();
            RequireFixedEye(pose, center);
            withinBudget &= await Sample($"{coast}-{pose.Name}");
            RequireFixedEye(pose, center);
        }
        return withinBudget;
    }

    private void Place(Pose pose, Vector2 center)
    {
        Vector3 anchor = Voyage.LocalPosition(new Vector3(center.X, 0, center.Y));
        Basis look = Basis.LookingAt(pose.Target - pose.Eye);
        Vector3 rotation = look.GetEuler();
        var player = _game.Player;
        player.PlaceVoyager(anchor + pose.Eye - Vector3.Up * PatrolPlayer.EyeHeight, rotation.Y, rotation.X, Vector3.Zero);
        player.ResetPhysicsInterpolation();
        _game.Station.GetNode<CoastalSubmersion>("Submersion").CameraRelocated(player.Lens);
    }

    private void RequireFixedEye(Pose pose, Vector2 center)
    {
        Vector3 chartEye = new Vector3(center.X, 0f, center.Y) + pose.Eye;
        Vector3 expected = Voyage.LocalPosition(chartEye);
        Vector3 actual = _game.Player.Lens.GetCameraTransform().Origin;
        if (expected.DistanceTo(actual) > EyeToleranceMeters)
            throw new InvalidOperationException($"Camera drift at {pose.Name}: expected {expected}, got {actual}.");
    }

    private async Task WaitForCoast(Vector2 center)
    {
        var stream = Voyage.GetNode<VoyageStreaming>("Sectors");
        // The voyage runtime must accept the placement and install both streamed coast slots before sampling.
        await ToSignal(this, SignalName.PhysicsFrame);
        long start = System.Diagnostics.Stopwatch.GetTimestamp();
        while (!stream.RequiredReady(center))
        {
            if (System.Diagnostics.Stopwatch.GetElapsedTime(start).TotalSeconds > 180d)
                throw new TimeoutException(stream.BlockedReason(center));
            await DrawFrame();
        }
    }

    private async Task<bool> Sample(string name)
    {
        if (Root.GetCamera3D() != _game.Player.Lens || Root.GetTexture().GetSize() != (Vector2)ImageSize)
            throw new InvalidOperationException($"The test lost the native player view at {name}.");
        int primitivePeak = 0, drawPeak = 0;
        var rows = new string[SampleFrames + 1];
        rows[0] = "frame,primitives,draw_calls,visible_primitives,visible_draws,shadow_primitives,shadow_draws,nodes";
        for (int frame = 0; frame < SampleFrames; frame++)
        {
            await DrawFrame();
            int primitives = (int)Performance.GetMonitor(Performance.Monitor.RenderTotalPrimitivesInFrame);
            int draws = (int)Performance.GetMonitor(Performance.Monitor.RenderTotalDrawCallsInFrame);
            if (draws <= 0 || primitives <= 0) throw new InvalidOperationException($"No frame was drawn for {name}.");
            primitivePeak = Math.Max(primitivePeak, primitives);
            drawPeak = Math.Max(drawPeak, draws);
            rows[frame + 1] = $"{frame},{primitives},{draws},{PassCounts(Viewport.RenderInfoType.Visible)}," +
                $"{PassCounts(Viewport.RenderInfoType.Shadow)},{GetNodeCount()}";
        }
        File.WriteAllLines(Path.Combine(_output, name + ".csv"), rows);
        using var capture = new SdrReferenceCapture();
        if (capture.WritePng(Root, Path.Combine(_output, name + ".png")) != Error.Ok)
            throw new IOException($"Cannot save the reference frame for {name}.");
        bool withinBudget = primitivePeak <= PrimitiveLimit && drawPeak <= DrawLimit;
        GD.Print($"{name}: peak {primitivePeak} primitives, {drawPeak} draws, {(withinBudget ? "within budget" : "over budget")}.");
        return withinBudget;
    }

    private string PassCounts(Viewport.RenderInfoType pass) =>
        $"{Root.GetRenderInfo(pass, Viewport.RenderInfo.PrimitivesInFrame)},{Root.GetRenderInfo(pass, Viewport.RenderInfo.DrawCallsInFrame)}";

    private async Task DrawFrame() => await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
}
