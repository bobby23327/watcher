using Godot;
using System;
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;

public partial class CloudRenderReplay : AsyncSceneTest
{
    private enum Shot
    {
        FairDeck, LowSun, SquallDeck, Mammatus, Supercell, CameraCut, Rails,
        WallFront, WallTower, WallGrazing, WallExit, WallBelly, WallInterior, WallFlash, WallPulse, WallOverlapPulse,
        WallNightSeam, WallCloudTransition,
    }
    private enum CaptureMode { All, Timing, Images, Horizon, Discharge, Stability }
    private enum HorizonFilter { Unpainted, Everyday, Landscape }
    private enum HorizonMotion { Wind, Turn }

    private const int WarmupFrames = 48;
    private const int TimingFrames = 120;
    private const int WallPairFrames = 360;
    private const int DrainFrames = 20;
    private const int ImageSettleFrames = 8;
    private const int RailPhases = 8;
    private const float RailDepth = 12f;
    private const float CameraFov = 74f;
    private const int HorizonFrames = 36;
    private const float HorizonFov = 40f;
    private const float TurnRadiansPerFrame = 0.00045f;
    private const float SimulationSecondsPerFrame = 1f / 60f;
    private const float ReplayCloudClock = 9f;
    private const float WallAnimationSeconds = 125f;
    private const float WallBellyMotionSeconds = 12f;
    private static readonly Vector2I FrameSize = new(1920, 1080);
    private static readonly Rect2I HorizonCrop = new(448, 454, 1024, 176);
    private static readonly Vector3 HorizonHeading = new(0.20f, 0.088f, -1f);
    private static readonly Vector2 ReplayCloudDrift = new(0.76f, -1.13f);
    private static readonly Vector2 HorizonWindKmPerSecond = new(0.013f, 0.004f);
    private static readonly Vector3 ShoreEye = new(0f, 27f, 0f);
    private static readonly Vector3 Noon = new Vector3(0.28f, 0.67f, -0.68f).Normalized();
    private static readonly Vector3 NightSun = new(0f, -0.60f, -0.80f);
    private static readonly Vector4 NightWallVisibility = new(0.003f, 0.008f, 0.022f, 0.128f);
    private static readonly Vector4 DayWallVisibility = new(0.33f, 0.42f, 0.50f, 0.128f);
    private static readonly Vector3 NearHorizonSun = new Vector3(0.38f, 0.089f, -0.92f).Normalized();
    private SubViewport _view;
    private MaritimeLight _air;
    private Camera3D _camera;
    private Node3D _rails;
    private CloudRenderEffect _clouds;
    private CloudReplayTimestamps _timestamps;
    private string _output;

    protected override async Task RunTest()
    {
        var args = OS.GetCmdlineUserArgs();
        if (args.Length is < 1 or > 3)
            throw new ArgumentException("Use -- <output directory> [all|timing|images|horizon|discharge|stability] [case].");
        var mode = args.Length == 1 ? CaptureMode.All : Enum.Parse<CaptureMode>(args[1], true);
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        _output = Path.GetFullPath(args[0]);
        Directory.CreateDirectory(_output);
        _timestamps = new(RenderingServer.GetRenderingDevice() ?? throw new NotSupportedException("Cloud replay needs Forward+."));
        Setup();
        WriteReplaySettings();
        if (mode == CaptureMode.Discharge) await CaptureDischargeLayers();
        else if (mode == CaptureMode.Horizon) await ReplayHorizon(args);
        else if (mode == CaptureMode.Stability) await CaptureStability(args);
        else if (mode == CaptureMode.Timing && args.Length == 3 && args[2].Equals("wall-pair", StringComparison.OrdinalIgnoreCase))
            await MeasureWallPair();
        else foreach (var shot in SelectShots(args))
        {
            await Prepare(shot);
            if (mode != CaptureMode.Timing) await ReadImages(shot);
            if (mode != CaptureMode.Images) await Measure(shot);
        }
        Quit();
    }

    private static Shot[] SelectShots(string[] args)
    {
        if (args.Length < 3)
            return [Shot.FairDeck, Shot.LowSun, Shot.SquallDeck, Shot.Mammatus, Shot.Supercell, Shot.CameraCut, Shot.Rails];
        if (string.Equals(args[2], "wall", StringComparison.OrdinalIgnoreCase))
            return [Shot.WallFront, Shot.WallTower, Shot.WallGrazing, Shot.WallExit, Shot.WallBelly, Shot.WallInterior, Shot.WallFlash];
        if (string.Equals(args[2], "wall-visibility", StringComparison.OrdinalIgnoreCase))
            return [Shot.WallNightSeam, Shot.WallCloudTransition];
        return SelectCases<Shot>(args);
    }

