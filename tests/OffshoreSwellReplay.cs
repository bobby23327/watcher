using Godot;
using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;

public partial class OffshoreSwellReplay : Node
{
    private const string PatrolScene = "res://game/main.tscn";
    private const string GalleryPath = "LighthouseSite/Lighthouse/IronGallery/SouthAccess";
    private static readonly StringName GalleryFixture = "lighthouse_gallery";
    private const int Seed = 40352;
    private const double IslandHour = 14.5;
    private const float ReferenceTideMeters = 0f;
    private const float NormalWarmupSeconds = 4f;
    private const int PictureCount = 3;
    private const int FramesBetweenPictures = ReplayOptions.FixedFps / 2;
    private const float HelmPitchDegrees = -9f;
    private const float HelmYawDegrees = 158f;
    private static readonly Vector2 HelmChartPoint = new(12f, 820f);
    private const float GalleryStandingRadiusM = 4.08f;
    private static readonly Vector3 GalleryDirection = new(-0.52f, -0.47f, 1f);
    private static readonly TimeSpan StartupTimeout = TimeSpan.FromMinutes(3);

    private ReplayOptions _options;
    private Main _game;
    private Camera3D _camera;
    private WatchStation Station => _game.Station;
    private Weather Weather => Station.Ocean;
    private Ocean Sea => Weather.Sea;
    private IslandClock Clock => Station.Clock;
    private Window Root => GetTree().Root;

    public override void _Ready() => Callable.From(Run).CallDeferred();

    private async void Run()
    {
        int status = 1;
        try
        {
            _options = ReplayOptions.Parse(OS.GetCmdlineUserArgs());
            ConfigureDisplay();
            OpenPatrol();
            await PlaceCamera();
            await WarmEnvironment();
            CheckView();
            if (_options.Capture) await CapturePictures();
            else await MeasureTiming();
            status = 0;
        }
        catch (Exception exception) { GD.PushError(exception.ToString()); }
        finally
        {
            if (IsInstanceValid(_game))
            {
                RenderingServer.ViewportSetMeasureRenderTime(Root.GetViewportRid(), false);
                RenderingServer.ForceSync();
                _game.QueueFree();
                await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
                await DrawFrame();
                RenderingServer.ForceSync();
            }
            GetTree().Quit(status);
        }
    }

