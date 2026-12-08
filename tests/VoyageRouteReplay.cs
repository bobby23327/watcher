using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

public partial class VoyageRouteReplay : Node
{
    private const string GamePath = "res://game/main.tscn";
    private const float OpenSeaArrival = 9f;
    private const float HarbourArrival = 3f;
    private const float SecondsPerLegLimit = 390f;
    private const float DepartureTimeoutSeconds = 60f;
    private const double BytesPerMib = 1024d * 1024d;
    private const float MinimumThrottle = 0.34f;
    private const float MinimumWaypointLever = 0.14f;
    private const float RudderRange = 0.45f;
    private const int ProbeWarmupFrames = 60;
    private const int ProbeSampleFrames = 240;
    private const int CostProbeFrames = 120;
    private const double HarbourPreparationTimeoutSeconds = 120d;
    private const float HelmSettlingSeconds = 3f;
    private const int TargetFramesPerSecond = 60;
    private const double FrameBudget60HzMs = 1000d / TargetFramesPerSecond;
    private const double LaunchDepartureBudgetMs = 16.67d;
    private const double LaunchFirstHelmBudgetMs = 33.33d;
    private const float WalkDirectionSeconds = 2f;
    private const float MinimumWalkSeconds = 8f;
    private const float MinimumWalkTravelMeters = 1f;
    private const string MetricsFile = "voyage-replay-metrics.log";
    private const int BudgetReplaySeed = 40352;
    private const double BudgetReplayHour = 15d;
    private const double FrameBudget100HzMs = 10d;
    private const float BudgetRenderScale = 0.75f;
    private static readonly Vector2I BudgetReplaySize = new(1920, 1080);
    private static readonly Vector2I NativeLaunchSize = new(2560, 1440);
    private static Vector2I ReplayTargetSize => HasOption("native-1440") ? NativeLaunchSize : BudgetReplaySize;
    private Main _game;
    private SceneTree _tree;
    private readonly ProcessFrameClock _frameClock = new();
    private Window Root => GetTree().Root;
    private VoyageRuntime Runtime => _game.Voyage;
    private SurveyBoat Boat => Runtime.Boat;
    private VoyageStreaming _streaming;
    private readonly List<double> _frameMs = new();
    private readonly List<double> _gpuMs = new();
    private readonly List<double> _renderCpuMs = new();
    private double _streamPeakMs;
    private double _peakVideoMib;
    private double _peakProcessMib;
    private long _lastFrame;
    private Rid _profileViewport;
    private VoyageReplayAudit _audit;

    public override void _Ready()
    {
        if (HasOption(IslandHlodAudit.ReplayArgument))
        {
            AddChild(new IslandHlodAudit());
            return;
        }
        _tree = GetTree();
        _tree.ProcessFrame += _frameClock.Advance;
        Callable.From(RunReplay).CallDeferred();
    }

    public override void _ExitTree() => StopFrameClock();

    private async void RunReplay()
    {
        int exitCode = 0;
        try
        {
            ValidateLaunchGate();
            ValidateLaunchCostStudy();
            await OpenPatrol();
            if (HasOption("sea-visibility")) await RunSeaVisibilityReplay();
            else if (HasOption("cloud-wall")) await RunCloudWallReplay();
            else await RunPatrolReplay();
        }
        catch (Exception failure)
        {
            GD.PushError(failure.ToString());
            Report(failure.ToString());
            exitCode = 1;
        }
        await ClosePatrol();
        var tree = _tree;
        StopFrameClock();
        tree.Quit(exitCode);
    }

    private void ValidateLaunchGate()
    {
        if (!HasOption("enforce-launch-budget")) return;
        bool otherProbe = HasOption("cost-sweep") || HasOption("probe") || HasOption("walk") ||
            HasOption("budget-10ms") || HasOption("cloud-wall") || HasOption("trace-launch-callbacks") || HasOption("night") ||
            HasOption("cost-decisions") || HasOption("audio-probe") || HasOption("without-buoys");
        if (!HasOption("native-1440") || DisplayServer.GetName() == "headless" || HasOption("limit-60") ||
            HasOption("without-paint") || otherProbe || HasOption("first-helm") == HasOption("departure-only") ||
            (HasOption("departure-only") && !HasOption("squall")))
            throw new ArgumentException("The launch gate needs uncapped native 1440p Release departure-only or first-helm.");
    }

