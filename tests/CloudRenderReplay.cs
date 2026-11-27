using Godot;
using System;
using System.IO;
using System.Threading.Tasks;

public partial class CloudRenderReplay : AsyncSceneTest
{
    private enum Shot { FairDeck, LowSun, SquallDeck, Mammatus, Supercell, CameraCut, Rails }
    private enum CaptureMode { All, Timing, Images }

    private const int WarmupFrames = 48;
    private const int TimingFrames = 120;
    private const int DrainFrames = 20;
    private const int ImageSettleFrames = 8;
    private const int RailPhases = 8;
    private const float RailDepth = 12f;
    private const float CameraFov = 74f;
    private static readonly Vector2I FrameSize = new(1920, 1080);
    private static readonly Vector3 ShoreEye = new(0f, 27f, 0f);
    private static readonly Vector3 Noon = new Vector3(0.28f, 0.67f, -0.68f).Normalized();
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
        if (args.Length is < 1 or > 3) throw new ArgumentException("Use -- <output directory> [all|timing|images] [shot].");
        var mode = args.Length == 1 ? CaptureMode.All : Enum.Parse<CaptureMode>(args[1], true);
        if (!Enum.IsDefined(mode)) throw new ArgumentOutOfRangeException(nameof(mode));
        _output = Path.GetFullPath(args[0]);
        Directory.CreateDirectory(_output);
        _timestamps = new(RenderingServer.GetRenderingDevice() ?? throw new NotSupportedException("Cloud replay needs Forward+."));
        Setup();
        foreach (var shot in SelectedShots(args))
        {
            await Prepare(shot);
            if (mode != CaptureMode.Timing) await ReadImages(shot);
            if (mode != CaptureMode.Images) await Measure(shot);
        }
        Quit();
    }

    private static Shot[] SelectedShots(string[] args)
    {
        if (args.Length < 3) return Enum.GetValues<Shot>();
        var selected = Enum.Parse<Shot>(args[2], true);
        if (!Enum.IsDefined(selected)) throw new ArgumentOutOfRangeException(nameof(args));
        return [selected];
    }

    private void Setup()
    {
        Root.Size = new(384, 216);
        _view = new() { Size = FrameSize, OwnWorld3D = true, UseHdr2D = true, Msaa3D = Viewport.Msaa.Msaa2X,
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

    private async Task Prepare(Shot shot)
    {
        var sky = _air.Clouds;
        bool cell = shot is Shot.Supercell or Shot.CameraCut;
        sky.SetShaderParameter("solar_direction", shot == Shot.LowSun ? NearHorizonSun : Noon);
        sky.SetShaderParameter("squall", shot is Shot.LowSun or Shot.SquallDeck ? 0.82f : cell ? 0.35f : 0f);
        sky.SetShaderParameter("cloud_clock", 9f);
        sky.SetShaderParameter("cloud_drift", new Vector2(0.76f, -1.13f));
        sky.SetShaderParameter("storm_cell", cell ? new Vector4(3f, -23f, 1f, 11f) : Vector4.Zero);
        sky.SetShaderParameter("cell_axis", new Vector2(0.8f, -0.6f));
        sky.SetShaderParameter("mammatus_cover", shot == Shot.Mammatus ? 1f : 0f);
        if (shot == Shot.Mammatus) _air.UpdatePouches(9f);
        _rails.Visible = shot == Shot.Rails;
        Pose(shot, 0);
        _clouds.Invalidate();
        await WaitFrames(WarmupFrames);
    }

    private void Pose(Shot shot, int index)
    {
        var eye = shot == Shot.CameraCut ? ShoreEye + Vector3.Right * (index % 2 * 120f) : ShoreEye;
        Vector3 heading = shot switch
        {
            Shot.FairDeck or Shot.Rails => new(0.20f, 0.85f, -1f),
            Shot.LowSun => new(0.39f, 0.16f, -1f),
            Shot.SquallDeck => new(-0.15f, 0.46f, -1f),
            Shot.Mammatus => new(0.20f, 0.66f, -1f),
            _ => new(0.14f, 0.26f, -1f),
        };
        _camera.LookAtFromPosition(eye, eye + heading, Vector3.Up);
        _camera.ForceUpdateTransform();
        if (shot != Shot.Rails) return;
        float phase = (index % RailPhases) / (float)RailPhases;
        _rails.GlobalTransform = _camera.GlobalTransform * new Transform3D(Basis.Identity,
            new Vector3(PixelAtRails() * phase * 3f, PixelAtRails() * phase, -RailDepth));
    }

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

    private async Task Measure(Shot shot)
    {
        _timestamps.Begin();
        _clouds.CaptureGpuTimings = true;
        try
        {
            for (int index = 0; index < TimingFrames; index++)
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
        _timestamps.Save(Path.Combine(_output, shot + ".csv"), TimingFrames,
            shot == Shot.CameraCut ? CloudRenderEffect.HistoryReset.Camera : CloudRenderEffect.HistoryReset.None);
    }

    private async Task ReadImages(Shot shot)
    {
        if (shot == Shot.CameraCut) return;
        if (shot != Shot.Rails)
        {
            await SaveImage(shot.ToString());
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
        using var image = _view.GetTexture().GetImage();
        if (image.GetSize() != FrameSize || image.GetFormat() is not (Image.Format.Rgbh or Image.Format.Rgbah))
            throw new InvalidOperationException($"Cloud replay expected a linear floating point target, got {image.GetSize()} {image.GetFormat()}.");
        image.Convert(Image.Format.Rgbaf);
        File.WriteAllBytes(Path.Combine(_output, name + ".rgba32f"), image.GetData());
        if (name is nameof(Shot.LowSun) or nameof(Shot.SquallDeck) or "rails-0") SavePreview(image, name);
    }

    private void SavePreview(Image image, string name)
    {
        image.Resize(960, 540, Image.Interpolation.Lanczos);
        image.Convert(Image.Format.Rgba8);
        image.LinearToSrgb();
        Error error = image.SavePng(Path.Combine(_output, name + ".png"));
        if (error != Error.Ok) throw new IOException($"Cannot write cloud preview {name}: {error}.");
    }
    private async Task WaitFrames(int count)
    {
        for (int index = 0; index < count; index++) await DrawFrame();
    }

    private async Task DrawFrame() => await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
}
