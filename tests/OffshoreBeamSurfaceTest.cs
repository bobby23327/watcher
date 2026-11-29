using Godot;
using System;
using System.Threading.Tasks;

public partial class OffshoreBeamSurfaceTest : AsyncSceneTest
{
    private readonly OilPaintEffect _paint = new();
    private Ocean _sea;
    private Camera3D _eye;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new NotSupportedException("Offshore water occlusion requires a rendering device.");
        BuildScene();
        foreach (var samples in new[] { Viewport.Msaa.Disabled, Viewport.Msaa.Msaa2X })
        {
            Root.Msaa3D = samples;
            await CheckTroughAir(samples);
            await CheckShaftOcclusion(samples);
            await CheckSurfaceOcclusion(samples);
        }
        _paint.Enabled = false;
        _paint.ReleaseOnRenderThread();
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        Quit();
    }

    private void BuildScene()
    {
        Root.Size = new Vector2I(384, 216);
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.HdrOutputRequested = false;
        _paint.SetPaintEnabled(false);
        var environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = Colors.Black, TonemapMode = Godot.Environment.ToneMapper.Linear };
        Root.AddChild(new WorldEnvironment { Environment = environment, Compositor = new Compositor { CompositorEffects = [_paint] } });
        _eye = new Camera3D { Current = true, Fov = 40f, Far = 6000f, PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off };
        Root.AddChild(_eye);
        _sea = GD.Load<PackedScene>("res://world/weather/ocean.tscn").Instantiate<Ocean>();
        Root.AddChild(_sea);
        _sea.SetProcess(false);
        _sea.SetOffshoreRise(0f);
        _sea.SetSeaState(Vector2.Down);
    }

    private async Task CheckTroughAir(Viewport.Msaa samples)
    {
        // This ray crosses the whole beam below chart zero, then clears the distant sea horizon.
        _eye.LookAtFromPosition(new Vector3(180, -4, 800), new Vector3(0, -2.2f, 800), Vector3.Up);
        _sea.Position = Vector3.Down * 10f;
        var beam = Beacon(new Vector3(0, 20, 0), Vector3.Back);
        var (shaft, _) = await AddedRed(beam);
        GD.Print($"OFFSHORE_TROUGH msaa={samples} shaft={shaft:F4}");
        if (shaft < 0.035f)
            throw new InvalidOperationException($"The air six metres above the trough lost its beam: {shaft:F4}.");
    }

    private async Task CheckSurfaceOcclusion(Viewport.Msaa samples)
    {
        var lens = new Vector3(0, -12, 0);
        _eye.LookAtFromPosition(new Vector3(0, 0, 1300), lens, Vector3.Up);
        var beam = Beacon(lens, Vector3.Right);
        // Raise the published water surface through a fixed sightline, keeping the observer in the air.
        _sea.Position = Vector3.Down * 26f;
        var open = await AddedRed(beam);
        _sea.Position = Vector3.Down * 4f;
        var hidden = await AddedRed(beam);
        GD.Print($"OFFSHORE_WATER_OCCLUSION msaa={samples} core={open.Core:F4}/{hidden.Core:F4} halo={open.Halo:F4}/{hidden.Halo:F4}");
        if (open.Core < 0.15f || open.Halo < 0.012f || Mathf.Abs(hidden.Core) > 0.012f || Mathf.Abs(hidden.Halo) > 0.012f)
            throw new InvalidOperationException("The lantern and its halo must disappear behind the actual transparent sea surface.");
    }

    private async Task CheckShaftOcclusion(Viewport.Msaa samples)
    {
        _eye.LookAtFromPosition(new Vector3(180, 0, 800), new Vector3(0, -6, 800), Vector3.Up);
        var beam = Beacon(new Vector3(0, 20, 0), Vector3.Back);
        _sea.Position = Vector3.Down * 25f;
        var (open, _) = await AddedRed(beam);
        _sea.Position = Vector3.Down * 1.5f;
        var (hidden, _) = await AddedRed(beam);
        GD.Print($"OFFSHORE_SHAFT_OCCLUSION msaa={samples} shaft={open:F4}/{hidden:F4}");
        if (open < 3f / 255f || Mathf.Abs(hidden) > 1f / 255f)
            throw new InvalidOperationException("Scattering behind the foreground waterline must be clipped to its first depth.");
    }

    private static OffshoreBeam Beacon(Vector3 lens, Vector3 direction) =>
        new(new(lens.X, lens.Y, lens.Z, 1), new(direction.X, direction.Y, direction.Z, 0), new(1, 0.6f, 0.2f, 2),
            0f, lens, 1f, HasLanternGeometry: false);

    private async Task<(float Core, float Halo)> AddedRed(OffshoreBeam beam)
    {
        var dark = await Capture(default);
        var lit = await Capture(beam);
        return (lit.Core - dark.Core, lit.Halo - dark.Halo);
    }

    private async Task<(float Core, float Halo)> Capture(OffshoreBeam beam)
    {
        _paint.PublishBeam(beam, 0);
        for (int i = 0; i < 4; ++i)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = SdrReferenceCapture.Read(Root);
        Vector2I center = image.GetSize() / 2;
        return (image.GetPixelv(center).R, image.GetPixelv(center + Vector2I.Right * 4).R);
    }
}