    private async Task RunPatrolReplay()
    {
        if (HasOption("obstacle-route"))
        {
            await RunObstacleReplay();
            return;
        }
        if (HasOption("audio-probe")) { await RunAudioProbe(); return; }
        bool walk = HasOption("walk");
        if (walk) await RunWalkingProbe();
        if (!walk || HasOption("probe")) await RunSailingReplay();
    }

    private async Task ClosePatrol()
    {
        DriveInput(Vector2.Zero);
        _audit?.Dispose();
        if (!GodotObject.IsInstanceValid(_game)) return;
        // Scene exit enqueues renderer cleanup. Drain that work while the managed runtime is still active.
        if (_profileViewport.IsValid) RenderingServer.ForceSync();
        _game.QueueFree();
        await NextFrame();
        if (_profileViewport.IsValid) RenderingServer.ForceSync();
    }

    private void StopFrameClock()
    {
        if (_tree == null) return;
        _tree.ProcessFrame -= _frameClock.Advance;
        _tree = null;
    }

    private async Task RunSailingReplay()
    {
        if (HasOption("offshore-probe"))
        {
            await RunOffshoreProbes();
            return;
        }
        if (HasOption("whirlpool-probe"))
        {
            await RunWhirlpoolProbes();
            return;
        }
        if (HasOption("rogue-wave-probe"))
        {
            await RunRogueWaveProbes();
            return;
        }
        if (HasOption("leviathan-probe"))
        {
            await RunLeviathanProbes();
            return;
        }
        if (HasOption("buoy-probe"))
        {
            Runtime.SetPlayerActive(true);
            await RunBuoyProbes();
            return;
        }
        await PrepareHelm();
        if (HasOption("first-helm"))
        {
            await SampleFirstHelm();
            return;
        }
        if (HasOption("cost-sweep"))
        {
            await RunCostSweep();
            return;
        }
        if (HasOption("cost-decisions"))
        {
            await RunLaunchCostPairs();
            return;
        }
        if (HasOption("probe"))
        {
            await RunProbes();
            return;
        }
        if (HasOption("buoys-kittiwake") || HasOption("buoys-legacy"))
        {
            await RunBakedBuoyRoute();
            return;
        }
        await RunOutbound();
        if (!HasOption("departure-only") && HasOption("round-trip")) await RunReturn();
    }

    private async Task SampleFirstHelm()
    {
        const double SampleSeconds = 10d;
        const double ActivateAtSeconds = 5d;
        const double ActivationWindowSeconds = 1d;
        if (HasOption("trace-launch-callbacks"))
            Report($"First helm input at engine {Time.GetTicksUsec()} us; canvas pipelines " +
                $"{Performance.GetMonitor(Performance.Monitor.PipelineCompilationsCanvas)}.");
        var start = Stopwatch.GetTimestamp();
        double firstThrust = -1d;
        double activatedAt = double.PositiveInfinity;
        double previous = 0d;
        double activationPeak = 0d;
        float peakSpeed = 0f;
        StartSampling();
        DriveInput(new(0f, 1f));
        while (Stopwatch.GetElapsedTime(start).TotalSeconds < SampleSeconds)
        {
            await NextFrame();
            RecordFrame();
            double elapsed = Stopwatch.GetElapsedTime(start).TotalSeconds;
            if (firstThrust < 0d && Boat.Telemetry.Throttle > 0f) firstThrust = elapsed;
            peakSpeed = Mathf.Max(peakSpeed, Boat.AheadThroughWaterSpeed);
            DriveInput(FirstHelmDrive(elapsed));
            if (previous >= activatedAt && previous < activatedAt + ActivationWindowSeconds)
                activationPeak = Math.Max(activationPeak, _frameMs[^1]);
            previous = elapsed;
            if (elapsed < ActivateAtSeconds || double.IsFinite(activatedAt)) continue;
            activatedAt = elapsed;
            ActivateFirstHelmDevices();
        }
        DriveInput(Vector2.Zero);
        string thrust = firstThrust >= 0d ? $"{firstThrust * 1000:F1} ms" : "unobserved";
        Report($"First helm input to propulsion {thrust}, peak speed {peakSpeed:F2} m/s, activation max {activationPeak:F2} ms.");
        PrintLeg("first_helm", (float)Stopwatch.GetElapsedTime(start).TotalSeconds, "wall-seconds");
        if (firstThrust < 0d || activationPeak <= 0d) throw new InvalidOperationException("The first helm probe did not execute its input sequence.");
    }