    private void ConfigureDisplay()
    {
        if (RenderingServer.GetCurrentRenderingMethod() != "forward_plus" || RenderingServer.GetRenderingDevice() == null)
            throw new InvalidOperationException("The replay requires a real Forward+ rendering device.");
        _options.CheckEngineClock();
        Directory.CreateDirectory(_options.Output);
        foreach (var file in Directory.EnumerateFileSystemEntries(_options.Output))
            if (Path.GetFileName(file) != "godot.log")
                throw new IOException($"Replay output must be empty: {_options.Output}.");
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.Borderless = true;
        Root.Size = _options.Resolution;
        Root.HdrOutputRequested = false;
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled, Root.GetWindowId());
        Engine.MaxFps = 0;
    }

    private void OpenPatrol()
    {
        GD.Seed(Seed);
        _game = GD.Load<PackedScene>(PatrolScene).Instantiate<Main>();
        _game.StreamStationRegions = true;
        _game.SuspendOnFocusLoss = false;
        _game.VoyageSavePath = Path.Combine(_options.Output, "voyage.json");
        _game.GetNode<SettingsPanel>("SettingsPanel").ConfigPath = Path.Combine(_options.Output, "settings.cfg");
        var weather = _game.GetNode<Weather>("WatchStation/Weather");
        weather.WeatherSeed = Seed;
        var fft = weather.GetNode<FftSea>("Sea/FFTSea");
        fft.SwellDomain = _options.Domain;
        Root.AddChild(_game);
        var water = (ShaderMaterial)Sea.MaterialOverride;
        if (water.GetShaderParameter("fft_domain_m").AsVector2() != fft.ActiveDomainM)
            throw new InvalidOperationException($"The sea material did not receive the selected {fft.ActiveDomainM} m domain.");
        Require(Clock.SetRateMultiplier(0), "hold the environment during streaming");
        Require(Station.SetWeatherPreset(_options.Preset), $"select {_options.Preset}");
        if (_options.Sea == ReplaySea.NoWind) Weather.SetWindOverride(AirConditions.DefaultBearing, 0f);
        Sea.SetTideLevel(ReferenceTideMeters);
        _camera = _game.Player.Lens;
        _game.Player.SetProcessInput(false);
        _game.Player.SetProcessUnhandledInput(false);
    }

    private async Task PlaceCamera()
    {
        var voyage = _game.Voyage;
        var sectors = voyage.GetNode<VoyageStreaming>("Sectors");
        var home = voyage.Chart.HomeBerth.Land;
        await WaitFor(() => sectors.RequiredReady(new(home.X, home.Z)), "home pier streaming");
        if (_options.Camera == ReplayCamera.Lighthouse) await PlaceAtGallery();
        else
        {
            PlaceAtHelm();
            await WaitFor(() => sectors.RequiredReady(HelmChartPoint), "offshore streaming");
        }
        _camera.MakeCurrent();
        _camera.ResetPhysicsInterpolation();
        Station.GetNode<CoastalSubmersion>("Submersion").CameraRelocated(_camera);
        GD.Print($"Offshore replay {_options.Camera} {_options.Sea} {(int)_options.Domain} m eye: {_camera.GetCameraTransform()}.");
        await DrawFrame();
    }

    private async Task PlaceAtGallery()
    {
        Station.RequestFacility(GalleryPath);
        await WaitFor(() => Station.HasNode(GalleryPath), "lighthouse gallery streaming");
        var access = Station.RequireFixture<Marker3D>(GalleryFixture);
        var gallery = access.GetParent<Node3D>();
        var outward = (gallery.GlobalBasis.Inverse() * new Vector3(GalleryDirection.X, 0, GalleryDirection.Z)).Normalized();
        var feet = gallery.ToGlobal(GalleryStandingRadiusM * outward + Vector3.Up * access.Position.Y);
        await WaitFor(() => Station.CanApproach(feet), "summit collision registration");
        float yaw = Mathf.Atan2(-GalleryDirection.X, -GalleryDirection.Z);
        float pitch = Mathf.Atan2(GalleryDirection.Y, new Vector2(GalleryDirection.X, GalleryDirection.Z).Length());
        _game.Player.PlaceVoyager(feet, yaw, pitch, Vector3.Zero);
        var hands = _game.Player.Hands;
        if (!hands.IsStowed(KeeperHand.Left)) hands.ToggleStowed(KeeperHand.Left);
        if (!hands.IsStowed(KeeperHand.Right)) hands.ToggleStowed(KeeperHand.Right);
        if (_options.Capture) _game.Player.SetControlled(false);
    }

    private void PlaceAtHelm()
    {
        var voyage = _game.Voyage;
        var boat = voyage.Boat;
        var location = voyage.LocalPosition(new(HelmChartPoint.X, ReferenceTideMeters, HelmChartPoint.Y));
        float yaw = Mathf.DegToRad(HelmYawDegrees);
        boat.Tie(location, yaw);
        if (_options.Capture) boat.Freeze = true;
        _game.Player.TakeHelm(boat.Seat, yaw, Mathf.DegToRad(HelmPitchDegrees));
    }

    private async Task WarmEnvironment()
    {
        if (!_options.Capture) RenderingServer.ViewportSetMeasureRenderTime(Root.GetViewportRid(), true);
        Require(Clock.SetRateMultiplier(IslandClock.MaxRate), "accelerate environmental adaptation");
        await WaitFor(() => Sea.VoyageWaveSeconds >= _options.AdaptationSeconds, "sea and weather adaptation");
        Clock.RestoreVoyageClock(IslandHour, _options.AdaptationSeconds);
        Sea.RestoreVoyageWaveTime(_options.AdaptationSeconds);
        Require(Clock.SetRateMultiplier(IslandClock.StandardRate), "restore normal wave speed");
        if (_options.Capture)
            for (int i = 0; i < NormalWarmupSeconds * ReplayOptions.FixedFps; i++) await DrawFrame();
        else
            await WaitFor(() => Sea.VoyageWaveSeconds >= _options.AdaptationSeconds + NormalWarmupSeconds, "normal-speed preroll");
    }

    private async Task WaitFor(Func<bool> ready, string stage)
    {
        GD.Print($"Offshore replay waiting for {stage}.");
        long start = Stopwatch.GetTimestamp();
        while (!ready())
        {
            if (Stopwatch.GetElapsedTime(start) > StartupTimeout)
                throw new TimeoutException($"Offshore replay stalled during {stage}.");
            await DrawFrame();
        }
    }

    private void CheckView()
    {
        if (Root.GetCamera3D() != _camera || !_camera.GetCameraTransform().Origin.IsFinite() ||
            (_options.Camera == ReplayCamera.Helm && !_game.Player.Piloting))
            throw new InvalidOperationException($"The {_options.Camera} player camera is no longer active.");
        if (Root.GetTexture().GetSize() != (Vector2)_options.Resolution || Root.Scaling3DScale != 1f)
            throw new InvalidOperationException($"Expected a native {_options.Resolution} target, got {Root.GetTexture().GetSize()} at {Root.Scaling3DScale}.");
        if (Weather.Preset != _options.Preset)
            throw new InvalidOperationException($"Expected {_options.Preset} at the player camera, got {Weather.Preset}.");
        if (_options.Sea == ReplaySea.NoWind && Weather.SampleAt(_camera.GlobalPosition).WindSpeed != 0f)
            throw new InvalidOperationException("The no-wind replay lost its wind override.");
    }

    private async Task CapturePictures()
    {
        var metadata = Metadata();
        var shots = new object[PictureCount];
        for (int shot = 0; shot < shots.Length; shot++)
        {
            if (shot > 0)
                for (int frame = 0; frame < FramesBetweenPictures; frame++) await DrawFrame();
            CheckView();
            string name = $"offshore-{shot:D2}.png";
            using var image = SdrReferenceCapture.Read(Root);
            if (image.IsEmpty() || image.GetSize() != _options.Resolution)
                throw new InvalidOperationException($"Could not read the native viewport for {name}.");
            Require(image.SavePng(Path.Combine(_options.Output, name)), $"write {name}");
            shots[shot] = new { file = name, state = State() };
        }
        WriteJson("capture.json", new { metadata, shots });
    }

    private object State()
    {
        var eye = _camera.GetCameraTransform();
        return new
        {
            wave_seconds = Sea.VoyageWaveSeconds, island_hour = Clock.Hour, daylight_hour = Clock.Daylight.Hour,
            world_eye = Components(eye.Origin), forward = Components(-eye.Basis.Z), up = Components(eye.Basis.Y),
            chart_origin = new[] { _game.Voyage.Origin.X, _game.Voyage.Origin.Y }, tide_m = Sea.TideLevel,
        };
    }

    private object Metadata() => new
    {
        scene = _game.SceneFilePath, camera = _options.Camera.ToString(), sea = _options.Sea.ToString(),
        preset = Weather.Preset.ToString(), swell_domain_m = (int)_options.Domain, seed = Seed,
        station_wind_m_s = Weather.Conditions.WindSpeed, observer_wind_m_s = Weather.SampleAt(_camera.GlobalPosition).WindSpeed,
        adaptation_seconds = _options.AdaptationSeconds,
        width = _options.Resolution.X, height = _options.Resolution.Y, scale = Root.Scaling3DScale,
        msaa_3d = Root.Msaa3D.ToString(), hdr_2d = Root.UseHdr2D, hdr_output_requested = Root.HdrOutputRequested,
        paint_enabled = _game.Paint.PaintEnabled, vsync = DisplayServer.WindowGetVsyncMode(Root.GetWindowId()).ToString(),
        max_fps = Engine.MaxFps, physics_hz = Engine.PhysicsTicksPerSecond,
        simulation_clock = _options.Capture ? "fixed 60 Hz" : "real time",
        build = OS.IsDebugBuild() ? "Debug" : "Release", exported_template = OS.HasFeature("template"),
        godot = Engine.GetVersionInfo()["string"].AsString(), os = OS.GetVersion(), cpu = OS.GetProcessorName(),
        adapter = RenderingServer.GetVideoAdapterName(), driver = RenderingServer.GetCurrentRenderingDriverName().ToString(),
        adapter_api = RenderingServer.GetVideoAdapterApiVersion(), method = RenderingServer.GetCurrentRenderingMethod().ToString(),
        helm_frozen = _options.Capture && _options.Camera == ReplayCamera.Helm,
    };

    private void WriteJson(string name, object value)
    {
        using var file = new FileStream(Path.Combine(_options.Output, name), FileMode.CreateNew);
        JsonSerializer.Serialize(file, value, new JsonSerializerOptions { WriteIndented = true });
        GD.Print($"Wrote {_options.Output}/{name}.");
    }

    private async Task DrawFrame() => await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);

    private static float[] Components(Vector3 vector) => [vector.X, vector.Y, vector.Z];

    private static void Require(Error error, string operation)
    {
        if (error != Error.Ok) throw new InvalidOperationException($"Cannot {operation}: {error}.");
    }
}
