using Godot;
using System;
using System.Threading.Tasks;

public partial class ShoreSpraySharedViewTest : AsyncSceneTest
{
    private const int StableFrames = 120;
    private const int SettleFrames = 5;
    private const float HalfSeparationMeters = 3.8f;
    private const float VisibleContrast = 0.07f;
    private const float ByteRoundingTolerance = 2f / 255f;
    private const int MinimumVisiblePixels = 35;
    private const uint ExternalLayer = 1u << 5;
    private readonly Node3D _scene = new();
    private readonly Compositor _base = new() { CompositorEffects = [new OilPaintEffect { Enabled = false }] };
    private readonly Compositor _otherBase = new();
    private Camera3D _eye, _other;
    private DirectionalLight3D _sun;
    private Surf _left, _right;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new NotSupportedException("Shared shore spray verification requires Forward+.");
        Configure();
        try
        {
            await VerifyReleaseOrder(leftFirst: true);
            await VerifyReleaseOrder(leftFirst: false);
        }
        finally
        {
            _scene.QueueFree();
            await ToSignal(_scene, Node.SignalName.TreeExited);
        }
        GD.Print("Two shore spray sources shared one stable capture and resolved each column exactly once.");
        Quit();
    }

    private void Configure()
    {
        Root.Mode = Window.ModeEnum.Windowed;
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.Size = new Vector2I(640, 400);
        Root.Scaling3DScale = 1;
        Root.UseTaa = false;
        Root.AddChild(_scene);
        var sky = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new Color(0.13f, 0.21f, 0.26f),
            AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = Colors.White };
        _eye = AddCamera(_base, sky);
        _other = AddCamera(_otherBase, sky);
        _eye.MakeCurrent();
        _sun = new DirectionalLight3D { RotationDegrees = new Vector3(-32, -23, 0), LightEnergy = 0.8f };
        _scene.AddChild(_sun);
    }

    private Camera3D AddCamera(Compositor effects, Godot.Environment sky)
    {
        var eye = new Camera3D { Fov = 40, Near = 0.05f, Far = 40, Environment = sky, Compositor = effects,
            Position = new Vector3(0, 2.6f, 14) };
        _scene.AddChild(eye);
        return eye;
    }

    private Surf FrozenSource(float x)
    {
        var surf = GD.Load<PackedScene>("res://world/weather/surf.tscn").Instantiate<Surf>();
        surf.Position = new Vector3(x, 0, 0);
        surf.Visible = false;
        _scene.AddChild(surf);
        ShoreSprayEdges.ConfigureFrozenSheet(surf);
        surf.Resolution = Surf.SprayResolution.Half;
        return surf;
    }

    private async Task VerifyReleaseOrder(bool leftFirst)
    {
        uint cameraLayers = _other.CullMask;
        uint originalLights = _sun.LightCullMask;
        _left = FrozenSource(-HalfSeparationMeters);
        _right = FrozenSource(HalfSeparationMeters);
        Require(_left.HalfSprayViewport == _right.HalfSprayViewport, "Each source allocated its own capture.");
        await VerifyColumns();
        await VerifyObserverSwap();
        _sun.LightCullMask &= ~ExternalLayer;
        _other.CullMask &= ~ExternalLayer;
        await Remove(leftFirst ? _left : _right);
        RequireChain(_eye, _base);
        await Remove(leftFirst ? _right : _left);
        Require(_eye.Compositor == _base && _other.Compositor == _otherBase, "Last source did not restore the base compositor.");
        Require(_sun.LightCullMask == (originalLights & ~ExternalLayer) && _other.CullMask == (cameraLayers & ~ExternalLayer),
            "Removing sources lost an external mask edit or left capture bits behind.");
        _sun.LightCullMask = originalLights;
        _other.CullMask = cameraLayers;
    }

    private async Task VerifyColumns()
    {
        using var blank = await Capture(false, false);
        using var left = await Capture(true, false);
        using var right = await Capture(false, true);
        using var both = await Capture(true, true);
        VerifySoloPixels(blank, left, right, both);
        VerifySoloPixels(blank, right, left, both);
        var installed = _eye.Compositor;
        for (int i = 0; i < StableFrames; i++)
        {
            await Frame();
            Require(_eye.Compositor == installed, "Capture reinstalled its compositor during a stable frame.");
            RequireChain(_eye, _base);
        }
    }

    private static void VerifySoloPixels(Image blank, Image solo, Image other, Image both)
    {
        int visible = 0;
        for (int y = 0; y < blank.GetHeight(); y++)
        for (int x = 0; x < blank.GetWidth(); x++)
        {
            float background = blank.GetPixel(x, y).Luminance;
            float single = solo.GetPixel(x, y).Luminance;
            if (single - background < VisibleContrast || Mathf.Abs(other.GetPixel(x, y).Luminance - background) > ByteRoundingTolerance)
                continue;
            Require(Mathf.Abs(both.GetPixel(x, y).Luminance - single) <= ByteRoundingTolerance,
                "Rendering both spatially separate sources changed the isolated column's contribution.");
            visible++;
        }
        Require(visible >= MinimumVisiblePixels, $"Missing isolated spray column: {visible} pixels.");
    }

    private async Task<Image> Capture(bool left, bool right)
    {
        _left.Visible = left;
        _right.Visible = right;
        for (int i = 0; i < SettleFrames; i++) await Frame();
        return SdrReferenceCapture.Read(Root);
    }

    private async Task VerifyObserverSwap()
    {
        _other.MakeCurrent();
        await Frame();
        Require(_eye.Compositor == _base, "The previous observer retained the resolve.");
        RequireChain(_other, _otherBase);
        _eye.MakeCurrent();
        await Frame();
        Require(_other.Compositor == _otherBase, "The alternate observer retained the resolve.");
        RequireChain(_eye, _base);
    }

    private static void RequireChain(Camera3D eye, Compositor original)
    {
        var effects = eye.Compositor?.CompositorEffects;
        Require(effects != null && effects.Count == original.CompositorEffects.Count + 1 &&
            effects[0] is ShoreSprayResolveEffect, "Expected one prepended spray resolve.");
        for (int i = 0; i < original.CompositorEffects.Count; i++)
            Require(effects[i + 1] == original.CompositorEffects[i], "The base effect chain changed order.");
    }

    private async Task Remove(Surf surf)
    {
        surf.QueueFree();
        await ToSignal(surf, Node.SignalName.TreeExited);
        await Frame();
    }

    private async Task Frame() => await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