    private Vector2 FirstHelmDrive(double elapsed) => elapsed switch
    {
        < .85d => new(0f, 1f),
        < 3d => Vector2.Zero,
        < 3.5d => new(.25f, 0f),
        < 7d => Vector2.Zero,
        _ => new(0f, VoyagePatrol.LeverRate(Boat, 0f)),
    };

    private void ActivateFirstHelmDevices()
    {
        Boat.Panel.Activate(HelmButton.Wiper);
        Boat.Panel.Activate(HelmButton.Defrost);
        Boat.Panel.Activate(HelmButton.Searchlight);
    }

    private async Task OpenPatrol()
    {
        BeginReplaySetup();
        if (HasOption("budget-10ms") || HasOption("cloud-wall") || HasOption("sea-visibility")) ConfigureBudgetWindow();
        if (HasOption("audio-probe"))
        {
            GD.Seed(BudgetReplaySeed);
            if (HasOption("audio-only")) Root.Disable3D = true;
        }
        if (HasOption("native-1440")) Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        _game = GD.Load<PackedScene>(GamePath).Instantiate<Main>();
        _game.VoyageSavePath = ReplayOutputPath($"voyage-replay-{Guid.NewGuid():N}.json");
        if (HasOption("audio-probe") || HasOption("cloud-wall") || HasOption("sea-visibility") ||
            HasOption("enforce-launch-budget") || HasOption("cost-decisions") ||
            HasOption("release-balanced"))
            _game.GetNode<SettingsPanel>("SettingsPanel").ConfigPath = ReplayOutputPath($"voyage-replay-settings-{Guid.NewGuid():N}.cfg");
        _game.SuspendOnFocusLoss = false;
        if (HasOption("obstacle-route")) OpenObstaclePatrol();
        else Root.AddChild(_game);
        if (HasOption("without-buoys")) Runtime.SetBuoysForReplay(false);
        _streaming = Runtime.GetNode<VoyageStreaming>("Sectors");
        Root.Scaling3DScale = 1f;
        Root.Msaa3D = Viewport.Msaa.Msaa2X;
        DisplayServer.WindowSetVsyncMode(DisplayServer.VSyncMode.Disabled);
        if (DisplayServer.GetName() != "headless")
        {
            _profileViewport = Root.GetViewportRid();
            RenderingServer.ViewportSetMeasureRenderTime(_profileViewport, MeasuresFrameTimes);
        }
        Engine.MaxFps = HasOption("limit-60") ? TargetFramesPerSecond : 0;
        _game.Station.SetWeatherPreset(HasOption("squall") ? WeatherPreset.Squall : WeatherPreset.SeaBreeze);
        if (HasOption("budget-10ms")) ApplyBudgetQuality();
        if (HasOption("night") || HasOption("offshore-probe")) _game.Station.Clock.SetHour(22d);
        if (HasOption("without-paint")) _game.Paint.SetPaintEnabled(false);
        if (HasOption("audit") && MeasuresFrameTimes)
            _audit = new VoyageReplayAudit(_game, HasOption("trace-launch-callbacks"), HasOption("post-sky-timing"));
        await NextFrame();
        string frameLimit = Engine.MaxFps == 0 ? "uncapped" : $"{Engine.MaxFps} FPS cap";
        string gcMode = System.Runtime.GCSettings.IsServerGC ? "server GC" : "workstation GC";
        Report($"Voyage route at {Root.Size}, {_game.Station.Ocean.Preset}, {RenderingServer.GetCurrentRenderingDriverName()}, " +
            $"{RenderingServer.GetVideoAdapterName()}, {frameLimit}, {gcMode}.", clear: true);
        if (HasOption("budget-10ms")) ReportBudgetQuality();
        if (HasOption("native-1440") && DisplayServer.GetName() != "headless") ReportNativeLaunchQuality();
    }

