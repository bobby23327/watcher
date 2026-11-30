using Godot;
using System;
using System.Threading.Tasks;

public partial class RainFieldParity
{
    private const float SaturatedRainMmPerHour = 100f, LandmarkDistanceMetres = 25f, MinimumContrast = 0.30f;
    private const float EyeElevation = 3f, LandmarkSeparation = 3f, CurtainSideMetres = 224f;
    private static readonly Vector3 WhiteoutEye = Vector3.Up * EyeElevation;

    private async Task VerifyWhiteoutRender()
    {
        var view = new SubViewport { OwnWorld3D = true, UseHdr2D = true, Size = new(384, 216),
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        var eye = MakeWhiteoutEye();
        var light = AddLandmark(view, -LandmarkSeparation / 2f, new Color(0.85f, 0.85f, 0.85f));
        var dark = AddLandmark(view, LandmarkSeparation / 2f, new Color(0.08f, 0.08f, 0.08f));
        using var material = new ShaderMaterial { Shader = GD.Load<Shader>("res://world/weather/rain_curtain.gdshader") };
        view.AddChild(new FogVolume { Position = WhiteoutEye, Size = Vector3.One * CurtainSideMetres, Material = material });
        view.AddChild(eye);
        Root.AddChild(view);
        var publisher = new RainFieldMaterials();
        publisher.Bind(material);
        publisher.Publish(new WeatherRainField());
        float reference = await Contrast(view, eye, light, dark);
        var peaked = new WeatherRainField { Whiteout = new(WhiteoutEye.X, WhiteoutEye.Y, WhiteoutEye.Z, 1f) };
        peaked.Begin(SaturatedRainMmPerHour, default);
        publisher.Publish(peaked);
        float retained = await Contrast(view, eye, light, dark) / reference;
        Require(reference > 0.2f && retained >= MinimumContrast && retained < 0.9f,
            $"The rendered 25 m landmark retained {retained:P1} contrast at peak whiteout (dry reference {reference:F3}).");
        publisher.Clear();
        view.QueueFree();
        GD.Print($"Peak whiteout retained {retained:P1} rendered contrast at 25 m.");
    }

    private static Camera3D MakeWhiteoutEye() => new()
    {
        Position = WhiteoutEye,
        Current = true,
        Environment = new Godot.Environment
        {
            BackgroundMode = Godot.Environment.BGMode.Color, BackgroundColor = Colors.Black,
            TonemapMode = Godot.Environment.ToneMapper.Linear, VolumetricFogEnabled = true, VolumetricFogDensity = 0f,
            VolumetricFogLength = CurtainSideMetres / 2f, VolumetricFogTemporalReprojectionEnabled = false
        }
    };

    private static MeshInstance3D AddLandmark(SubViewport view, float lateral, Color pigment)
    {
        var finish = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded, AlbedoColor = pigment };
        var landmark = new MeshInstance3D { Position = new(lateral, EyeElevation, -LandmarkDistanceMetres),
            Mesh = new QuadMesh { Size = new(2, 3), Material = finish } };
        view.AddChild(landmark);
        return landmark;
    }

    private async Task<float> Contrast(SubViewport view, Camera3D eye, MeshInstance3D light, MeshInstance3D dark)
    {
        const int SettlingFrames = 4;
        for (int i = 0; i < SettlingFrames; i++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = view.GetTexture().GetImage();
        var brightPixel = (Vector2I)eye.UnprojectPosition(light.GlobalPosition);
        var darkPixel = (Vector2I)eye.UnprojectPosition(dark.GlobalPosition);
        return image.GetPixelv(brightPixel).Luminance - image.GetPixelv(darkPixel).Luminance;
    }
}
