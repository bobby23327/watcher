using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class WindRibbonPlaybackTest : AsyncSceneTest
{
    private const string WindScene = "res://world/weather/wind/wind_effects.tscn";
    private const float GaleSpeed = 18f;
    private const int MinimumStrokePixels = 60;
    private const int MinimumMotionPixels = 30;
    private const int PixelColorTolerance = 3;
    private const int SampleInterval = 12;
    private const int VisibilityAttempts = 42;
    private const float LensTolerance = 0.001f;
    private const uint Seed = 33491;
    private WindEffects _wind;
    private Camera3D _camera;
    private GpuParticles3D _ribbons;
    private GpuParticles3D _haze;
    private byte[] _calm;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new NotSupportedException("Wind ribbon playback requires Forward+.");
        SetupViewport();
        var stage = CreateStage();
        await Frames(8);
        _calm = Pixels();
        _wind.SetWind(Vector2.Right * GaleSpeed);
        await WaitUntilVisible("initial gale");
        await VerifyPlayback();
        await VerifyCameraChange();
        await VerifyCalm();
        stage.QueueFree();
        await Frames(2);
        GD.Print("Wind ribbon playback passed pause, resume, lens change, camera relocation, restart and calm.");
        Quit();
    }

    private void SetupViewport()
    {
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.Size = new Vector2I(640, 360);
        Root.UseTaa = false;
        if (OS.GetCmdlineUserArgs().Contains("--reduced-scale"))
        {
            Root.Scaling3DScale = 0.67f;
            Root.Msaa3D = Viewport.Msaa.Disabled;
        }
    }

    private Node3D CreateStage()
    {
        var stage = new Node3D();
        Root.AddChild(stage);
        var packed = GD.Load<PackedScene>(WindScene)
            ?? throw new InvalidOperationException("The production wind scene is missing.");
        _wind = packed.Instantiate<WindEffects>();
        stage.AddChild(_wind);
        _ribbons = _wind.GetNode<GpuParticles3D>("Ribbons");
        _haze = _wind.GetNode<GpuParticles3D>("WindHaze");
        foreach (var pool in new[] { _ribbons, _haze })
        {
            pool.UseFixedSeed = true;
            pool.Seed = Seed;
        }
        stage.AddChild(new DirectionalLight3D { RotationDegrees = new Vector3(-45, -25, 0) });
        _camera = new Camera3D { Current = true };
        stage.AddChild(_camera);
        _camera.LookAtFromPosition(new Vector3(0, 10, 24), new Vector3(0, 10, 0), Vector3.Up);
        return stage;
    }

    private async Task VerifyPlayback()
    {
        _wind.EnvironmentRate = 0f;
        await Frames(6);
        var paused = Pixels();
        if (ChangedPixels(_calm, paused) < MinimumStrokePixels)
            throw new InvalidOperationException("Pausing removed the existing strokes.");
        await Frames(24);
        int drift = ChangedPixels(paused, Pixels());
        if (drift != 0)
            throw new InvalidOperationException($"Paused wind pixels drifted by {drift} pixels.");
        _wind.EnvironmentRate = 1f;
        await Frames(24);
        int moving = ChangedPixels(paused, Pixels());
        if (moving < MinimumMotionPixels)
            throw new InvalidOperationException($"Too little wind motion after resuming: {moving} pixels.");
        GD.Print($"Static camera: paused drift {drift} pixels, resumed motion {moving} pixels.");
    }

    private async Task VerifyCameraChange()
    {
        var motion = (ShaderMaterial)_ribbons.ProcessMaterial;
        var originalSlope = motion.GetShaderParameter("ribbon_view_slope").AsVector2();
        _camera.Fov = 49f;
        _camera.RotateY(Mathf.DegToRad(28f));
        await Frames(3);
        var lens = _camera.GetCameraTransform();
        var basis = motion.GetShaderParameter("ribbon_camera_basis").AsBasis();
        var slope = motion.GetShaderParameter("ribbon_view_slope").AsVector2();
        if (!basis.IsEqualApprox(lens.Basis) || slope.DistanceTo(originalSlope) < LensTolerance)
            throw new InvalidOperationException("Camera pan or FOV change did not update the particle emitter.");
        await WaitUntilVisible("camera pan");
        _wind.EnvironmentRate = 0f;
        await Frames(3);
        _camera.GlobalPosition += Vector3.Right * (_wind.HazeFarMeters * 4f);
        await Frames(5);
        var brush = (ShaderMaterial)_ribbons.MaterialOverride;
        var eye = brush.GetShaderParameter("ribbon_eye").AsVector3();
        if (eye.DistanceTo(_camera.GetCameraTransform().Origin) > LensTolerance ||
            _ribbons.GlobalPosition.DistanceTo(eye) > LensTolerance || _haze.GlobalPosition.DistanceTo(eye) > LensTolerance)
            throw new InvalidOperationException("Wind did not follow the relocated camera.");
        if (ChangedPixels(_calm, Pixels()) != 0)
            throw new InvalidOperationException("World-space trail history leaked into the relocated view.");
        _wind.EnvironmentRate = 1f;
        await WaitUntilVisible("relocation and resume");
    }

    private async Task VerifyCalm()
    {
        _wind.SetWind(Vector2.Zero);
        await Frames(5);
        if (_ribbons.Emitting || _haze.Emitting || _ribbons.Visible || _haze.Visible ||
            ChangedPixels(_calm, Pixels()) != 0)
            throw new InvalidOperationException("The calm state left ribbon or haze pixels in the frame.");
        _wind.SetWind(Vector2.Left * GaleSpeed);
        await WaitUntilVisible("restart with reversed wind");
    }

    private async Task WaitUntilVisible(string phase)
    {
        for (int attempt = 0; attempt < VisibilityAttempts; attempt++)
        {
            await Frames(SampleInterval);
            int pixels = ChangedPixels(_calm, Pixels());
            if (pixels < MinimumStrokePixels) continue;
            GD.Print($"{phase}: {pixels} changed pixels after {(attempt + 1) * SampleInterval} rendered frames.");
            return;
        }
        throw new InvalidOperationException($"No visible wind strokes during {phase}.");
    }

    private byte[] Pixels()
    {
        using var frame = Root.GetTexture().GetImage();
        frame.Convert(Image.Format.Rgb8);
        return frame.GetData();
    }

    private static int ChangedPixels(byte[] first, byte[] second)
    {
        if (first.Length != second.Length) throw new ArgumentException("Capture dimensions changed.");
        const int Channels = 3;
        int pixels = 0;
        for (int i = 0; i < first.Length; i += Channels)
            if (Math.Abs(first[i] - second[i]) > PixelColorTolerance ||
                Math.Abs(first[i + 1] - second[i + 1]) > PixelColorTolerance ||
                Math.Abs(first[i + 2] - second[i + 2]) > PixelColorTolerance)
                pixels++;
        return pixels;
    }

    private async Task Frames(int count)
    {
        for (int i = 0; i < count; i++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }
}