    private void ReportNativeLaunchQuality()
    {
        var size = Root.GetTexture().GetSize();
        if (size != NativeLaunchSize || Root.Scaling3DScale != 1f || Root.Msaa3D != Viewport.Msaa.Msaa2X || OS.IsDebugBuild())
            throw new InvalidOperationException($"Expected a native {NativeLaunchSize} Release render with 2x MSAA. Got {size}, " +
                $"scale {Root.Scaling3DScale}, MSAA {Root.Msaa3D}, Debug {OS.IsDebugBuild()}.");
        var weather = _game.Station.Ocean;
        var surf = weather.Sea.GetNode<Surf>("Surf");
        var quality = RenderQuality.Current(Root, surf, _game.Station.BeaconSignal);
        bool fog = weather.GetNode<MaritimeLight>("MaritimeAir").Environment.VolumetricFogEnabled;
        bool paint = _game.Paint.PaintEnabled;
        Report($"Native release target {size}, scale={Root.Scaling3DScale}, {Root.Msaa3D}, HDR2D={Root.UseHdr2D}.");
        Report($"Shore spray={quality.ShoreSpray}, paint={paint}, volumetric fog={fog}/{quality.Fog}, " +
            $"sun filter={quality.SunShadows}, SSAO quality={quality.Occlusion}, offshore beam={quality.Offshore}.");
        if (HasOption("enforce-launch-budget") && (!paint || !fog || !Root.UseHdr2D || quality.ShoreSpray != Surf.SprayResolution.Full))
            throw new InvalidOperationException("The native launch gate requires default paint, fog, HDR 2D and full shore spray.");
    }

    private void ConfigureBudgetWindow()
    {
        GD.Seed(BudgetReplaySeed);
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.Borderless = true;
        Root.Size = ReplayTargetSize;
    }

    private void ApplyBudgetQuality()
    {
        if (_game.Station.Clock.SetHour(BudgetReplayHour) != Error.Ok)
            throw new InvalidOperationException("Cannot set the frame-budget replay daylight.");
        bool quick = HasOption("quick-75"), balanced = HasOption("release-balanced");
        if (HasOption("scale-75-only"))
        {
            if (quick || balanced) throw new ArgumentException("Choose one frame-budget quality variant.");
            Root.Scaling3DScale = BudgetRenderScale;
            return;
        }
        if (quick && balanced) throw new ArgumentException("Choose one frame-budget quality variant.");
        if (!quick && !balanced) return;
        var surf = _game.Station.Ocean.Sea.GetNode<Surf>("Surf");
        var beacon = _game.Station.BeaconSignal;
        var quality = RenderQuality.Current(Root, surf, beacon)
            .WithPreset(balanced ? RenderQualityPreset.Balanced : RenderQualityPreset.Performance);
        quality.Apply(Root, surf, beacon);
    }

    private void ReportBudgetQuality()
    {
        if (DisplayServer.GetName() != "headless" && Root.GetTexture().GetSize() != ReplayTargetSize)
            throw new InvalidOperationException($"Expected a {ReplayTargetSize} render target, got {Root.GetTexture().GetSize()}.");
        string quality = HasOption("release-balanced") ? "release-balanced" :
            HasOption("quick-75") ? "quick-75" : HasOption("scale-75-only") ? "scale-75-only" : "native";
        Report($"Frame budget: {Root.GetTexture().GetSize()}, scale={Root.Scaling3DScale}, {Root.Msaa3D}, " +
            $"HDR2D={Root.UseHdr2D}, debug={OS.IsDebugBuild()}, quality={quality}.");
    }

