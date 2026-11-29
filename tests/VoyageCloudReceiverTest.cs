using Godot;
using System;
using System.Threading.Tasks;

public partial class VoyageCloudReceiverTest : AsyncSceneTest
{
    private const string LegacyTower = "res://world/voyage/legacy_watch/lighthouse.tscn";
    private static readonly StringName WallFront = "cloud_wall_front";
    private static readonly Vector4 OpenFront = new(1f, 0f, -2f, 1f);
    private static readonly Vector4 CoveredFront = new(1f, 0f, 2f, 1f);
    private static readonly Vector3 SunDirection = new Vector3(0.1f, 0.35f, 1f).Normalized();

    protected override async Task RunTest()
    {
        var tower = GD.Load<PackedScene>(LegacyTower);
        var first = AddScope();
        var second = AddScope();
        var early = AddTower(tower, first.Coasts, -40f);
        var authored = (ShaderMaterial)early.MaterialOverride;
        CheckFront(early, Vector4.Zero);
        first.Shadows.SetCloudWall(OpenFront, Vector4.Zero);
        second.Shadows.SetCloudWall(CoveredFront, Vector4.Zero);
        first.Shadows.BindVoyageCoasts(first.Coasts);
        second.Shadows.BindVoyageCoasts(second.Coasts);
        CheckFront(early, OpenFront);
        await VerifyLateReceivers(tower, first, second);
        await VerifyShadowReentry(first.Shadows, early, authored);
        if (RenderingServer.GetRenderingDevice() != null)
            await VerifyLocalLight(first, authored);
        first.Shadows.UnbindVoyageCoasts(first.Coasts);
        Check(early.MaterialOverride == authored, "Unbinding did not restore the authored tower material.");
        CheckFront(early, Vector4.Zero);
        second.Shadows.UnbindVoyageCoasts(second.Coasts);
        GD.Print("Streamed cloud light scope, late load, unload and authored material restoration passed.");
        Quit();
    }

    private async Task VerifyLateReceivers(PackedScene tower, Scope first, Scope second)
    {
        var late = AddTower(tower, first.Coasts, -60f);
        var other = AddTower(tower, second.Coasts, 40f);
        await ToSignal(this, SignalName.ProcessFrame);
        CheckFront(late, OpenFront);
        CheckFront(other, CoveredFront);
        Check(late.MaterialOverride != other.MaterialOverride, "Voyages shared an active cloud light material.");
        var branch = late.GetParent();
        first.Coasts.RemoveChild(branch);
        CheckFront(late, Vector4.Zero);
        CheckFront(other, CoveredFront);
        branch.Free();
    }

    private async Task VerifyShadowReentry(SeaCloudShadows shadows, MeshInstance3D receiver, ShaderMaterial authored)
    {
        Root.RemoveChild(shadows);
        Check(receiver.MaterialOverride == authored, "Leaving the tree did not restore the streamed material.");
        Root.AddChild(shadows);
        await ToSignal(this, SignalName.ProcessFrame);
        CheckFront(receiver, OpenFront);
    }

    private Scope AddScope()
    {
        var shadows = new SeaCloudShadows();
        var coasts = new VoyageStreaming();
        Root.AddChild(shadows);
        Root.AddChild(coasts);
        return new(shadows, coasts);
    }

    private static MeshInstance3D AddTower(PackedScene scene, VoyageStreaming coasts, float x)
    {
        var tower = scene.Instantiate<Node3D>();
        tower.Position = Vector3.Right * x;
        coasts.AddChild(tower);
        return tower.GetNode<MeshInstance3D>("Shaft");
    }

    private async Task VerifyLocalLight(Scope scope, ShaderMaterial authored)
    {
        Root.Size = new(160, 96);
        var camera = new Camera3D { Position = Vector3.Back * 5f,
            Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color,
                BackgroundColor = Colors.Black, AmbientLightSource = Godot.Environment.AmbientSource.Color,
                AmbientLightColor = Colors.White, AmbientLightEnergy = 0.2f } };
        Root.AddChild(camera);
        var sun = new DirectionalLight3D { LightEnergy = 1f };
        Root.AddChild(sun);
        sun.LookAtFromPosition(SunDirection * 4f, Vector3.Zero);
        var receiver = new MeshInstance3D { Mesh = new QuadMesh { Size = new(3f, 3f) }, MaterialOverride = authored };
        scope.Coasts.AddChild(receiver);
        await ToSignal(this, SignalName.ProcessFrame);
        CheckFront(receiver, OpenFront);
        ((ShaderMaterial)receiver.MaterialOverride).SetShaderParameter("solar_direction", SunDirection);
        scope.Shadows.SetWallOpenFill(new Color(0.25f, 0.25f, 0.25f));
        float open = await SampleLight();
        scope.Shadows.SetCloudWall(CoveredFront, Vector4.Zero);
        float covered = await SampleLight();
        GD.Print($"Legacy plaster center luminance: clear={open:F4}, covered={covered:F4}.");
        Check(open > 0.05f && covered < open * 0.25f, "The streamed tower shader did not darken under its local cloud wall.");
    }

    private async Task<float> SampleLight()
    {
        for (int i = 0; i < 3; i++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = Root.GetTexture().GetImage();
        return image.GetPixel(image.GetWidth() / 2, image.GetHeight() / 2).Luminance;
    }

    private static void CheckFront(MeshInstance3D receiver, Vector4 expected)
    {
        using var front = ((ShaderMaterial)receiver.MaterialOverride).GetShaderParameter(WallFront);
        var actual = front.VariantType == Variant.Type.Nil ? Vector4.Zero : front.AsVector4();
        Check(actual == expected, $"{receiver.Name} received cloud wall {actual}, expected {expected}.");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private readonly record struct Scope(SeaCloudShadows Shadows, VoyageStreaming Coasts);
}
