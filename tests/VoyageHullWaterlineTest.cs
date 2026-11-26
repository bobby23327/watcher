using Godot;
using System;
using System.Threading.Tasks;

public partial class VoyageHullWaterlineTest : AsyncSceneTest
{
    private const int ImageWidth = 640;
    private const int ImageHeight = 400;
    private const float CameraHeight = 10f;
    private const float FrameHeight = 10f;
    private const float MaximumPixelError = 0.04f;
    private static readonly Vector3 Offshore = new(500f, 0f, 800f);
    private readonly Node3D _deck = new();
    private readonly Camera3D _eye = new();
    private Ocean _sea;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new InvalidOperationException("Run the launch waterline regression on a rendering device.");
        PrepareScene();
        using var intact = await Capture();
        _sea.Hide();
        using var empty = await Capture();
        _sea.Show();
        _sea.BindVoyageHull(_deck);
        await CheckHull(intact, empty);
        _deck.GlobalPosition = Offshore + Vector3.Up;
        _deck.ResetPhysicsInterpolation();
        using var belowKeel = await Capture();
        CheckPixel(belowKeel, intact, _eye.UnprojectPosition(Offshore), "beneath raised keel");
        _deck.GlobalTransform = new(Basis.FromEuler(new(0.15f, 1.18f, -0.18f)), Offshore + new Vector3(2f, -0.95f, 0f));
        _deck.ResetPhysicsInterpolation();
        await CheckHull(intact, empty);
        await CheckContactFoam(empty);
        _deck.QueueFree();
        _sea.SetSeaState(Vector2.Down);
        using var released = await Capture();
        CheckPixel(released, intact, _eye.UnprojectPosition(Offshore), "released hull");
        GD.Print("VoyageHullWaterlineTest passed for the keel, cockpit, gunwales, rotated bow, animated foam and released hull.");
        Quit();
    }

    private void PrepareScene()
    {
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.Size = new(ImageWidth, ImageHeight);
        _sea = GD.Load<PackedScene>("res://world/weather/ocean.tscn").Instantiate<Ocean>();
        Root.AddChild(_sea);
        Root.AddChild(_deck);
        Root.AddChild(_eye);
        _eye.Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new Color(0.95f, 0.03f, 0.68f) };
        _eye.Projection = Camera3D.ProjectionType.Orthogonal;
        _eye.Size = FrameHeight;
        _eye.GlobalPosition = Offshore + Vector3.Up * CameraHeight;
        _eye.LookAt(Offshore, Vector3.Forward);
        _eye.MakeCurrent();
        _deck.GlobalPosition = Offshore;
        _sea.SetProcess(false);
        _sea.EnableVoyage();
        _sea.SetSeaState(Vector2.Down);
        _sea.SetTideLevel(0f);
        _sea._Process(0);
    }

    private async Task CheckHull(Image wet, Image dry)
    {
        using var picture = await Capture();
        CheckSample(picture, dry, wet, new(0, 0, 0), "cockpit");
        CheckSample(picture, dry, wet, new(0.60f, 0, 1.70f), "quarter");
        CheckSample(picture, wet, dry, new(1.27f, 0, 0), "outside beam");
        CheckSample(picture, wet, dry, new(0.85f, 0, -3.01f), "outside raked bow");
        CheckSample(picture, wet, dry, new(0, 0, 3.42f), "behind transom");
    }

    private async Task CheckContactFoam(Image dry)
    {
        // Hold the calm wave geometry still while isolating the contact foam and its animated texture.
        _sea.SetSeaState(Vector2.Zero);
        _deck.GlobalTransform = new(Basis.Identity, Offshore);
        _deck.ResetPhysicsInterpolation();
        _deck.Hide();
        using var bare = await Capture();
        _deck.Show();
        using var rim = await Capture();
        var material = (ShaderMaterial)_sea.MaterialOverride;
        using var clock = material.GetShaderParameter("wave_clock");
        material.SetShaderParameter("wave_clock", clock.AsSingle() + 1.7f);
        using var moved = await Capture();
        material.SetShaderParameter("wave_clock", clock);
        CheckPixel(rim, bare, _eye.UnprojectPosition(Offshore + Vector3.Right * 1.45f), "outside contact foam");
        var probe = (Vector2I)_eye.UnprojectPosition(Offshore + new Vector3(1.05f, 0f, 0.35f)).Round();
        float brighter = 0f, animated = 0f;
        for (int y = probe.Y - 18; y <= probe.Y + 18; y++)
        {
            Color open = bare.GetPixel(probe.X, y), contact = rim.GetPixel(probe.X, y);
            if (Difference(contact, dry.GetPixel(probe.X, y)) < 0.2f)
                throw new InvalidOperationException("A gap opened in the water beside the launch plating.");
            brighter = Mathf.Max(brighter, contact.G - open.G);
            animated = Mathf.Max(animated, Difference(contact, moved.GetPixel(probe.X, y)));
        }
        if (brighter < 0.025f || animated < 0.01f)
            throw new InvalidOperationException($"The launch contact foam is missing or static ({brighter:F3}, {animated:F3}).");
    }

    private void CheckSample(Image picture, Image expected, Image opposite, Vector3 local, string label)
    {
        Vector3 world = _deck.ToGlobal(local);
        float seaLevel = _sea.SampleVoyageHeight(new(world.X, world.Z));
        // A vertical screen ray crosses a rolled gunwale at a different beam from the floor.
        local.Y += (seaLevel - world.Y) / _deck.GlobalBasis.Y.Y;
        Vector2 pixel = _eye.UnprojectPosition(_deck.ToGlobal(local));
        int x = Mathf.RoundToInt(pixel.X), y = Mathf.RoundToInt(pixel.Y);
        if (Difference(expected.GetPixel(x, y), opposite.GetPixel(x, y)) < 0.2f)
            throw new InvalidOperationException($"The {label} probe cannot distinguish open water from the background.");
        CheckPixel(picture, expected, pixel, label);
    }

    private static void CheckPixel(Image picture, Image expected, Vector2 pixel, string label)
    {
        int x = Mathf.RoundToInt(pixel.X), y = Mathf.RoundToInt(pixel.Y);
        if (Difference(picture.GetPixel(x, y), expected.GetPixel(x, y)) > MaximumPixelError)
            throw new InvalidOperationException($"Incorrect water coverage at {label}, pixel ({x}, {y}).");
    }

    private static float Difference(Color a, Color b) =>
        new Vector3(a.R - b.R, a.G - b.G, a.B - b.B).Length();

    private async Task<Image> Capture()
    {
        const int SettleFrames = 3;
        for (int i = 0; i < SettleFrames; i++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        return Root.GetTexture().GetImage();
    }
}