    private async Task PrepareHelm()
    {
        var boat = Runtime.Chart.HomeBerth.Boat;
        var harbour = new Vector2(boat.X, boat.Z);
        await WaitForHomePier(harbour);
        Runtime.SetPlayerActive(true);
        _game.Player.TakeHelm(Boat.Seat, Boat.Seat.GlobalRotation.Y, -0.10f);
        if (HasOption("departure-only") || HasOption("cost-sweep") || HasOption("budget-10ms") ||
            HasOption("audio-probe") || HasOption("cost-decisions"))
            await WarmHelm();
        Boat.Release();
        await NextFrame();
    }

    private async Task WarmHelm()
    {
        var weather = _game.Station.Ocean;
        float elapsed = 0f;
        while (elapsed < weather.TransitionSeconds + HelmSettlingSeconds)
        {
            await NextFrame();
            elapsed += (float)_game.GetProcessDeltaTime();
        }
        float rain = weather.RainRateAt(_game.Player.Lens.GlobalPosition);
        Report($"Helm warmed for {elapsed:F1} game-seconds at the berth. Rain {rain:F1} mm/h.");
    }

    private async Task RunOutbound()
    {
        await RunLeg("home_departure", new(-4f, 170f), OpenSeaArrival, DepartureTimeoutSeconds);
        if (HasOption("departure-only")) return;
        Vector3 outside = Runtime.Chart.Berths[1].Boat;
        await RunLeg("open_sea", new(12f, 1320f), OpenSeaArrival);
        await RunLeg("kittiwake_approach", new(outside.X, outside.Z - 4f), HarbourArrival);
    }

    private async Task RunReturn()
    {
        Vector3 away = Runtime.Chart.Berths[1].Boat;
        Boat.Tie(new(away.X - Runtime.Origin.X, Boat.GlobalPosition.Y, away.Z - Runtime.Origin.Y), Runtime.Chart.Berths[1].Yaw);
        Boat.Release();
        await RunLeg("kittiwake_departure", new(12f, 1320f), OpenSeaArrival);
        await RunLeg("open_sea_return", new(-4f, 170f), OpenSeaArrival);
        await RunLeg("home_approach", new(-3.75f, 41f), HarbourArrival);
    }

    private async Task RunLeg(string label, Vector2 target, float arrival, float timeout = SecondsPerLegLimit, float? steeringArrival = null)
    {
        StartSampling();
        var elapsed = 0f;
        while (BoatPoint().DistanceTo(target) > arrival)
        {
            if (elapsed > timeout)
            {
                PrintLeg(label + "_timeout", elapsed);
                throw LegTimeout(label, target);
            }
            DriveInput(ControlToward(target, steeringArrival ?? arrival));
            await NextFrame();
            elapsed += (float)_game.GetProcessDeltaTime();
            RecordFrame();
        }
        DriveInput(Vector2.Zero);
        PrintLeg(label, elapsed);
    }

    private TimeoutException LegTimeout(string leg, Vector2 target)
    {
        var point = BoatPoint();
        var telemetry = Boat.Telemetry;
        float depth = Runtime.Chart.DepthAt(point);
        if (!float.IsFinite(depth)) depth = _game.Station.Ocean.Sea.MeanVoyageDepthAt(point - Runtime.Origin);
        return new TimeoutException($"{leg}: {point} could not approach {target}. Velocity {Boat.VelocityXZ}, " +
            $"yaw {Boat.RotationDegrees.Y:F1}, rudder {telemetry.RudderAngle:F2}, gear {telemetry.Gear}, " +
            $"lever {telemetry.LeverPosition:F2}/{Boat.LeverDemand:F2}, throttle {telemetry.Throttle:F2}, " +
            $"grip {telemetry.PropellerGrip:F2}, shaft load {telemetry.ShaftLoad:F2}, flow {Boat.WakeInput.Flow}, " +
            $"engine {telemetry.EngineMode}, fault {Boat.HazardFault.Stage}, mooring {Boat.Mooring}, " +
            $"helm enabled {Runtime.AllowsHandInput}, mean depth {depth:F2}m.");
    }

