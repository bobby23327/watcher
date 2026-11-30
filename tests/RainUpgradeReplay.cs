using Godot;
using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class RainUpgradeReplay : AsyncSceneTest
{
    private const string PatrolScene = "res://game/main.tscn";
    private const int Seed = 40352;
    private const int SimulationFps = 60;
    private const int GpuReadbackFrames = 24;
    private const double StageWarmupRate = IslandClock.MaxRate;
    private static readonly TimeOnly LightingTime = new(15, 30);
    private static readonly double LightingHour = LightingTime.ToTimeSpan().TotalHours;
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromMinutes(3);
    private Main _game;
    private Camera3D _eye;
    private GpuParticles3D _nearDrops;
    private RainUpgradeReplayOptions _options;
    private IDisposable _weatherLease;
    private RainUpgradeGpuTrace _gpu;
    private CloudRenderEffect _cloudTrace;
    private RainUpgradeCameraProbe _cameraProbe;
    private WatchStation Station => _game.Station;
    private Weather Weather => Station.Ocean;
    private IslandClock Clock => Station.Clock;
    private VoyageRuntime Voyage => _game.Voyage;

    protected override async Task RunTest()
    {
        _options = RainUpgradeReplayOptions.Parse();
        PrepareOutput();
        ConfigureWindow();
        OpenPatrol();
        try
        {
            await PreparePatrol();
            using var daylight = Clock.BeginStoryTimeHold(LightingTime);
            await WarmRoute();
            CheckDisplay();
            await RecordRoute();
        }
        finally { await ClosePatrol(); }
        Quit();
    }

    private void PrepareOutput()
    {
        Directory.CreateDirectory(_options.Output);
        if (Directory.EnumerateFileSystemEntries(_options.Output).Any())
            throw new IOException($"Use an empty rain replay output directory: {_options.Output}.");
    }

    private void ConfigureWindow()
    {
        Require(RenderingServer.GetRenderingDevice() != null && RenderingServer.GetCurrentRenderingMethod() == "forward_plus",
            "The rain replay needs a displayed Forward+ viewport.");
        Require(RenderingServer.GetCurrentRenderingDriverName() == "d3d12", "Use --rendering-driver d3d12.");
        Require(Engine.PhysicsTicksPerSecond == SimulationFps, "The rain replay needs 60 physics ticks per second.");
        Root.HdrOutputRequested = false;
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.Borderless = true;
        Root.Unresizable = true;
        Root.Size = _options.Size;
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled, Root.GetWindowId());
        Engine.MaxFps = 0;
    }

    private void OpenPatrol()
    {
        GD.Seed(Seed);
        var scene = GD.Load<PackedScene>(PatrolScene) ?? throw new FileNotFoundException(PatrolScene);
        _game = scene.Instantiate<Main>();
        _game.StreamStationRegions = true;
        _game.SuspendOnFocusLoss = false;
        _game.VoyageSavePath = OutputPath("voyage.json");
        _game.GetNode<SettingsPanel>("SettingsPanel").ConfigPath = OutputPath("settings.cfg");
        _game.GetNode<Weather>("WatchStation/Weather").WeatherSeed = Seed;
        SetParticleSeeds(_game.GetNode<LayeredRain>("WatchStation/Weather/Rain"));
        Root.AddChild(_game);
        Require(_game.EnableVoyage && Voyage != null, "The official scene did not start its voyage.");
        CheckFeatures();
        Clock.RestoreVoyageClock(LightingHour, 0d);
        SetRate(0);
        Root.Scaling3DScale = 1f;
        Root.Msaa3D = Viewport.Msaa.Msaa2X;
    }

    private void SetParticleSeeds(LayeredRain rain)
    {
        const int NearSeed = 227, MiddleSeed = 721;
        _nearDrops = rain.GetNode<GpuParticles3D>("NearDrops");
        rain.UseFixedSeed = _nearDrops.UseFixedSeed = true;
        rain.Seed = MiddleSeed;
        _nearDrops.Seed = NearSeed;
    }

    private async Task PreparePatrol()
    {
        var berth = Voyage.Chart.HomeBerth.Land;
        var sectors = Voyage.GetNode<VoyageStreaming>("Sectors");
        await WaitFor(() => !Voyage.IsPlacing && sectors.RequiredReady(Xz(berth)), "the WATCH berth");
        _game.Player.SetProcessUnhandledInput(false);
        if (_options.Mode == RainUpgradeReplayMode.Visual) Voyage.GetNode<CanvasLayer>("VoyagePrompts").Hide();
        var lens = _game.Player.Lens;
        _eye = new()
        {
            Name = "RainReplayLens", Compositor = lens.Compositor, CullMask = lens.CullMask,
            Fov = lens.Fov, Near = lens.Near, Far = lens.Far, PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off
        };
        _game.AddChild(_eye);
        _eye.GlobalTransform = lens.GlobalTransform;
        if (_options.Mode != RainUpgradeReplayMode.Wall) BindCameraProbe();
        _eye.MakeCurrent();
        await SelectRoute();
    }

    private void BindCameraProbe()
    {
        var source = _eye.Compositor ?? throw new InvalidOperationException("The WATCH lens requires its finish compositor.");
        _cameraProbe = new() { AccessResolvedColor = _options.Mode == RainUpgradeReplayMode.Visual };
        _eye.Compositor = new Compositor { CompositorEffects = [.. source.CompositorEffects, _cameraProbe] };
    }

    private async Task WarmRoute()
    {
        SetRate(StageWarmupRate);
        long started = Stopwatch.GetTimestamp();
        double startWeather = Clock.PlaybackSeconds;
        int drawn = 0;
        double minimumWeather = _options.WarmupFrames * StageWarmupRate / SimulationFps;
        do
        {
            PoseRoute(0);
            await Draw();
            drawn++;
            if (Stopwatch.GetElapsedTime(started) > StartupTimeout)
                throw new TimeoutException("The rain replay did not finish warming.");
        } while (drawn < _options.WarmupFrames || (_options.Mode == RainUpgradeReplayMode.Wall &&
            Clock.PlaybackSeconds - startWeather < minimumWeather));
        SetRate(IslandClock.StandardRate);
        await Draw();
    }

    private void CheckDisplay()
    {
        var size = Root.GetTexture().GetSize();
        Require(size == _options.Size && Root.Scaling3DScale == 1f && Root.Msaa3D == Viewport.Msaa.Msaa2X,
            $"Expected native {_options.Size} with 2x MSAA. Observed {size}, scale {Root.Scaling3DScale}, {Root.Msaa3D}.");
        Require(_game.Paint.PaintEnabled && Root.UseHdr2D, "The official paint and HDR 2D pipeline must be active.");
        Require(Root.GetCamera3D() == _eye, "The scripted rain eye lost the viewport.");
        Require(!Station.GetNode<CoastalSubmersion>("Submersion").IsSubmerged, "The scripted rain eye submerged.");
    }

    private async Task RecordRoute()
    {
        if (_options.Mode == RainUpgradeReplayMode.Gpu) _gpu = new RainUpgradeGpuTrace(this, _cameraProbe);
        _cloudTrace = MaritimeLight.RendererFor(Weather.Atmosphere.Environment) ??
            throw new InvalidOperationException("The rain replay needs the main cloud compositor.");
        _cloudTrace.CountTraceModes = true;
        var start = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        SetRate(_options.Mode == RainUpgradeReplayMode.Wall ? IslandClock.MaxRate : IslandClock.StandardRate);
        var frames = await CollectFrames();
        long end = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        RainUpgradeGpuTrace.Result gpu = null;
        if (_gpu != null)
        {
            for (int i = 0; i < GpuReadbackFrames; i++)
            {
                await Draw();
                _gpu.Poll();
            }
            gpu = _gpu.Complete(frames.Length);
        }
        ValidateFrames(frames);
        WriteEvidence(frames, gpu, start, end);
        if (gpu?.Missing is { Length: > 0 } missing)
            throw new InvalidOperationException($"Missing hardware frames {string.Join(", ", missing)}. The partial trace is saved for diagnosis.");
    }

    private async Task<Observation[]> CollectFrames()
    {
        var rows = new Observation[_options.Frames];
        await Draw();
        long previous = Stopwatch.GetTimestamp();
        double startSeconds = Clock.PlaybackSeconds;
        _lastWorkload = ReadWorkload();
        for (int i = 0; i < rows.Length; i++)
        {
            _gpu?.Mark(i);
            var pose = PoseRoute(i / (float)(rows.Length - 1));
            bool hdr = _options.Mode == RainUpgradeReplayMode.Visual && (i == 0 || i == rows.Length - 1);
            if (hdr) _cameraProbe.Arm();
            await Draw();
            long now = Stopwatch.GetTimestamp();
            rows[i] = Observe(i, pose, Stopwatch.GetElapsedTime(previous, now), startSeconds);
            _gpu?.Poll();
            if (_options.Mode == RainUpgradeReplayMode.Visual && ShouldSaveFrame(i, rows.Length, pose.Phase))
                SaveFrame(rows[i], hdr);
            previous = now;
        }
        return rows;
    }

    private async Task ClosePatrol()
    {
        _gpu?.Dispose();
        _cameraProbe?.Release();
        if (_cloudTrace != null) _cloudTrace.CountTraceModes = false;
        _weatherLease?.Dispose();
        foreach (var voice in _game.FindChildren("*", "AudioStreamPlayer3D", true, false).OfType<AudioStreamPlayer3D>())
            voice.Stop();
        foreach (var voice in _game.FindChildren("*", "AudioStreamPlayer", true, false).OfType<AudioStreamPlayer>())
            voice.Stop();
        RenderingServer.ForceSync();
        _game.QueueFree();
        await ToSignal(_game, Node.SignalName.TreeExited);
        await WaitFor(() => VoyageSceneSlot.PendingReadDrains == 0, "the retired voyage resource loads");
        await Draw();
        RenderingServer.ForceSync();
    }

    private async Task WaitFor(Func<bool> ready, string state)
    {
        long started = Stopwatch.GetTimestamp();
        while (!ready())
        {
            if (Stopwatch.GetElapsedTime(started) > StartupTimeout)
                throw new TimeoutException($"The rain replay waited too long for {state}.");
            await Draw();
        }
    }

    private void SetRate(double rate) => Require(Clock.SetRateMultiplier(rate) == Error.Ok, $"Cannot set the clock to {rate}×.");
    private SignalAwaiter Draw() => ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    private string OutputPath(string name) => Path.Combine(_options.Output, name);
    private static Vector2 Xz(Vector3 p) => new(p.X, p.Z);
    private static void Require(bool condition, string explanation)
    {
        if (!condition) throw new InvalidOperationException(explanation);
    }
}
