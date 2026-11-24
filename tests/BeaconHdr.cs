using Godot;
using System;
using System.Threading.Tasks;

public partial class BeaconHdr : AsyncSceneTest
{
    private const float CardWidth = 0.12f;
    private const float FilamentRadiance = 16.0f;
    private static readonly Vector2I Size = new(320, 180);
    private static readonly Color Amber = new(1.0f, 0.78f, 0.43f);
    private MaritimeLight _air;

    protected override async Task RunTest()
    {
        Require(RenderingServer.GetRenderingDevice() != null, "The HDR regression requires Forward+.");
        Root.Size = Size;
        _air = GD.Load<PackedScene>("res://world/weather/sky.tscn").Instantiate<MaritimeLight>();
        Root.AddChild(_air);
        VerifyDisplay();
        VerifyWaterFallback();
        Root.HdrOutputRequested = false;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        PrepareOpticalBench();
        var lamp = CreateLamp();
        using var dark = await Expose(lamp, 0, false);
        using var sharp = await Expose(lamp, FilamentRadiance, false);
        using var halo = await Expose(lamp, FilamentRadiance, true);
        VerifyLens(dark, sharp, halo);
        await VerifyReferenceEncoding(lamp);
        await VerifyLightning();
        Quit();
    }

    private void VerifyDisplay()
    {
        var id = Root.GetWindowId();
        var hdr = DisplayServer.WindowIsHdrOutputEnabled(id);
        var expected = hdr ? Godot.Environment.ToneMapper.Agx : Godot.Environment.ToneMapper.Aces;
        GD.Print($"Display {RenderingServer.GetVideoAdapterName()}, requested={Root.HdrOutputRequested}, " +
            $"supported={DisplayServer.WindowIsHdrOutputSupported(id)}, enabled={hdr}, headroom={Root.GetOutputMaxLinearValue()}.");
        Require(Root.UseHdr2D && Root.HdrOutputRequested, "HDR output request and linear canvas must be enabled.");
        Require(_air.Environment.TonemapMode == expected && _air.Environment.AdjustmentEnabled != hdr,
            "The environment must select the grade for the actual output.");
    }

    private static void VerifyWaterFallback()
    {
        using var air = new Godot.Environment { TonemapMode = Godot.Environment.ToneMapper.Aces, AdjustmentEnabled = true };
        using var optics = new CoastalWaterOptics();
        using var water = optics.MakeCameraEnvironment(air);
        var curve = new MaritimeDisplayCurve(air);
        curve.SetHdrEnabled(true);
        optics.Apply(water, air, 2, Vector2.Zero);
        Require(water.TonemapMode == Godot.Environment.ToneMapper.Agx && !water.AdjustmentEnabled, "Submerged HDR grade.");
        curve.SetHdrEnabled(false);
        optics.Apply(water, air, 2, Vector2.Zero);
        Require(water.TonemapMode == Godot.Environment.ToneMapper.Aces && water.AdjustmentEnabled, "Restored SDR grade.");
    }

    private void PrepareOpticalBench()
    {
        var env = _air.Environment;
        _air.CameraAttributes = null;
        env.BackgroundMode = Godot.Environment.BGMode.Color;
        env.BackgroundColor = Colors.Black;
        env.TonemapMode = Godot.Environment.ToneMapper.Linear;
        env.AdjustmentEnabled = false;
        env.FogEnabled = false;
        env.VolumetricFogEnabled = false;
        env.SsaoEnabled = false;
        _air.Sun.Hide();
        _air.Moon.Hide();
        _air.Flash.Hide();
        Root.AddChild(new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal, Size = 2.0f, Current = true });
    }

    private StandardMaterial3D CreateLamp()
    {
        var lamp = new StandardMaterial3D { AlbedoColor = Colors.Black, EmissionEnabled = true, Emission = Amber };
        var face = new QuadMesh { Size = Vector2.One * CardWidth, Material = lamp };
        Root.AddChild(new MeshInstance3D { Position = Vector3.Forward * 3, Mesh = face });
        return lamp;
    }

    private async Task<Image> Expose(StandardMaterial3D lamp, float energy, bool glow)
    {
        lamp.EmissionEnergyMultiplier = energy;
        _air.Environment.GlowEnabled = glow;
        for (int frame = 0; frame < 4; frame++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        return Root.GetTexture().GetImage();
    }

    private static void VerifyLens(Image dark, Image sharp, Image halo)
    {
        var centre = sharp.GetSize() / 2;
        var before = sharp.GetPixelv(centre);
        var after = halo.GetPixelv(centre);
        var near = halo.GetPixelv(centre + new Vector2I(8, 0));
        var far = halo.GetPixelv(centre + new Vector2I(20, 0));
        float total = SumLight(halo) / SumLight(sharp);
        GD.Print($"Linear {sharp.GetFormat()} {sharp.GetSize()}, core {before} -> {after}, near {near}, far {far}, " +
            $"integrated light ratio {total:F4}.");
        Require(dark.GetPixelv(centre).R < 0.015f && before.R > 2.0f, "Linear HDR and black floor.");
        Require(after.R < before.R && after.R > 0.8f * before.R, "The lens must redistribute a small core fraction.");
        Require(near.R > far.R && far.R > 0 && near.R > near.B, "The halo must taper and preserve the source hue.");
        Require(Mathf.Abs(total - 1.0f) < 0.12f, "Bloom must closely conserve integrated light.");
    }

    private static float SumLight(Image frame)
    {
        float sum = 0;
        for (int y = 0; y < frame.GetHeight(); y++)
            for (int x = 0; x < frame.GetWidth(); x++)
                sum += frame.GetPixel(x, y).R;
        return sum;
    }

    private async Task VerifyReferenceEncoding(StandardMaterial3D lamp)
    {
        const float shadowLevel = 0.0025f;
        using var linear = await Expose(lamp, shadowLevel, false);
        using var srgb = SdrReferenceCapture.Read(Root);
        var pixel = linear.GetSize() / 2;
        var expected = linear.GetPixelv(pixel).LinearToSrgb().R8;
        Require(expected > 0 && Math.Abs(expected - srgb.GetPixelv(pixel).R8) <= 1,
            "Reference PNG encoding lost a dark level.");
    }

    private async Task VerifyLightning()
    {
        var channel = _air.GetNode<LightningChannel>("LightningChannel");
        var strike = new LightningStrike(3, new Vector3(0, 750, -400), new Vector3(0, 18, -400),
            true, 1, 0.12f, 0.28f, 1);
        channel.Illuminate(strike, new LightningPulse(1, 1, 1, 1));
        var origin = channel.ToGlobal(channel.Multimesh.GetInstanceTransform(0).Origin);
        var camera = Root.GetCamera3D();
        camera.Size = 32;
        camera.LookAtFromPosition(origin + Vector3.Back * 30, origin, Vector3.Up);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var on = Root.GetTexture().GetImage();
        var core = on.GetPixelv(on.GetSize() / 2);
        GD.Print($"Linear lightning core {core}.");
        Require(core.B > FilamentRadiance && core.B > core.R, "The cold lightning core must exceed the lamp.");
        channel.Illuminate(strike, default);
        Require(!channel.Visible, "The channel must extinguish with the storm flash.");
    }

    private static void Require(bool valid, string reason)
    {
        if (!valid)
            throw new InvalidOperationException(reason);
    }
}