    private async Task RunProbes()
    {
        await SampleStationaryView("watch_station_probe", new(-4f, 54f), Mathf.Pi);
        if (HasOption("look-ashore"))
            await SampleStationaryView("watch_station_ashore_probe", new(-4f, 110f), 0f);
        if (HasOption("home-only")) return;
        await SampleStationaryView("open_sea_probe", new(12f, 820f), Mathf.Pi);
        await SampleStationaryView("kittiwake_probe", new(7f, 1482f), Mathf.Pi);
    }

    private async Task RunCostSweep()
    {
        var weather = _game.Station.Ocean;
        var air = weather.GetNode<MaritimeLight>("MaritimeAir");
        var sea = weather.Sea;
        var clouds = MaritimeLight.RendererFor(air.Environment);
        var seaMaterial = (ShaderMaterial)sea.MaterialOverride;
        uint seaLayers = sea.Layers;
        int reflectionRegions = seaMaterial.GetShaderParameter("sea_reflection_region_count").AsInt32();
        bool volume = air.Environment.VolumetricFogEnabled;
        bool sunShadow = air.Sun.ShadowEnabled;
        bool rain = weather.Rain.Visible;
        bool paint = _game.Paint.PaintEnabled;
        bool cloud = clouds.Enabled;
        await CostView("baseline");
        await CostView("static_water_occlusion_off", on =>
            seaMaterial.SetShaderParameter("sea_reflection_region_count", on ? reflectionRegions : 0));
        await CostView("sea_mesh_off", on => sea.Layers = on ? seaLayers : 0);
        await CostView("rain_off", on => weather.Rain.Visible = on && rain);
        await CostView("paint_off", on => _game.Paint.SetPaintEnabled(on && paint));
        await CostView("clouds_off", on => clouds.Enabled = on && cloud);
        await CostView("volumetric_fog_off", on => air.Environment.VolumetricFogEnabled = on && volume);
        await CostView("sun_shadows_off", on => air.Sun.ShadowEnabled = on && sunShadow);
        await CostView("baseline_repeat");
    }

    private async Task CostView(string label, Action<bool> toggle = null)
    {
        toggle?.Invoke(false);
        try
        {
            await SampleStationaryView(label, new(-4f, 54f), Mathf.Pi, CostProbeFrames);
        }
        finally { toggle?.Invoke(true); }
    }

    private async Task SampleStationaryView(string label, Vector2 point, float yaw, int samples = ProbeSampleFrames, Action onSampling = null)
    {
        var local = point - Runtime.Origin;
        float height = _game.Station.SeaHeightAt(local);
        Boat.Tie(new(local.X, height, local.Y), yaw);
        _game.Player.TakeHelm(Boat.Seat, yaw, -0.10f);
        for (int i = 0; i < ProbeWarmupFrames; i++) await NextFrame();
        if (HasOption("budget-10ms")) Report($"{label} eye: {_game.Player.Lens.GlobalTransform}.");
        StartSampling();
        onSampling?.Invoke();
        long started = Stopwatch.GetTimestamp();
        for (int i = 0; i < samples; i++)
        {
            await NextFrame();
            RecordFrame();
        }
        PrintLeg(label, (float)Stopwatch.GetElapsedTime(started).TotalSeconds);
    }