    private static T[] SelectCases<T>(string[] args) where T : struct, Enum
    {
        if (args.Length < 3) return Enum.GetValues<T>();
        var selected = Enum.Parse<T>(args[2], true);
        if (!Enum.IsDefined(selected)) throw new ArgumentOutOfRangeException(nameof(args));
        return [selected];
    }

    private void Setup()
    {
        Root.Size = new(384, 216);
        _view = new() { Size = FrameSize, OwnWorld3D = true, UseHdr2D = true, Msaa3D = Viewport.Msaa.Msaa2X,
            Scaling3DScale = 1f,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always, PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off };
        Root.AddChild(_view);
        _camera = new() { Current = true, Fov = CameraFov, Far = 8000f };
        _view.AddChild(_camera);
        _air = GD.Load<PackedScene>("res://world/weather/sky.tscn").Instantiate<MaritimeLight>();
        _view.AddChild(_air);
        _air.Environment.FogEnabled = false;
        _air.Environment.GlowEnabled = false;
        _air.Environment.AdjustmentEnabled = false;
        _air.Environment.TonemapMode = Godot.Environment.ToneMapper.Linear;
        _air.CameraAttributes = null;
        _clouds = MaritimeLight.RendererFor(_air.Environment)
            ?? throw new InvalidOperationException("The replay sky did not install the cloud compositor.");
        _rails = BuildRails();
        _view.AddChild(_rails);
        GD.Print($"Cloud replay {FrameSize.X}×{FrameSize.Y}, {_view.Msaa3D}, {RenderingServer.GetVideoAdapterName()}.");
    }

    private void WriteReplaySettings()
    {
        var settings = new
        {
            width = _view.Size.X, height = _view.Size.Y, renderScale = _view.Scaling3DScale, msaa = _view.Msaa3D.ToString(),
            gpu = RenderingServer.GetVideoAdapterName(), gpuApi = RenderingServer.GetVideoAdapterApiVersion(),
            driver = RenderingServer.GetCurrentRenderingDriverName().ToString(),
            renderer = RenderingServer.GetCurrentRenderingMethod().ToString(),
            godot = Engine.GetVersionInfo()["string"].AsString(),
            vsync = DisplayServer.WindowGetVsyncMode(Root.GetWindowId()).ToString(),
            warmupFrames = WarmupFrames, timingFrames = TimingFrames,
        };
        File.WriteAllText(Path.Combine(_output, "replay.json"), JsonSerializer.Serialize(settings));
    }

    private async Task Prepare(Shot shot, bool wallEnabled = true)
    {
        ConfigureWeather(shot);
        if (!wallEnabled) _air.Clouds.SetShaderParameter("cloud_wall_front", Vector4.Zero);
        _rails.Visible = shot == Shot.Rails;
        Pose(shot, 0);
        _clouds.Invalidate();
        await WaitFrames(WarmupFrames);
    }

    private void ConfigureWeather(Shot shot)
    {
        var sky = _air.Clouds;
        bool cell = shot is Shot.Supercell or Shot.CameraCut;
        sky.SetShaderParameter("solar_direction", shot switch
        {
            Shot.LowSun => NearHorizonSun,
            Shot.WallNightSeam => NightSun,
            _ => Noon,
        });
        sky.SetShaderParameter("maritime_visibility_profile", shot switch
        {
            Shot.WallNightSeam => NightWallVisibility,
            Shot.WallCloudTransition => DayWallVisibility,
            _ => Vector4.Zero,
        });
        sky.SetShaderParameter("squall", shot is Shot.LowSun or Shot.SquallDeck ? 0.82f : cell ? 0.35f : 0f);
        sky.SetShaderParameter("cloud_clock", ReplayCloudClock);
        sky.SetShaderParameter("storm_flash_count", 0);
        sky.SetShaderParameter("compact_cell", false);
        sky.SetShaderParameter("cloud_drift", ReplayCloudDrift);
        sky.SetShaderParameter("storm_cell", cell ? new Vector4(3f, -23f, 1f, 11f) : Vector4.Zero);
        sky.SetShaderParameter("cell_axis", new Vector2(0.8f, -0.6f));
        sky.SetShaderParameter("mammatus_cover", shot == Shot.Mammatus ? 1f : 0f);
        if (shot == Shot.Mammatus) _air.UpdatePouches(ReplayCloudClock);
        ConfigureWall(sky, shot);
    }

