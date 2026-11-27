using Godot;
using System;
using System.Threading.Tasks;

public partial class BoatHullWetnessTest : AsyncSceneTest
{
    private const string BoatScene = "res://game/voyage/boat/survey_boat.tscn";
    private const string TimberMaterial = "res://game/voyage/boat/deck_timber.tres";

    protected override async Task RunTest()
    {
        var boat = GD.Load<PackedScene>(BoatScene).Instantiate<SurveyBoat>();
        boat.Freeze = true;
        Root.AddChild(boat);
        var mesh = boat.GetNode<MeshInstance3D>(BoatHullWetness.PlatingPath);
        VerifyTimberMaterial(mesh);
        VerifyDrying(mesh);
        if (RenderingServer.GetRenderingDevice() != null) await CheckWetPaint(mesh);
        boat.QueueFree();
        await ToSignal(this, SignalName.ProcessFrame);
        GD.Print("BoatHullWetnessTest passed: launch material binding, independent wet lines, bow wash and drying.");
        Quit();
    }

    private static void VerifyTimberMaterial(MeshInstance3D mesh)
    {
        for (int surface = 0; surface < mesh.Mesh.GetSurfaceCount(); surface++)
            if (mesh.GetActiveMaterial(surface).ResourcePath == TimberMaterial) return;
        throw new InvalidOperationException("The actual launch model does not use the wet timber material.");
    }

    private static void VerifyDrying(MeshInstance3D mesh)
    {
        var calm = new AirConditions(0f, 0f, 0f);
        const float Frame = 0.1f;
        var levels = new Vector2(0.1f, 0.65f);
        var wetness = new BoatHullWetness(mesh, point => point.X > 0 ? levels.Y : levels.X, _ => calm);
        wetness.Advance(Frame, true, Transform3D.Identity);
        float port = ReadSide(mesh, "launch_wet_port").X;
        float starboard = ReadSide(mesh, "launch_wet_starboard").X;
        Require(Mathf.IsEqualApprox(port, 0.1f) && Mathf.IsEqualApprox(starboard, 0.65f), "Each side samples its own wave.");
        levels = Vector2.One * -0.6f;
        wetness.Advance(Frame, true, Transform3D.Identity);
        float receding = ReadSide(mesh, "launch_wet_starboard").X;
        Require(receding < starboard && receding > 0.6f, "Wet paint persists after the wave recedes.");
        wetness.WashBow(1f);
        levels = Vector2.One * 0.4f;
        wetness.Advance(Frame, true, Transform3D.Identity);
        var wash = ReadSide(mesh, "launch_wet_port");
        Require(wash.X > 0.7f && Mathf.IsEqualApprox(wash.Y, 0.4f), "An impact wets the bow locally.");
        wetness.Reset();
        Require(ReadSide(mesh, "launch_wet_port").X < -1f, "Placement discards the previous waterline.");
    }

    private async Task CheckWetPaint(MeshInstance3D mesh)
    {
        Root.ContentScaleMode = Window.ContentScaleModeEnum.Disabled;
        Root.HdrOutputRequested = false;
        Root.Size = new Vector2I(640, 360);
        var eye = new Camera3D { Projection = Camera3D.ProjectionType.Orthogonal, Size = 5.2f,
            Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color,
                BackgroundColor = new(0.15f, 0.18f, 0.21f), AmbientLightSource = Godot.Environment.AmbientSource.Color,
                AmbientLightColor = Colors.White, AmbientLightEnergy = 0.85f } };
        Root.AddChild(eye);
        eye.LookAtFromPosition(new(8f, 2f, 0.8f), new(0f, 0.75f, 0f));
        eye.MakeCurrent();
        var wetness = new BoatHullWetness(mesh, _ => 0.82f, _ => new AirConditions(0f, 0f, 0f));
        wetness.Reset();
        using var dry = await Draw();
        wetness.Advance(0.2f, true, Transform3D.Identity);
        using var wet = await Draw();
        int darkened = CountDarkenedRedPixels(dry, wet);
        Require(darkened > 140, $"The imported red plating did not darken under a wet waterline ({darkened} pixels).");
        GD.Print($"Wet launch paint darkened {darkened} red pixels in the D3D12 view.");
        eye.QueueFree();
    }

    private async Task<Image> Draw()
    {
        for (int frame = 0; frame < 3; frame++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        return Root.GetTexture().GetImage();
    }

    private static int CountDarkenedRedPixels(Image dry, Image wet)
    {
        int pixels = 0;
        for (int y = 0; y < dry.GetHeight(); y++)
        for (int x = 0; x < dry.GetWidth(); x++)
        {
            var original = dry.GetPixel(x, y);
            var damp = wet.GetPixel(x, y);
            if (original.R > original.G * 1.7f && original.R > original.B * 1.7f && original.R - damp.R > 0.018f)
                pixels++;
        }
        return pixels;
    }

    private static Vector4 ReadSide(MeshInstance3D mesh, StringName parameter) =>
        mesh.GetInstanceShaderParameter(parameter).AsVector4();

    private static void Require(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException(detail);
    }
}
