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
    private const uint LeftPublicLayer = 1u << 3, RightPublicLayer = 1u << 4;
    private const uint LightingLayer = 1u;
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
            await VerifyPublicLayerIsolation();
            await VerifyCaptureOwnership();
        }
        finally
        {
            _scene.QueueFree();
            await ToSignal(_scene, Node.SignalName.TreeExited);
        }
        GD.Print("Shore spray preserved one stable capture, auxiliary visibility, and independent viewport routing.");
        Quit();
    }

    private void Configure()
    {
        Root.Mode = Window.ModeEnum.Windowed;
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.Size = new Vector2I(640, 400);
        Root.HdrOutputRequested = false;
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

    private Surf FrozenSource(float x, Node parent = null, uint? layers = null)
    {
        var surf = GD.Load<PackedScene>("res://world/weather/surf.tscn").Instantiate<Surf>();
        surf.Position = new Vector3(x, 0, 0);
        surf.Visible = false;
        if (layers.HasValue) surf.Layers = layers.Value;
        (parent ?? _scene).AddChild(surf);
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

    private async Task VerifyPublicLayerIsolation()
    {
        uint auxiliaryMask = LeftPublicLayer | LightingLayer;
        var (view, auxiliary) = AddAuxiliaryView(auxiliaryMask);
        _left = FrozenSource(-HalfSeparationMeters, layers: LeftPublicLayer);
        _right = FrozenSource(HalfSeparationMeters, layers: RightPublicLayer);
        uint illumination = _sun.LightCullMask, lightLayers = _sun.Layers;
        using var solo = await Capture(true, false);
        RequireChain(_eye, _base);
        using var soloAuxiliary = SdrReferenceCapture.Read(view);
        using var requestedHalf = await Capture(true, true);
        using var bothAuxiliary = SdrReferenceCapture.Read(view);
        RequireSameImage(soloAuxiliary, bothAuxiliary, "A second coast source appeared in a filtered auxiliary view");
        Require(_eye.Compositor == _base && auxiliary.CullMask == auxiliaryMask && _sun.LightCullMask == illumination &&
            _sun.Layers == lightLayers, "The conflicting public masks left private camera or lighting layers installed.");
        _left.Resolution = _right.Resolution = Surf.SprayResolution.Full;
        using var native = await Capture(true, true);
        RequireSameImage(native, requestedHalf, "The conflicting masks changed the primary native draw");
        _left.Resolution = _right.Resolution = Surf.SprayResolution.Half;
        using var resumed = await Capture(true, false);
        RequireChain(_eye, _base);
        RequireSameImage(solo, resumed, "The primary half capture did not resume after the conflict cleared");
        await Remove(_left);
        await Remove(_right);
        await Remove(view);
    }

    private async Task VerifyCaptureOwnership()
    {
        var (view, auxiliary) = AddAuxiliaryView(LeftPublicLayer | RightPublicLayer | LightingLayer);
        _left = FrozenSource(-HalfSeparationMeters, layers: LeftPublicLayer);
        _right = FrozenSource(HalfSeparationMeters, view, RightPublicLayer);
        using var requestedHalf = await Capture(true, true);
        using var requestedAuxiliary = SdrReferenceCapture.Read(view);
        Require(_eye.Compositor == _base && auxiliary.Compositor == _otherBase,
            "Two capture owners used the same reserved layers in one world.");
        _left.Resolution = _right.Resolution = Surf.SprayResolution.Full;
        using var nativeMain = await Capture(true, true);
        using var nativeAuxiliary = SdrReferenceCapture.Read(view);
        RequireSameImage(nativeMain, requestedHalf, "The primary viewport drew a shared-world source twice");
        RequireSameImage(nativeAuxiliary, requestedAuxiliary, "The auxiliary viewport drew a shared-world source twice");
        _left.Resolution = _right.Resolution = Surf.SprayResolution.Half;
        await Frame();
        await Remove(_right);
        await Frame();
        RequireChain(_eye, _base);
        await Remove(_left);
        await Remove(view);
    }

    private (SubViewport View, Camera3D Eye) AddAuxiliaryView(uint mask)
    {
        var view = new SubViewport { Size = Root.Size, World3D = _eye.GetWorld3D(),
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        var eye = new Camera3D { Fov = _eye.Fov, Near = _eye.Near, Far = _eye.Far, Position = _eye.Position,
            Environment = _eye.Environment, Compositor = _otherBase, CullMask = mask };
        view.AddChild(eye);
        _scene.AddChild(view);
        eye.MakeCurrent();
        return (view, eye);
    }

    private static void RequireSameImage(Image expected, Image actual, string message)
    {
        Require(expected.GetSize() == actual.GetSize(), "The compared view changed size.");
        int differences = 0;
        for (int y = 0; y < expected.GetHeight(); y++)
        for (int x = 0; x < expected.GetWidth(); x++)
        {
            Color delta = actual.GetPixel(x, y) - expected.GetPixel(x, y);
            if (new Vector3(delta.R, delta.G, delta.B).Abs().Length() > ByteRoundingTolerance) differences++;
        }
        Require(differences == 0, $"{message}: {differences} changed pixels.");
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

    private async Task Remove(Node objectInScene)
    {
        objectInScene.QueueFree();
        await ToSignal(objectInScene, Node.SignalName.TreeExited);
        await Frame();
    }

    private async Task Frame() => await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