    private static void ConfigureWall(ShaderMaterial sky, Shot shot)
    {
        float depthKm = shot switch
        {
            Shot.WallFront or Shot.WallCloudTransition => -2.2f,
            Shot.WallTower or Shot.WallNightSeam => -8f,
            Shot.WallOverlapPulse => -2.9f,
            Shot.WallGrazing => -0.2f,
            Shot.WallExit => 0.03f,
            Shot.WallBelly => 1.6f,
            Shot.WallInterior or Shot.WallFlash or Shot.WallPulse => 4f,
            _ => 0f,
        };
        sky.SetShaderParameter("cloud_wall_front", depthKm != 0f ? new Vector4(0, 1, depthKm, 1) : Vector4.Zero);
        SetWallAnimation(sky, WallAnimationSeconds);
        sky.SetShaderParameter("lightning", shot is Shot.WallFlash or Shot.WallPulse ? 0.85f : 0f);
        if (shot == Shot.WallOverlapPulse)
        {
            sky.SetShaderParameter("compact_cell", true);
            sky.SetShaderParameter("storm_cell", new Vector4(1.15f, -2.65f, 1f, 17f));
            sky.SetShaderParameter("storm_flash_count", 1);
            sky.SetShaderParameter("storm_flash_sources", new Vector4[] { new(1.25f, 1.6f, -2.7f, 1.4f), default, default, default, default });
            sky.SetShaderParameter("storm_flash_energy", new float[] { 0.62f, 0f, 0f, 0f, 0f });
            sky.SetShaderParameter("lightning_cloud_km", new Vector3(-0.15f, 1.8f, -4.1f));
            sky.SetShaderParameter("lightning_radius_km", 2.1f);
            return;
        }
        if (shot is not (Shot.WallFlash or Shot.WallPulse)) return;
        sky.SetShaderParameter("lightning_cloud_km", new Vector3(0.4f, 0.82f, -1.4f));
        sky.SetShaderParameter("lightning_radius_km", 2.8f);
    }

    private static void SetWallAnimation(ShaderMaterial sky, float seconds) =>
        sky.SetShaderParameter("cloud_wall_motion", new Vector4(0, 0, seconds, 0.23f));

    private async Task ReplayHorizon(string[] args)
    {
        _rails.Visible = false;
        _camera.Fov = HorizonFov;
        _camera.LookAtFromPosition(ShoreEye, ShoreEye + HorizonHeading, Vector3.Up);
        var basis = _camera.Basis;
        var metadata = new { width = FrameSize.X, height = FrameSize.Y, fov = HorizonFov, frames = HorizonFrames,
            turn = TurnRadiansPerFrame, x = HorizonCrop.Position.X, y = HorizonCrop.Position.Y,
            cropWidth = HorizonCrop.Size.X, cropHeight = HorizonCrop.Size.Y };
        File.WriteAllText(Path.Combine(_output, "horizon.json"), JsonSerializer.Serialize(metadata));
        foreach (var filter in SelectCases<HorizonFilter>(args)) await CaptureHorizonFilter(filter, basis);
    }

    private async Task CaptureHorizonFilter(HorizonFilter filter, Basis basis)
    {
        var previous = _air.Compositor;
        using var profile = new OilPaintProfile();
        using var paint = new OilPaintEffect();
        using var layered = new Compositor { CompositorEffects = [.. previous.CompositorEffects, paint] };
        if (filter != HorizonFilter.Unpainted)
        {
            profile.ApplyPreset(filter == HorizonFilter.Everyday ? OilPaintProfile.Preset.Everyday : OilPaintProfile.Preset.Landscape);
            paint.Apply(profile, 0f);
            _air.Compositor = layered;
        }
        try
        {
            string folder = Path.Combine(_output, filter.ToString());
            Directory.CreateDirectory(folder);
            foreach (var motion in Enum.GetValues<HorizonMotion>()) await CaptureHorizonMotion(folder, motion, basis);
        }
        finally
        {
            _air.Compositor = previous;
            paint.ReleaseOnRenderThread();
        }
    }