    private async Task RunWalkingProbe()
    {
        Runtime.SetPlayerActive(true);
        for (int i = 0; i < ProbeWarmupFrames; i++) await NextFrame();
        Vector3 start = _game.Player.GlobalPosition;
        float travel = 0f;
        float elapsed = 0f;
        StartSampling();
        while (elapsed < MinimumWalkSeconds || _frameMs.Count < ProbeSampleFrames)
        {
            float direction = (int)(elapsed / WalkDirectionSeconds) % 2 == 0 ? -1f : 1f;
            DriveInput(new(direction, 0f));
            await NextFrame();
            travel = Mathf.Max(travel, start.DistanceTo(_game.Player.GlobalPosition));
            elapsed += (float)_game.GetProcessDeltaTime();
            RecordFrame();
        }
        DriveInput(Vector2.Zero);
        Report($"Main island walking displacement: {travel:F2} m from {start}.");
        if (travel < MinimumWalkTravelMeters) throw new InvalidOperationException("The main island walking probe did not move the player.");
        PrintLeg("watch_station_walk", elapsed);
    }

    private void StartSampling()
    {
        _frameMs.Clear();
        _gpuMs.Clear();
        _renderCpuMs.Clear();
        _streamPeakMs = 0d;
        _peakVideoMib = _peakProcessMib = 0d;
        _lastFrame = Stopwatch.GetTimestamp();
        _audit?.Reset(_lastFrame);
    }

    private enum SailingTarget { Waypoint, Berth }

    private Vector2 ControlToward(Vector2 target, float arrival, SailingTarget kind = SailingTarget.Waypoint)
    {
        Vector2 offset = target - BoatPoint();
        float desired = Mathf.Atan2(-offset.X, -offset.Y);
        float headingError = Mathf.AngleDifference(Boat.GlobalRotation.Y, desired);
        float steering = Mathf.Clamp(-headingError / RudderRange, -1f, 1f);
        float distance = offset.Length();
        if (Mathf.Abs(headingError) > Mathf.Pi * 0.3f) return new(steering, VoyagePatrol.LeverRate(Boat, MinimumThrottle));
        float speed = Mathf.Clamp((distance - arrival) * .24f, .75f, BoatDrive.CruiseMetersPerSecond);
        float throttle = arrival == OpenSeaArrival ? 1f : BoatDrive.ThrottleForSpeed(speed);
        // A passage waypoint can lie beyond the last of the boat's momentum in the mechanical detent.
        if (kind == SailingTarget.Waypoint) throttle = Mathf.Max(MinimumWaypointLever, throttle);
        return new(steering, VoyagePatrol.LeverRate(Boat, throttle));
    }

    private Vector2 BoatPoint() => new(Boat.GlobalPosition.X + Runtime.Origin.X, Boat.GlobalPosition.Z + Runtime.Origin.Y);

    private static void DriveInput(Vector2 control)
    {
        // The digital input path treats every nonzero correction as full travel.
        VoyagePatrol.SetMovement(new(control.X, -control.Y));
    }

    private void RecordFrame()
    {
        long now = Stopwatch.GetTimestamp();
        _audit?.Capture(now, _profileViewport);
        _frameMs.Add(Stopwatch.GetElapsedTime(_lastFrame, now).TotalMilliseconds);
        _lastFrame = now;
        _streamPeakMs = Math.Max(_streamPeakMs, _streaming.Metrics.MainThreadMillis);
        if (_profileViewport.IsValid)
        {
            _gpuMs.Add(RenderingServer.ViewportGetMeasuredRenderTimeGpu(_profileViewport));
            _renderCpuMs.Add(RenderingServer.ViewportGetMeasuredRenderTimeCpu(_profileViewport));
        }
        if (_frameMs.Count % 120 != 1) return;
        _peakProcessMib = Math.Max(_peakProcessMib, System.Environment.WorkingSet / BytesPerMib);
        _peakVideoMib = Math.Max(_peakVideoMib, Performance.GetMonitor(Performance.Monitor.RenderVideoMemUsed) / BytesPerMib);
    }

