using Godot;
using System;
using System.Threading.Tasks;

public partial class BoatWindscreenRender : AsyncSceneTest
{
    private const string ScenePath = "res://game/voyage/boat/windscreen/boat_windscreen.tscn";
    private static readonly AirConditions Storm = new(0f, 25f, 65f);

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
        await VerifyStormBackdrop(backdrop, pane);
        GD.Print("BoatWindscreenRender passed: the front pane preserves every backdrop pixel in dry and storm conditions.");
        Quit();
    }

    private void Prepare()
    {
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.HdrOutputRequested = false;
        Root.Size = new(640, 360);
        var eye = new Camera3D { Fov = 64f, Environment = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = new(0.055f, 0.078f, 0.10f),
            AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = Colors.White,
            AmbientLightEnergy = 0.9f
        }};
        Root.AddChild(eye);
        eye.LookAtFromPosition(new(0f, 0f, 1.45f), Vector3.Zero);
        eye.MakeCurrent();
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

    private async Task VerifyStormBackdrop(byte[] backdrop, BoatWindscreen pane)
    {
        for (int i = 0; i < 96; i++) pane.Advance(0.25f, Storm, Vector3.Zero, true);
        Require(pane.Splash(new(-0.25f, 0.15f, -1f), new(0f, 0.6f, 4f), 1f), "Storm spray hits the pane.");
        pane.Advance(0.26f, Storm, Vector3.Zero, true);
        await VerifyBackdrop(backdrop, "storm and spray");
        pane.Mode = WiperMode.High;
        pane.Defrost = true;
        pane.Advance(0.37f, Storm, Vector3.Zero, true);
        Require(pane.IsWiping, "The blade still moves in the storm.");
        await VerifyBackdrop(backdrop, "wiper and defrost");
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