    private async Task CaptureHorizonMotion(string folder, HorizonMotion motion, Basis basis)
    {
        ConfigureWeather(Shot.FairDeck);
        _camera.Basis = basis;
        _camera.ForceUpdateTransform();
        _clouds.Invalidate();
        await WaitFrames(WarmupFrames);
        for (int frame = 0; frame < HorizonFrames; frame++)
        {
            PoseHorizon(motion, basis, frame);
            await DrawFrame();
            using var image = ReadLinearImage();
            using var crop = image.GetRegion(HorizonCrop);
            crop.Convert(Image.Format.Rgbaf);
            File.WriteAllBytes(Path.Combine(folder, $"{motion}-{frame:D2}.rgba32f"), crop.GetData());
            if (frame == 0) WritePreview(image, Path.Combine(folder, motion + ".png"));
        }
    }

    private void PoseHorizon(HorizonMotion motion, Basis basis, int frame)
    {
        if (motion == HorizonMotion.Turn)
        {
            _camera.Basis = basis * new Basis(Vector3.Up, frame * TurnRadiansPerFrame);
            _camera.ForceUpdateTransform();
            return;
        }
        float seconds = frame * SimulationSecondsPerFrame;
        _air.Clouds.SetShaderParameter("cloud_clock", ReplayCloudClock + seconds);
        _air.Clouds.SetShaderParameter("cloud_drift", ReplayCloudDrift + seconds * HorizonWindKmPerSecond);
    }

    private void Pose(Shot shot, int index)
    {
        if (shot is Shot.WallPulse or Shot.WallOverlapPulse) _air.Clouds.SetShaderParameter("lightning", index % 2 == 0 ? 0.48f : 0.85f);
        var eye = ReplayEye(shot, index);
        Vector3 heading = shot switch
        {
            Shot.FairDeck or Shot.Rails => new(0.20f, 0.85f, -1f),
            Shot.LowSun => new(0.39f, 0.16f, -1f),
            Shot.SquallDeck => new(-0.15f, 0.46f, -1f),
            Shot.Mammatus => new(0.20f, 0.66f, -1f),
            Shot.WallTower => new(0f, 2.05f, -1f),
            Shot.WallGrazing => new(1f, 0.07f, -0.09f),
            Shot.WallNightSeam => new(1f, 0.022f, -0.32f),
            Shot.WallCloudTransition => new(1f, 0.17f, -0.28f),
            Shot.WallExit => new(0.02f, 0.16f, 1f),
            Shot.WallBelly => new(0.28f, 0.41f, -1f),
            Shot.WallFront or Shot.WallInterior or Shot.WallFlash or Shot.WallPulse or Shot.WallOverlapPulse => new(0.12f, 0.18f, -1f),
            _ => new(0.14f, 0.26f, -1f),
        };
        _camera.Fov = shot == Shot.WallTower ? 42f : CameraFov;
        _camera.LookAtFromPosition(eye, eye + heading, Vector3.Up);
        _camera.ForceUpdateTransform();
        if (shot != Shot.Rails) return;
        float phase = (index % RailPhases) / (float)RailPhases;
        _rails.GlobalTransform = _camera.GlobalTransform * new Transform3D(Basis.Identity,
            new Vector3(PixelAtRails() * phase * 3f, PixelAtRails() * phase, -RailDepth));
    }

    private static Vector3 ReplayEye(Shot shot, int index) => shot switch
    {
        Shot.CameraCut => ShoreEye + Vector3.Right * (index % 2 * 120f),
        Shot.WallGrazing => new Vector3(index * 0.2f, 2.4f, 0f),
        Shot.WallTower or Shot.WallExit or Shot.WallBelly => new Vector3(0f, 6.5f, 0f),
        _ => ShoreEye,
    };

    private static float PixelAtRails() => 2f * RailDepth * Mathf.Tan(Mathf.DegToRad(CameraFov / 2f)) / FrameSize.Y;

