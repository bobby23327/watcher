using Godot;
using System;
using System.Threading.Tasks;

public partial class SolarContactShadowTest : AsyncSceneTest
{
    private readonly SubViewport _view = new()
    {
        Size = new Vector2I(480, 300), OwnWorld3D = true, UseHdr2D = true,
        RenderTargetUpdateMode = SubViewport.UpdateMode.Always
    };
    private readonly SolarContactShadows _effect = new();
    private readonly Vector3 _sun = new Vector3(1f, 0.36f, 0.4f).Normalized();
    private Godot.Environment _air;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new NotSupportedException("Contact-shadow pixel comparison requires Forward+.");
        Assemble();
        await Compare(Viewport.Msaa.Disabled);
        await Compare(Viewport.Msaa.Msaa2X);
        _effect.ReleaseOnRenderThread();
        _view.QueueFree();
        await ToSignal(_view, Node.SignalName.TreeExited);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        Quit();
    }

    private void Assemble()
    {
        _air = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = new Color(0.04f, 0.08f, 0.12f) };
        _view.AddChild(new WorldEnvironment { Environment = _air,
            Compositor = new Compositor { CompositorEffects = [_effect] } });
        var eye = new Camera3D { Position = new Vector3(2.6f, 1.9f, 3.8f) };
        _view.AddChild(eye);
        _view.AddChild(Geometry(new Vector3(0, -0.1f, -0.6f), new Vector3(8, 0.2f, 8), Colors.LightGray));
        _view.AddChild(Geometry(new Vector3(0, 0.13f, 0), new Vector3(0.12f, 0.14f, 1.8f), Colors.SaddleBrown));
        Root.AddChild(_view);
        eye.LookAt(new Vector3(0, 0.10f, 0));
    }

    private static MeshInstance3D Geometry(Vector3 position, Vector3 size, Color color) => new()
    {
        Mesh = new BoxMesh { Size = size }, Position = position,
        MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            AlbedoColor = color }
    };

    private async Task Compare(Viewport.Msaa sampling)
    {
        _view.Msaa3D = sampling;
        using var original = await Capture(0f);
        using var contact = await Capture(0.4f);
        int changed = CountDarkened(original, contact);
        if (changed < 20) throw new InvalidOperationException($"{sampling} only darkened {changed} pixels.");
        GD.Print($"Solar contact shadows {sampling}: {changed} darkened pixels.");
    }

    private async Task<Image> Capture(float strength)
    {
        _effect.Publish(_air.GetRid(), _sun, strength);
        for (int frame = 0; frame < 4; frame++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        return _view.GetTexture().GetImage();
    }

    private static int CountDarkened(Image original, Image contact)
    {
        const float Tolerance = 2f / 255f;
        int darkened = 0;
        for (int y = 0; y < original.GetHeight(); y++)
        for (int x = 0; x < original.GetWidth(); x++)
        {
            float difference = original.GetPixel(x, y).R - contact.GetPixel(x, y).R;
            if (!float.IsFinite(difference) || difference < -Tolerance)
                throw new InvalidOperationException($"Invalid contact-shadow output at {x}, {y}: {difference}.");
            if (difference > Tolerance) darkened++;
        }
        return darkened;
    }
}
