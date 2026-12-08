using Godot;
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class IslandHlodAudit : Node
{
    internal const string ReplayArgument = "island-hlod-audit";
    private const string BaselineArgument = "--hlod-baseline";
    private const string ReportOnlyArgument = "--hlod-report-only";
    private const int Seed = 40352;
    private const int WarmupFrames = 120;
    private const int SampleFrames = 480;
    private const double CoastTimeoutSeconds = 180d;
    private const double ColdGraphicsTimeoutSeconds = 600d;
    private static readonly TimeSpan PatrolDrainTimeout = TimeSpan.FromSeconds(15);
    private const double DayHour = 15d;
    private const double NightHour = 22d;
    private const float EyeToleranceMeters = .04f;
    private const float DirectionTolerance = .0001f;
    private const float NearViewRadiusMeters = 340f;
    private const int NormalZoom = 1;
    private const int TelescopeZoom = 6;
    private static readonly Vector2I Capture1080 = new(1920, 1080);
    private static readonly Vector2I Capture1440 = new(2560, 1440);
    private static readonly CoastView[] Views =
    [
        new("watch_station", new(-1210f, 20f, 899f), new(-35f, 27f, 0f), new(9.4f, -42f)),
        new("legacy_watch", new(-2380f, 20f, 1460f), new(-1132f, 16f, 875f)),
        new("kittiwake", new(1400f, 20f, 1660f), new(0f, 24f, 1660f))
    ];

    private enum Suite { Matrix, Weather, Handoff }
    private readonly record struct CoastView(string Id, Vector3 Eye, Vector3 Target, Vector2? ReferenceAngles = null);
    private readonly record struct Pose(Vector3 Eye, Vector3 Rotation, float Fov);
    private readonly record struct Options(string Output, Suite Suite, Vector2I Size, int Warmup, int Samples,
        bool Baseline, bool ReportOnly);

    private Main _game;
    private Options _options;
    private CoastPresentationProbe _presentation;
    private FrameProbe _frames;
    private CoastalSubmersion _submersion;
    private Pose? _fixedPose;
    private bool _withinBudget = true;
    private long _started;
    private float _baseFov;
    private Window Root => GetTree().Root;
    private VoyageRuntime Voyage => _game.Voyage;
    private Camera3D Lens => _game.Player.Lens;
    private IslandClock Clock => _game.Station.Clock;

    public override void _Ready() => Callable.From(Run).CallDeferred();

    private async void Run()
    {
        var tree = GetTree();
        tree.ProcessFrame += MaintainFixedLens;
        int exitCode = 1;
        try
        {
            _options = ReadOptions(OS.GetCmdlineUserArgs());
            OpenPatrol();
            await RunSuite();
            exitCode = _withinBudget || _options.ReportOnly ? 0 : 1;
        }
        catch (Exception failure)
        {
            GD.PushError(failure.ToString());
        }
        finally
        {
            tree.Quit(await CloseAudit(tree, exitCode));
        }
    }

    private async Task<int> CloseAudit(SceneTree tree, int exitCode)
    {
        tree.ProcessFrame -= MaintainFixedLens;
        try
        {
            await ToSignal(tree, SceneTree.SignalName.ProcessFrame);
            _frames?.Dispose();
            await ClosePatrol();
            return exitCode;
        }
        catch (Exception failure)
        {
            GD.PushError(failure.ToString());
            return 1;
        }
    }

    private Task RunSuite() => _options.Suite switch
    {
        Suite.Matrix => RunMatrix(),
        Suite.Weather => RunWeather(),
        Suite.Handoff => RunHandoff(),
        _ => throw new ArgumentOutOfRangeException(nameof(_options))
    };

    private static Options ReadOptions(string[] args)
    {
        string output = ReadOption(args, "--hlod-output");
        if (output == null || !Path.IsPathFullyQualified(output) || !Directory.Exists(output))
            throw new ArgumentException("--hlod-output must name an existing absolute directory.");
        var size = ReadOption(args, "--hlod-resolution") switch
        {
            "1920x1080" or null => Capture1080,
            "2560x1440" => Capture1440,
            var invalid => throw new ArgumentException($"Unsupported HLOD resolution {invalid}.")
        };
        var suite = ReadOption(args, "--hlod-suite") switch
        {
            "matrix" or null => Suite.Matrix,
            "weather" => Suite.Weather,
            "handoff" => Suite.Handoff,
            var invalid => throw new ArgumentException($"Unknown HLOD suite {invalid}.")
        };
        return new(output, suite, size, FrameCount(args, "--hlod-warmup", WarmupFrames, 0),
            FrameCount(args, "--hlod-samples", SampleFrames, 1), args.Contains(BaselineArgument), args.Contains(ReportOnlyArgument));
    }

    private static string ReadOption(string[] args, string key) =>
        args.SingleOrDefault(arg => arg.StartsWith(key + "=", StringComparison.Ordinal))?[(key.Length + 1)..];

    private static int FrameCount(string[] args, string key, int fallback, int minimum)
    {
        string raw = ReadOption(args, key);
        if (raw == null) return fallback;
        if (!int.TryParse(raw, NumberStyles.None, CultureInfo.InvariantCulture, out int value) || value < minimum)
            throw new ArgumentOutOfRangeException(key, raw, $"Supply at least {minimum} frames.");
        return value;
    }

    private void OpenPatrol()
    {
        if (RenderingServer.GetRenderingDevice() == null || Engine.PhysicsTicksPerSecond != 60)
            throw new InvalidOperationException("The HLOD replay requires a graphical renderer and 60 physics ticks per second.");
        _started = Stopwatch.GetTimestamp();
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.Borderless = true;
        Root.Size = _options.Size;
        GD.Seed(Seed);
        var packed = GD.Load<PackedScene>("res://game/main.tscn")
            ?? throw new InvalidOperationException("The HLOD replay requires the main patrol scene.");
        _game = packed.Instantiate<Main>();
        _game.SuspendOnFocusLoss = false;
        _game.VoyageSavePath = Output("voyage.json");
        _game.GetNode<SettingsPanel>("SettingsPanel").ConfigPath = Output("settings.cfg");
        Root.AddChild(_game);
        _game.Player.DisableMode = CollisionObject3D.DisableModeEnum.KeepActive;
        _game.Player.ProcessMode = ProcessModeEnum.Disabled;
        Lens.MakeCurrent();
        _baseFov = Lens.Fov;
        Voyage.SetCaptureSuppressed(true);
        _presentation = new(_game, _options.Baseline);
        _frames = new(Root);
        _submersion = _game.Station.GetNode<CoastalSubmersion>("Submersion");
        SetQuality();
        SetConditions(WeatherPreset.SeaBreeze, DayHour);
        WriteEnvironment();
    }

    private void SetQuality()
    {
        Root.Scaling3DScale = 1f;
        Root.Msaa3D = Viewport.Msaa.Msaa2X;
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        Engine.MaxFps = 0;
    }

    private void SetConditions(WeatherPreset preset, double hour)
    {
        if (_game.Station.SetWeatherPreset(preset) != Error.Ok || Clock.SetHour(hour) != Error.Ok ||
            Clock.SetRateMultiplier(0d) != Error.Ok)
            throw new InvalidOperationException($"Cannot hold {preset} at hour {hour}.");
    }

    private void WriteEnvironment()
    {
        var ocean = _game.Station.Ocean;
        var surf = ocean.Sea.GetNode<Surf>("Surf");
        var quality = RenderQuality.Current(Root, surf, _game.Station.BeaconSignal);
        string report = FormattableString.Invariant($"resolution={_options.Size.X}x{_options.Size.Y}; scale={Root.Scaling3DScale}; ") +
            $"msaa={Root.Msaa3D}; hdr_2d={Root.UseHdr2D}; " +
            $"paint={_game.Paint.PaintEnabled}; spray={quality.ShoreSpray}; fog={quality.Fog}; shadow={quality.SunShadows}; " +
            FormattableString.Invariant($"lod={Root.MeshLodThreshold}; occlusion={Root.UseOcclusionCulling}; ") +
            $"driver={RenderingServer.GetCurrentRenderingDriverName()}; adapter={RenderingServer.GetVideoAdapterName()}; " +
            $"debug={OS.IsDebugBuild()}; seed={Seed}; warmup={_options.Warmup}; samples={_options.Samples}; baseline={_options.Baseline}";
        File.WriteAllText(Output("environment.txt"), report + System.Environment.NewLine);
        GD.Print(report);
    }

    private Pose FixedPose(CoastView view, int zoom) => Posed(view, view.Eye, zoom, zoom == NormalZoom);

    private Pose Posed(CoastView view, Vector3 eye, int zoom, bool useReference = false)
    {
        var rotation = useReference && view.ReferenceAngles is { } angles
            ? new Vector3(Mathf.DegToRad(angles.X), Mathf.DegToRad(angles.Y), 0f)
            : Basis.LookingAt(view.Target - eye).GetEuler();
        float fov = zoom == NormalZoom ? _baseFov
            : Mathf.RadToDeg(2f * Mathf.Atan(Mathf.Tan(Mathf.DegToRad(_baseFov) / 2f) / zoom));
        return new(eye, rotation, fov);
    }

    private Pose RadialPose(CoastView view, float radius, int zoom)
    {
        var center = _presentation.Definition(view.Id).Center;
        var direction = (new Vector2(view.Eye.X, view.Eye.Z) - center).Normalized();
        Vector2 point = center + direction * radius;
        return Posed(view, new(point.X, view.Eye.Y, point.Y), zoom);
    }

    private void Place(Pose pose)
    {
        var player = _game.Player;
        var eye = Voyage.LocalPosition(pose.Eye);
        player.PlaceVoyager(eye - Vector3.Up * PatrolPlayer.EyeHeight,
            pose.Rotation.Y, pose.Rotation.X, Vector3.Zero);
        player.ResetPhysicsInterpolation();
        _fixedPose = pose;
        SetLensPose(new(Basis.FromEuler(pose.Rotation), eye), pose.Fov);
    }

    private void MaintainFixedLens()
    {
        if (_fixedPose is not { } pose) return;
        // Streaming readiness can reset the player rig during physics, even while the player is disabled.
        Transform3D expected = new(Basis.FromEuler(pose.Rotation), Voyage.LocalPosition(pose.Eye));
        if (!Lens.GlobalTransform.IsEqualApprox(expected) || !Mathf.IsEqualApprox(Lens.Fov, pose.Fov))
            SetLensPose(expected, pose.Fov);
    }

    private void SetLensPose(Transform3D transform, float fov)
    {
        Lens.GlobalTransform = transform;
        Lens.Fov = fov;
        Lens.ResetPhysicsInterpolation();
        _submersion.CameraRelocated(Lens);
    }

    private void RequireFixedView(Pose pose, CoastView view)
    {
        if (Root.GetCamera3D() != Lens || Root.GetTexture().GetSize() != _options.Size || Root.Scaling3DScale != 1f)
            throw new InvalidOperationException($"Expected the native player view at {_options.Size}; got {Root.GetTexture().GetSize()}.");
        var actual = Lens.GetCameraTransform();
        Vector3 expected = Voyage.LocalPosition(pose.Eye);
        Vector3 direction = Basis.FromEuler(pose.Rotation).Z;
        if (expected.DistanceTo(actual.Origin) > EyeToleranceMeters ||
            direction.DistanceTo(actual.Basis.Z) > DirectionTolerance || !Mathf.IsEqualApprox(Lens.Fov, pose.Fov))
            throw new InvalidOperationException($"Camera drift at {view.Id}: {actual}; expected {expected} and {direction}.");
        if (!Lens.IsPositionInFrustum(Voyage.LocalPosition(view.Target)))
            throw new InvalidOperationException($"The {view.Id} target is outside the fixed camera frustum.");
    }

    private string Output(string relative) => Path.Combine(_options.Output, relative);
    private SignalAwaiter DrawFrame() => ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    private double ElapsedMs => Stopwatch.GetElapsedTime(_started).TotalMilliseconds;

    private async Task ClosePatrol()
    {
        if (!IsInstanceValid(_game)) return;
        _game.QueueFree();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        _game = null;
        var timer = Stopwatch.StartNew();
        while (VoyageSceneSlot.PendingReadDrains > 0)
        {
            if (timer.Elapsed > PatrolDrainTimeout)
                throw new TimeoutException($"HLOD teardown still has {VoyageSceneSlot.PendingReadDrains} pending voyage reads.");
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        }
        // The managed render resources need to release while the script runtime is still alive.
        GC.Collect();
        await Task.Run(GC.WaitForPendingFinalizers).WaitAsync(PatrolDrainTimeout);
        RenderingServer.ForceSync();
    }
}
