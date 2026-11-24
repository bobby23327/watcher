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
    private MeshInstance3D _submerged;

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
        await VerifyImmersion();
        await VerifySea();
        Quit(0);
    }

    private void PopulateOpticsProbe()
    {
        Root.AddChild(new MeshInstance3D { Name = "PoolBase", Mesh = new PlaneMesh { Size = new Vector2(5, 5) },
            Position = Vector3.Down * 0.02f,
            MaterialOverride = new StandardMaterial3D { AlbedoColor = Colors.Black, ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded } });
        AddSource(RedEmitter, Colors.Red);
        AddSource(BlueEmitter, Colors.Blue);
        _submerged = AddSource(new Vector3(0, -0.4f, 0.13f), Colors.Green);
    }

    private async Task VerifyImmersion()
    {
        _observer.Position = Vector3.Down;
        await Settle();
        Require(_pool.GetNode<SubViewport>("PlanarReflection").RenderTargetUpdateMode == SubViewport.UpdateMode.Disabled,
            "Crossing the receiving plane must disable its capture.");
        _observer.LookAtFromPosition(Eye, Vector3.Zero, Vector3.Forward);
    }

    private async Task VerifySea()
    {
        _pool.Visible = false;
        _submerged.Visible = false;
        Root.GetNode<MeshInstance3D>("PoolBase").Visible = false;
        var sea = GD.Load<PackedScene>("res://world/weather/ocean.tscn").Instantiate<Ocean>();
        Root.AddChild(sea);
        sea.SetSeaState(Vector2.Down);
        await Settle();
        var reflected = Root.GetTexture().GetImage();
        var peak = Maximums(sea.GetNode<SubViewport>("PlanarReflection").GetTexture().GetImage());
        GD.Print("Sea mirror peak ", peak);
        var red = Patch(reflected, RedEmitter);
        var blue = Patch(reflected, BlueEmitter);
        GD.Print($"Dead calm reflected red {red} and blue {blue}.");
        Require(red.R > red.B + 0.035f && blue.B > blue.R + 0.035f, "Sea lost the off-screen lights.");
        await VerifyGroundSuspension(sea);
        sea.SetSeaState(Vector2.Right);
        await Settle();
        Require(sea.GetNode<SubViewport>("PlanarReflection").RenderTargetUpdateMode == SubViewport.UpdateMode.Disabled,
            "Storm sea retained its planar capture.");
    }

    private async Task VerifyGroundSuspension(Ocean sea)
    {
        AddTerrain("cliff_collision");
        AddTerrain("tower_paving_collision");
        AddTerrain("south_ramp");
        var fitting = new StaticBody3D { Position = new Vector3(0.72f, 22.12f, 6.64f) };
        fitting.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = Vector3.One * 0.2f } });
        Root.AddChild(fitting);
        _observer.LookAtFromPosition(new Vector3(0.8f, 23.62f, 7.4f), new Vector3(0.72f, 22.004f, 6.64f));
        var mirror = sea.GetNode<SubViewport>("PlanarReflection");
        await ToSignal(CreateTimer(0.85), SceneTreeTimer.SignalName.Timeout);
        Require(mirror.RenderTargetUpdateMode == SubViewport.UpdateMode.Disabled && mirror.Size == new Vector2I(2, 2),
            "South landing retained open-ocean rendering or render buffers while dry ground filled the frame.");
        _observer.LookAtFromPosition(new Vector3(-68, 4.9f, 20), new Vector3(-8, 12, 0));
        await Settle();
        Require(mirror.RenderTargetUpdateMode == SubViewport.UpdateMode.Always && mirror.Size.X > 2,
            "Turning back to open water failed to restore the capture.");
    }

    private void AddTerrain(string name)
    {
        var ground = new StaticBody3D();
        ground.AddToGroup("island_walkable");
        ground.AddChild(new CollisionShape3D
            { Shape = GD.Load<Shape3D>($"res://world/island/meshes/{name}.res") });
        Root.AddChild(ground);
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

    private MeshInstance3D AddSource(Vector3 center, Color color)
    {
        var material = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
            AlbedoColor = color * 3.0f };
        var mesh = new MeshInstance3D { Mesh = new SphereMesh { Radius = 0.35f, Height = 0.70f },
            MaterialOverride = material, Position = center };
        Root.AddChild(mesh);
        return mesh;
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
