using Godot;
using System;
using System.IO;
using System.Threading.Tasks;

public partial class ShoreSprayEdges : AsyncSceneTest
{
    private const string CaptureRoot = "res://.godot/spray-edge-frames";
    private const int SettleFrames = 5, RockWidthPixels = 218, PileWidthPixels = 8;
    private const float FixtureAge = 0.86f, FixtureEnergy = 0.92f, OccluderRange = 3.25f;
    private static readonly Vector2I Resolution = new(640, 400);
    private static readonly Color Sky = new(0.13f, 0.21f, 0.26f);
    private readonly Node3D _set = new();
    private readonly Godot.Environment _environment = new() { BackgroundMode = Godot.Environment.BGMode.Color,
        BackgroundColor = Sky, AmbientLightSource = Godot.Environment.AmbientSource.Color, AmbientLightColor = Colors.White,
        AmbientLightEnergy = 0.42f, ReflectedLightSource = Godot.Environment.ReflectionSource.Disabled };
    private readonly Camera3D _eye = new() { Fov = 40, Near = 0.05f, Far = 40 };
    private Surf _surf;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null) throw new NotSupportedException("Edge verification requires Forward+.");
        Directory.CreateDirectory(ProjectSettings.GlobalizePath(CaptureRoot));
        ConfigureScene();
        try
        {
            var centre = await LocateSpray();
            await CaptureObject("rock", ShoreSprayEdgeModels.Rock(), centre, RockWidthPixels);
            await CaptureObject("pile", ShoreSprayEdgeModels.Pile(), centre, PileWidthPixels);
        }
        finally
        {
            _set.QueueFree();
            await ToSignal(_set, Node.SignalName.TreeExited);
        }
        GD.Print($"Saved occlusion captures to {CaptureRoot}, {Resolution}, MSAA {Root.Msaa3D}.");
        Quit();
    }

    private void ConfigureScene()
    {
        Root.Mode = Window.ModeEnum.Windowed;
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.Size = Resolution;
        Root.Scaling3DScale = 1;
        Root.UseTaa = false;
        Root.ScreenSpaceAA = Viewport.ScreenSpaceAAEnum.Disabled;
        Root.AddChild(_set);
        _eye.Environment = _environment;
        _set.AddChild(_eye);
        _eye.Position = new Vector3(0, 1.45f, 5.6f);
        _eye.MakeCurrent();
        var sun = new DirectionalLight3D { LightEnergy = 0.8f, RotationDegrees = new Vector3(-32, -23, 0) };
        _set.AddChild(sun);
        _surf = GD.Load<PackedScene>("res://world/weather/surf.tscn").Instantiate<Surf>();
        _set.AddChild(_surf);
        ConfigureFrozenSheet(_surf);
    }

    internal static void ConfigureFrozenSheet(Surf surf)
    {
        surf.BindSea(Vector2.Right);
        surf.Rebuild([new(Vector2.Zero, Vector2.Right, CoastalImpactKind.Rock)]);
        var sheet = new MultiMesh { TransformFormat = MultiMesh.TransformFormatEnum.Transform3D, UseCustomData = true,
            Mesh = surf.Multimesh.Mesh, InstanceCount = 1, CustomAabb = surf.CustomAabb };
        sheet.SetInstanceTransform(0, Transform3D.Identity);
        sheet.SetInstanceCustomData(0, new Color(0, FixtureEnergy, 0, 0.36f));
        surf.Multimesh = sheet;
        var material = (ShaderMaterial)surf.MaterialOverride;
        material.SetShaderParameter("fixed_coastal_cells", false);
        material.SetShaderParameter("coast_from_world", surf.GlobalTransform.AffineInverse());
        material.SetShaderParameter("impact_clock", FixtureAge);
        material.SetShaderParameter("coastal_sky_fill", new Vector3(0.73f, 0.81f, 0.86f));
    }

    private async Task<Vector2> LocateSpray()
    {
        _surf.Resolution = Surf.SprayResolution.Full;
        _surf.Hide();
        using var blank = await Capture("background");
        _surf.Show();
        using var full = await Capture("open-full");
        _surf.Resolution = Surf.SprayResolution.Half;
        using var half = await Capture("open-half");
        var centre = Vector2.Zero;
        float mass = 0;
        for (int y = 0; y < Resolution.Y; y++)
        for (int x = 0; x < Resolution.X; x++)
        {
            float signal = full.GetPixel(x, y).Luminance - blank.GetPixel(x, y).Luminance;
            if (signal <= 0.12f) continue;
            centre += new Vector2(x, y) * signal;
            mass += signal;
        }
        if (mass < 16) throw new InvalidOperationException($"Missing a visible full-resolution spray column, integrated signal {mass}.");
        return centre / mass;
    }

    private async Task CaptureObject(string label, MeshInstance3D obstacle, Vector2 centre, int width)
    {
        _set.AddChild(obstacle);
        var bounds = obstacle.Mesh.GetAabb();
        float pitch = _eye.ProjectPosition(centre + Vector2.Right, OccluderRange).DistanceTo(_eye.ProjectPosition(centre, OccluderRange));
        obstacle.Scale = Vector3.One * (width * pitch / bounds.Size.X);
        var anchor = bounds.GetCenter();
        if (label == "pile") anchor.Y = bounds.Position.Y + 0.84f * bounds.Size.Y;
        for (int phase = 0; phase <= 1; phase++)
        {
            var offset = phase * new Vector2(0.5f, 0.5f);
            obstacle.Position = _eye.ProjectPosition(centre + offset, OccluderRange) - obstacle.Scale * anchor;
            var cull = label == "rock" ? BaseMaterial3D.CullModeEnum.Disabled : PileCullMode(obstacle.Mesh);
            await CapturePhase(obstacle, $"{label}-{phase}", cull);
        }
        obstacle.QueueFree();
        await ToSignal(obstacle, Node.SignalName.TreeExited);
    }

    private static BaseMaterial3D.CullModeEnum PileCullMode(Mesh mesh)
    {
        var mode = ((BaseMaterial3D)mesh.SurfaceGetMaterial(0)).CullMode;
        for (int s = 1; s < mesh.GetSurfaceCount(); s++)
            if (((BaseMaterial3D)mesh.SurfaceGetMaterial(s)).CullMode != mode)
                throw new InvalidOperationException("Use one silhouette material per distinct pile culling mode.");
        return mode;
    }

    private async Task CapturePhase(MeshInstance3D obstacle, string prefix, BaseMaterial3D.CullModeEnum cull)
    {
        using var white = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = Colors.White,
            CullMode = cull };
        _surf.Resolution = Surf.SprayResolution.Full;
        _surf.Hide();
        using var bare = await Capture(prefix + "-bare");
        var finish = obstacle.MaterialOverride;
        obstacle.MaterialOverride = white;
        _environment.BackgroundColor = Colors.Black;
        using var mask = await Capture(prefix + "-mask");
        obstacle.MaterialOverride = finish;
        _environment.BackgroundColor = Sky;
        _surf.Show();
        using var full = await Capture(prefix + "-full");
        _surf.Resolution = Surf.SprayResolution.Half;
        using var half = await Capture(prefix + "-half");
    }

    private async Task<Image> Capture(string label)
    {
        for (int frame = 0; frame < SettleFrames; frame++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var image = SdrReferenceCapture.Read(Root);
        if (image.GetSize() != Resolution) throw new InvalidOperationException($"Unexpected output size {image.GetSize()}.");
        if (image.SavePng($"{CaptureRoot}/{label}.png") != Error.Ok) throw new IOException($"Could not save {label}.");
        return image;
    }
}
