using Godot;
using System;
using System.Threading.Tasks;

public partial class BeaconReflections : AsyncSceneTest
{
    private static readonly Vector3 RedEmitter = new(-0.66f, 5.0f, -1.35f);
    private static readonly Vector3 BlueEmitter = new(0.66f, 5.0f, -1.35f);
    private static readonly Vector3 Eye = new(0.0f, 1.7f, 0.45f);
    private const int WarmupFrames = 12;
    private Camera3D _observer;
    private PorchPuddle _pool;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new InvalidOperationException("The reflection probe requires Forward+ on a graphics device.");
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.Size = new Vector2I(640, 480);
        Root.World3D.Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = Colors.Black, TonemapMode = Godot.Environment.ToneMapper.Aces };
        _pool = GD.Load<PackedScene>("res://world/lighting/reflections/porch_puddle.tscn").Instantiate<PorchPuddle>();
        _pool.Transform = Transform3D.Identity;
        Root.AddChild(_pool);
        _observer = new Camera3D();
        Root.AddChild(_observer);
        _observer.LookAtFromPosition(Eye, Vector3.Zero, Vector3.Forward);
        PopulateOpticsProbe();
        await Settle();
        VerifyPool();
        Root.World3D.Environment.FogSkyAffect = 0.09f;
        await Settle();
        var mirror = _pool.GetNode<Camera3D>("PlanarReflection/MirrorCamera");
        Require(Mathf.IsEqualApprox(mirror.Environment.FogSkyAffect, Root.World3D.Environment.FogSkyAffect),
            "An active puddle kept its old sky fog after the weather changed.");
        await VerifyViewEdge();
        await VerifyImmersion();
        Quit(0);
    }

    private void PopulateOpticsProbe()
    {
        Root.AddChild(new MeshInstance3D { Name = "PoolBase", Mesh = new PlaneMesh { Size = new Vector2(5, 5) },
            Position = Vector3.Down * 0.02f,
            MaterialOverride = new StandardMaterial3D { AlbedoColor = Colors.Black, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded } });
        AddSource(RedEmitter, Colors.Red);
        AddSource(BlueEmitter, Colors.Blue);
        AddSource(new Vector3(0, -0.4f, 0.13f), Colors.Green);
    }

    private async Task VerifyImmersion()
    {
        _observer.Position = Vector3.Down;
        await Settle();
        Require(_pool.GetNode<SubViewport>("PlanarReflection").RenderTargetUpdateMode == SubViewport.UpdateMode.Disabled,
            "Crossing the receiving plane must disable its capture.");
    }

    private async Task VerifyViewEdge()
    {
        var edge = new Camera3D { Fov = 30f, PhysicsInterpolationMode = Node.PhysicsInterpolationModeEnum.Off };
        Root.AddChild(edge);
        var mirror = _pool.GetNode<SubViewport>("PlanarReflection");
        var eye = new Vector3(0, 1.1f, 0.45f);
        edge.LookAtFromPosition(eye, eye + Vector3.Forward);
        edge.MakeCurrent();
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        Require(mirror.RenderTargetUpdateMode == SubViewport.UpdateMode.Disabled,
            "The mirror submitted while the whole receiving plane was off-screen.");

        edge.Position = eye with { Y = 0.25f };
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        Require(!edge.IsPositionInFrustum(_pool.GlobalPosition)
            && mirror.RenderTargetUpdateMode == SubViewport.UpdateMode.Always,
            "A pool edge entered the view before its reflection resumed.");

        edge.Position = eye;
        await VerifyOpeningDraw(mirror);
        _observer.MakeCurrent();
        edge.QueueFree();
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        Require(mirror.RenderTargetUpdateMode == SubViewport.UpdateMode.Always,
            "The mirror failed to resume for the restored gameplay camera.");
    }

    private async Task VerifyOpeningDraw(SubViewport mirror)
    {
        _pool.BeginOpeningDraw(_observer);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        Require(mirror.RenderTargetUpdateMode == SubViewport.UpdateMode.Always,
            "The off-screen gameplay camera disabled the forced opening reflection.");
        _pool.EndOpeningDraw();
    }

    private void VerifyPool()
    {
        var mirror = _pool.GetNode<SubViewport>("PlanarReflection");
        Require(!_observer.IsPositionInFrustum(RedEmitter) && !_observer.IsPositionInFrustum(BlueEmitter),
            "Test lamps must be off-screen.");
        var range = Maximums(mirror.GetTexture().GetImage());
        GD.Print($"Linear reflected peak R/G/B {range}; capture mode {mirror.RenderTargetUpdateMode}.");
        Require(range.X > 2 && range.Z > 2 && range.Y < 0.12f, "Mirror clipped HDR or included submerged geometry.");
        var image = Root.GetTexture().GetImage();
        var red = Patch(image, RedEmitter);
        var blue = Patch(image, BlueEmitter);
        GD.Print($"Puddle reflected red {red} and blue {blue}.");
        Require(red.R > red.B + 0.10f && blue.B > blue.R + 0.10f, "Pool failed orientation or off-screen sampling.");
    }

    private async Task Settle()
    {
        for (int i = 0; i < WarmupFrames; i++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }

    private void AddSource(Vector3 center, Color color)
    {
        var material = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            AlbedoColor = color * 3.0f };
        var mesh = new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.35f, Height = 0.70f },
            MaterialOverride = material, Position = center };
        Root.AddChild(mesh);
    }

    private Color Patch(Image image, Vector3 source)
    {
        var behind = new Vector3(source.X, -source.Y, source.Z);
        var hit = Eye.Lerp(behind, Eye.Y / (Eye.Y + source.Y));
        var pixel = (Vector2I)_observer.UnprojectPosition(hit);
        var total = new Color(0,0,0,0);
        const int radius = 3;
        for (int y = -radius; y <= radius; y++)
            for (int x = -radius; x <= radius; x++)
                total += image.GetPixel(pixel.X + x, pixel.Y + y);
        return total / ((2 * radius + 1) * (2 * radius + 1));
    }

    private static Vector3 Maximums(Image image)
    {
        var maximum = Vector3.Zero;
        for (int y = 0; y < image.GetHeight(); y++)
            for (int x = 0; x < image.GetWidth(); x++)
            {
                var color = image.GetPixel(x, y);
                maximum = maximum.Max(new Vector3(color.R, color.G, color.B));
            }
        return maximum;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
