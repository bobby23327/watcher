using Godot;
using System;
using System.Threading.Tasks;

public partial class BoatWindscreenRender : AsyncSceneTest
{
    private const string ScenePath = "res://game/voyage/boat/windscreen/boat_windscreen.tscn";
    private static readonly AirConditions HeadRain = new(0f, 25f, 65f);
    private static readonly AirConditions TailRain = new(180f, 25f, 65f);
    private BoatWindscreen _pane;
    private Camera3D _eye;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new InvalidOperationException("The windscreen pixel test needs Forward+.");
        Prepare();
        using var dry = await Draw();
        await VerifySweepPixels(dry);
        await VerifyVentPixels(dry);
        GD.Print("BoatWindscreenRender passed: wet glass, local wiper clearance, and two interior defrost fronts.");
        Quit();
    }

    private void Prepare()
    {
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.HdrOutputRequested = false;
        Root.Size = new(640, 360);
        _eye = new Camera3D { Fov = 64f, Environment = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new(0.055f, 0.078f, 0.10f),
            AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = Colors.White,
            AmbientLightEnergy = 0.9f
        }};
        Root.AddChild(_eye);
        _eye.LookAtFromPosition(new(0f, 0f, 1.45f), Vector3.Zero);
        _eye.MakeCurrent();
        _pane = GD.Load<PackedScene>(ScenePath).Instantiate<BoatWindscreen>();
        _pane.Mode = WiperMode.Off;
        Root.AddChild(_pane);
        AddBackdrop();
    }

    private void AddBackdrop()
    {
        var dark = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            AlbedoColor = new(0.11f, 0.19f, 0.27f) };
        var light = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            AlbedoColor = new(0.32f, 0.44f, 0.49f) };
        var boards = new QuadMesh { Size = new(0.23f, 4f) };
        for (int i = -12; i <= 12; i++)
            Root.AddChild(new MeshInstance3D { Mesh = boards, MaterialOverride = i % 2 == 0 ? dark : light,
                Position = new(i * 0.23f, 0f, -1.0f) });
    }

    private async Task VerifySweepPixels(Image dry)
    {
        _pane.Advance(0.75f, HeadRain, Vector3.Zero, true);
        using var wet = await Draw();
        _pane.Mode = WiperMode.High;
        _pane.Advance(0.37f, HeadRain, Vector3.Zero, true);
        using var wiped = await Draw();
        var center = new Vector2(-0.22f, -0.17f);
        var outside = new Vector2(0.52f, 0.42f);
        float wetPixels = Difference(dry, wet, center);
        float afterSweep = Difference(dry, wiped, center);
        float outsideSweep = Difference(wet, wiped, outside);
        GD.Print($"Windscreen pixel mean RGB deltas: rain={wetPixels:F4}, wiped={afterSweep:F4}, outside change={outsideSweep:F4}.");
        Require(wetPixels > 0.014f && afterSweep < wetPixels * 0.64f,
            "A stroke clears rain inside the actual rubber radius.");
        Require(outsideSweep < wetPixels * 0.40f, "Rain remains stable outside the physical sweep.");
    }

    private async Task VerifyVentPixels(Image dry)
    {
        _pane.Mode = WiperMode.Off;
        _pane.ResetHistory();
        for (int i = 0; i < 96; i++) _pane.Advance(0.25f, TailRain, Vector3.Zero, true);
        using var fog = await Draw();
        _pane.Defrost = true;
        for (int i = 0; i < 12; i++) _pane.Advance(0.25f, TailRain, Vector3.Zero, true);
        using var vent = await Draw();
        float clouded = Difference(dry, fog, new(0f, 0.30f));
        float left = Difference(fog, vent, new(-0.30f, -0.43f));
        float right = Difference(fog, vent, new(0.30f, -0.43f));
        float upper = Difference(fog, vent, new(0f, 0.30f));
        GD.Print($"Windscreen fog mean RGB deltas: fog={clouded:F4}, left={left:F4}, right={right:F4}, upper={upper:F4}.");
        Require(clouded > 0.04f && Mathf.Min(left, right) > Mathf.Max(0.025f, upper * 2.0f),
            "Both vents clear the lower pane before reaching its upper glass.");
    }

    private async Task<Image> Draw()
    {
        for (int i = 0; i < 3; i++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        return Root.GetTexture().GetImage();
    }

    private float Difference(Image first, Image second, Vector2 panePoint)
    {
        const int PixelRadius = 5;
        var pixel = (Vector2I)_eye.UnprojectPosition(new(panePoint.X, panePoint.Y, 0f));
        float sum = 0f;
        for (int y = pixel.Y - PixelRadius; y <= pixel.Y + PixelRadius; y++)
        for (int x = pixel.X - PixelRadius; x <= pixel.X + PixelRadius; x++)
        {
            var diff = first.GetPixel(x, y) - second.GetPixel(x, y);
            sum += Mathf.Abs(diff.R) + Mathf.Abs(diff.G) + Mathf.Abs(diff.B);
        }
        const int Width = PixelRadius * 2 + 1;
        return sum / (3f * Width * Width);
    }

    private static void Require(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException(detail);
    }
}
