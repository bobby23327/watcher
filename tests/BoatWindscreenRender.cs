using Godot;
using System;
using System.Threading.Tasks;

public partial class BoatWindscreenRender : AsyncSceneTest
{
    private const string ScenePath = "res://game/voyage/boat/windscreen/boat_windscreen.tscn";
    private static readonly AirConditions Storm = new(0f, 25f, 65f);
    private Camera3D _eye;
    private readonly record struct PixelChanges(int Swept, int Unswept, int OutsidePane, int Darkened);

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new InvalidOperationException("The windscreen pixel test needs Forward+.");
        Prepare();
        using var reference = await Draw();
        Require(!reference.IsEmpty(), "The backdrop must be rendered before adding the windscreen.");
        var backdrop = reference.GetData();
        var pane = GD.Load<PackedScene>(ScenePath).Instantiate<BoatWindscreen>();
        pane.Mode = WiperMode.Off;
        Root.AddChild(pane);
        pane.GetNode<Node3D>("Wiper").Hide();
        await VerifyBackdrop(backdrop, "dry");
        await VerifyStormBackdrop(reference, pane);
        GD.Print("BoatWindscreenRender passed dry transparency, local refraction, the wiped sector, and drying.");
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

    private async Task VerifyStormBackdrop(Image backdrop, BoatWindscreen pane)
    {
        const float FirstHighStrokeSeconds = 0.40f;
        for (int i = 0; i < 20; i++) pane.Advance(0.25f, Storm, Vector3.Zero, true);
        Require(pane.Splash(new(-0.25f, 0.15f, -1f), new(0f, 0.6f, 4f), 1f), "Storm spray hits the pane.");
        pane.Advance(0.26f, Storm, Vector3.Zero, true);
        using var wetFrame = await Draw();
        var wet = MeasureChanges(backdrop, wetFrame);
        Require(wet.Swept > 100 && wet.Unswept > 100 && wet.Darkened > 3 && wet.OutsidePane == 0,
            $"Wet glazing must bend background edges and stay on the pane. Measured {wet}.");
        Require(wet.Swept + wet.Unswept < backdrop.GetWidth() * backdrop.GetHeight() / 12,
            "Droplets must leave most of the pane clear in the downpour.");
        pane.Mode = WiperMode.High;
        pane.Defrost = true;
        pane.Advance(FirstHighStrokeSeconds, Storm, Vector3.Zero, true);
        Require(pane.IsWiping, "The blade still moves in the storm.");
        using var wipedFrame = await Draw();
        var wiped = MeasureChanges(backdrop, wipedFrame);
        Require(wiped.Swept < wet.Swept * 0.55f && wiped.Unswept > wet.Unswept * 0.65f,
            $"A stroke clears its own sector while leaving the surrounding drops. Wet {wet}, wiped {wiped}.");
        pane.Advance(0f, Storm, Vector3.Zero, false);
        await VerifyBackdrop(backdrop.GetData(), "out of range");
        pane.Mode = WiperMode.Off;
        pane.Advance(10f, default, Vector3.Zero, true);
        await VerifyBackdrop(backdrop.GetData(), "after drying");
    }

    private PixelChanges MeasureChanges(Image backdrop, Image sample)
    {
        var halfSize = BoatWindscreen.PaneSize * 0.5f;
        var topLeft = _eye.UnprojectPosition(new(-halfSize.X, halfSize.Y, 0f));
        var bottomRight = _eye.UnprojectPosition(new(halfSize.X, -halfSize.Y, 0f));
        var region = new Rect2(topLeft, bottomRight - topLeft);
        var panePixels = region.Grow(1f);
        int swept = 0, unswept = 0, outside = 0, darkened = 0;
        for (int y = 0; y < sample.GetHeight(); y++)
        for (int x = 0; x < sample.GetWidth(); x++)
        {
            var difference = sample.GetPixel(x, y) - backdrop.GetPixel(x, y);
            if (Mathf.Abs(difference.R) + Mathf.Abs(difference.G) + Mathf.Abs(difference.B) < 2f / 255f) continue;
            var pixel = new Vector2(x + 0.5f, y + 0.5f);
            if (!panePixels.HasPoint(pixel)) { outside++; continue; }
            if (difference.R + difference.G + difference.B < -2f / 255f) darkened++;
            var local = ((pixel - topLeft) / region.Size - Vector2.One * 0.5f) * BoatWindscreen.PaneSize;
            if (IsSwept(new Vector2(local.X, -local.Y))) swept++;
            else unswept++;
        }
        return new(swept, unswept, outside, darkened);
    }

    private static bool IsSwept(Vector2 point)
    {
        var sector = BoatWindscreen.BladeSector;
        var arm = point - sector.Pivot;
        float angle = arm.Angle();
        float radius = arm.Length();
        return radius > sector.InnerRadius && radius < sector.OuterRadius && angle > sector.RightAngle && angle < sector.ParkAngle;
    }

    private async Task VerifyBackdrop(byte[] backdrop, string condition)
    {
        using var frame = await Draw();
        Require(backdrop.AsSpan().SequenceEqual(frame.GetData()), $"The front pane changes backdrop pixels in {condition}.");
    }

    private async Task<Image> Draw()
    {
        for (int i = 0; i < 3; i++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        return Root.GetTexture().GetImage();
    }

    private static void Require(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException(detail);
    }
}