    private void PrintLeg(string label, float elapsed, string clock = "game-seconds")
    {
        if (_frameMs.Count == 0) throw new InvalidOperationException($"{label} recorded no frames.");
        _frameMs.Sort();
        _gpuMs.Sort();
        _renderCpuMs.Sort();
        int overBudget = _frameMs.Count - 1 - _frameMs.FindLastIndex(static ms => ms <= FrameBudget60HzMs);
        Report($"{label}: {_frameMs.Count} frames / {elapsed:F1} {clock}, " +
            $"p50={Percentile(_frameMs, 0.50):F2} p95={Percentile(_frameMs, 0.95):F2} p99={Percentile(_frameMs, 0.99):F2} " +
            $"max={_frameMs[^1]:F2}, above 60 Hz budget={overBudget}/{_frameMs.Count}, GPU p95={Percentile(_gpuMs, 0.95):F2}, " +
            $"render CPU p95={Percentile(_renderCpuMs, 0.95):F2}, " +
            $"stream max={_streamPeakMs:F2} ms, process peak={_peakProcessMib:F0} MiB, video peak={_peakVideoMib:F0} MiB, " +
            $"installed peak={_streaming.PeakInstalled}, origin={Runtime.Origin}, point={BoatPoint()}.");
        if (HasOption("budget-10ms"))
            Report($"{label}: above 10 ms={_frameMs.Count - 1 - _frameMs.FindLastIndex(static ms => ms <= FrameBudget100HzMs)}/{_frameMs.Count}.");
        ReportStreaming();
        _audit?.Write(ReplayOutputPath($"voyage-audit-{label}.csv"));
        if (HasOption("capture-reference")) CaptureReplayReference(label);
        if (HasOption("enforce-launch-budget")) CheckLaunchBudget(label);
    }

    private void CheckLaunchBudget(string label)
    {
        double limit = label == "first_helm" ? LaunchFirstHelmBudgetMs : LaunchDepartureBudgetMs;
        double measured = label == "first_helm" ? _frameMs[^1] : Percentile(_frameMs, 0.99);
        if (measured > limit)
            throw new InvalidOperationException($"{label} exceeded the launch gate by {measured - limit:F2} ms ({measured:F2} > {limit:F2}).");
    }

    private void ReportStreaming()
    {
        var stream = _streaming.Metrics;
        Report($"Sectors: tracked={stream.TrackedSlots}, proxies={stream.SelectedProxies}, " +
            $"LRU entries={stream.Cached}, hits={stream.CacheHits}, misses={stream.CacheMisses}, evictions={stream.CacheEvictions}, " +
            $"stage={stream.PeakStageMillis:F2}, install={stream.PeakInstallMillis:F2}, release={stream.PeakReleaseMillis:F2} ms max.");
    }

    private static double Percentile(List<double> data, double fraction) =>
        data.Count == 0 ? 0d : data[(int)Math.Ceiling(fraction * data.Count) - 1];

    private ProcessFrameClock NextFrame() => _frameClock;

    private sealed class ProcessFrameClock : INotifyCompletion
    {
        private Action _pending;

        public ProcessFrameClock GetAwaiter() => this;
        public bool IsCompleted => false;
        public void GetResult() { }

        public void OnCompleted(Action continuation)
        {
            if (_pending != null) throw new InvalidOperationException("Only one replay step can wait for the next frame.");
            _pending = continuation;
        }

        public void Advance()
        {
            var next = _pending;
            _pending = null;
            next?.Invoke();
        }
    }
    private static bool HasOption(string option) => Array.IndexOf(OS.GetCmdlineUserArgs(), option) >= 0;

    private static void Report(string message, bool clear = false)
    {
        GD.Print(message);
        string reportFile = ReplayOutputPath(MeasuresFrameTimes ? MetricsFile :
            IsWallMotion ? "cloud-wall-motion.log" : IsWallStudy ? "cloud-wall-study.log" : "cloud-wall-visual.log");
        bool append = !clear && FileAccess.FileExists(reportFile);
        using var output = FileAccess.Open(reportFile, append ? FileAccess.ModeFlags.ReadWrite : FileAccess.ModeFlags.Write)
            ?? throw new System.IO.IOException($"Cannot open the voyage report {reportFile}: {FileAccess.GetOpenError()}.");
        if (append) output.SeekEnd();
        output.StoreLine(message);
    }
}