    private static Node3D BuildRails()
    {
        const int railCount = 13;
        var rails = new Node3D();
        var dark = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = Colors.Black };
        for (int index = 0; index < railCount; index++)
        {
            float width = PixelAtRails() * (0.6f + 0.28f * index);
            var bar = new MeshInstance3D { Mesh = new QuadMesh { Size = new(width, 6.4f) }, MaterialOverride = dark,
                Position = new Vector3((index - railCount / 2) * 0.78f, 0f, 0f),
                Rotation = new Vector3(0f, 0f, (index - railCount / 2) * 0.075f),
                CastShadow = GeometryInstance3D.ShadowCastingSetting.Off };
            rails.AddChild(bar);
        }
        return rails;
    }

    private async Task MeasureWallPair()
    {
        (string Label, bool Enabled)[] rounds = [("A1", false), ("B1", true), ("B2", true), ("A2", false)];
        foreach (var round in rounds)
        {
            await Prepare(Shot.WallGrazing, round.Enabled);
            await Measure(Shot.WallGrazing, WallPairFrames, $"WallGrazing-{round.Label}");
        }
    }

    private async Task Measure(Shot shot, int frames = TimingFrames, string label = null)
    {
        _timestamps.Begin();
        _clouds.CaptureGpuTimings = true;
        try
        {
            for (int index = 0; index < frames; index++)
            {
                Pose(shot, index + 1);
                await DrawFrame();
                _timestamps.Poll();
            }
        }
        finally { _clouds.CaptureGpuTimings = false; }
        for (int index = 0; index < DrainFrames; index++)
        {
            await DrawFrame();
            _timestamps.Poll();
        }
        await ToSignal(this, SignalName.ProcessFrame);
        _timestamps.Save(Path.Combine(_output, (label ?? shot.ToString()) + ".csv"), frames,
            shot switch
            {
                Shot.CameraCut => CloudReplayTimestamps.HistoryExpectation.CameraCut,
                Shot.WallPulse or Shot.WallOverlapPulse => CloudReplayTimestamps.HistoryExpectation.ChangingDischarge,
                _ => CloudReplayTimestamps.HistoryExpectation.Steady,
            });
    }

    private async Task ReadImages(Shot shot)
    {
        if (shot == Shot.CameraCut) return;
        if (shot != Shot.Rails)
        {
            await SaveImage(shot.ToString());
            if (shot == Shot.WallBelly) await CaptureWallBellyMotion();
            return;
        }
        await CaptureRailPhases(shot, "rails");
        _clouds.Enabled = false;
        await CaptureRailPhases(shot, "mask");
        _rails.Visible = false;
        await SaveImage("sky-open");
        _clouds.Enabled = true;
        await WaitFrames(ImageSettleFrames);
        await SaveImage("rails-open");
        _rails.Visible = true;
        Pose(shot, 0);
        await WaitFrames(ImageSettleFrames);
    }

    private async Task CaptureWallBellyMotion()
    {
        SetWallAnimation(_air.Clouds, WallAnimationSeconds + WallBellyMotionSeconds);
        _clouds.Invalidate();
        await WaitFrames(ImageSettleFrames);
        await SaveImage("WallBellyLater");
        SetWallAnimation(_air.Clouds, WallAnimationSeconds);
        _clouds.Invalidate();
        await WaitFrames(WarmupFrames);
    }

    private async Task CaptureRailPhases(Shot shot, string name)
    {
        for (int phase = 0; phase < RailPhases; phase++)
        {
            Pose(shot, phase);
            await SaveImage($"{name}-{phase}");
        }
    }

    private async Task SaveImage(string name)
    {
        await DrawFrame();
        using var image = ReadLinearImage();
        image.Convert(Image.Format.Rgbaf);
        File.WriteAllBytes(Path.Combine(_output, name + ".rgba32f"), image.GetData());
        if (Enum.TryParse<Shot>(name, out _) || name is "rails-0" or "WallBellyLater")
            WritePreview(image, Path.Combine(_output, name + ".png"));
    }

    private Image ReadLinearImage()
    {
        var image = _view.GetTexture().GetImage();
        if (image.GetSize() == _view.Size && image.GetFormat() is Image.Format.Rgbh or Image.Format.Rgbah) return image;
        using (image) throw new InvalidOperationException($"Cloud replay expected a {_view.Size} linear floating point target, got " +
            $"{image.GetSize()} {image.GetFormat()}.");
    }

    private static void WritePreview(Image image, string path)
    {
        image.Resize(960, 540, Image.Interpolation.Lanczos);
        image.Convert(Image.Format.Rgba8);
        image.LinearToSrgb();
        Error error = image.SavePng(path);
        if (error != Error.Ok) throw new IOException($"Cannot write cloud preview {path}: {error}.");
    }
    private async Task WaitFrames(int count)
    {
        for (int index = 0; index < count; index++) await DrawFrame();
    }

    private async Task DrawFrame() => await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
}
