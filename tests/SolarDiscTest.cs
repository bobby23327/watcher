using Godot;
using System;
using System.Threading.Tasks;

public partial class SolarDiscTest : AsyncSceneTest
{
    private const float ElevationDegrees = 1.0f;
    private const float ThinBankMoisture = 0.467f;
    private readonly ShaderMaterial _sky = new();
    private readonly SubViewport _view = new() { Size = new Vector2I(240, 160), OwnWorld3D = true,
        UseHdr2D = true, RenderTargetUpdateMode = SubViewport.UpdateMode.Always };

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new NotSupportedException("Solar disc readback requires a graphics device.");
        CheckMoonrise();
        SetUpView();
        float gap = await DiscContrast(0);
        float thin = await DiscContrast(ThinBankMoisture);
        float thick = await DiscContrast(1);
        GD.Print($"One-degree sunset disc contrast, gap={gap:F3}, thin/gap={thin/gap:F3}, thick/gap={thick/gap:F3}.");
        if (gap < 0.1f || thin < 0.1f * gap || thin > 0.85f * gap || Math.Abs(thick) > 0.025f * gap)
            throw new InvalidOperationException("Sunset must retain its disc in cloud gaps, transmit through a thin deck and vanish behind a dense one.");
        Quit();
    }

    private void CheckMoonrise()
    {
        var air = GD.Load<PackedScene>("res://world/weather/sky.tscn").Instantiate<MaritimeLight>();
        Root.AddChild(air);
        var sun = new Vector3(0, 0.062f, 1).Normalized();
        air.Illuminate(sun, Vector2.Zero, 0, 1, rainRate: 0);
        float below = air.Moon.LightEnergy;
        bool hidden = !air.Moon.Visible;
        air.Illuminate(-sun, Vector2.Zero, 0, 1, rainRate: 0);
        GD.Print($"Direct moonlight below / above the horizon: {below:F4}, {air.Moon.LightEnergy:F4}.");
        if (!hidden || below != 0 || !air.Moon.Visible || air.Moon.LightEnergy <= 0)
            throw new InvalidOperationException("Moonlight must reach surfaces only after moonrise.");
        air.Free();
    }

    private void SetUpView()
    {
        float elevation = Mathf.DegToRad(ElevationDegrees);
        var sun = new Vector3(0, Mathf.Sin(elevation), -Mathf.Cos(elevation));
        Root.AddChild(_view);
        _sky.Shader = GD.Load<Shader>("res://world/weather/sky.gdshader");
        _sky.SetShaderParameter("solar_direction", sun);
        using var slice = Image.CreateEmpty(1, 1, false, Image.Format.Rgbaf);
        slice.Fill(new Color(0.4f, 1f, 0f));
        var billows = new ImageTexture3D();
        var result = billows.Create(slice.GetFormat(), 1, 1, 1, false, [slice]);
        if (result != Error.Ok) throw new InvalidOperationException($"Could not create the uniform test cloud: {result}.");
        _sky.SetShaderParameter("billows", billows);
        var air = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Sky, Sky = new Sky { SkyMaterial = _sky },
            TonemapMode = Godot.Environment.ToneMapper.Linear, TonemapExposure = 0.12f };
        _view.AddChild(new WorldEnvironment { Environment = air });
        var eye = new Vector3(0, 2, 0);
        var camera = new Camera3D { Fov = 8f };
        _view.AddChild(camera);
        camera.LookAtFromPosition(eye, eye + sun, Vector3.Up);
    }

    private async Task<float> DiscContrast(float moisture)
    {
        using var bank = Image.CreateEmpty(1, 1, false, Image.Format.Rf);
        bank.Fill(new Color(moisture, 0, 0));
        using var weather = ImageTexture.CreateFromImage(bank);
        _sky.SetShaderParameter("vapor", weather);
        for (int i = 0; i < 4; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = _view.GetTexture().GetImage();
        int x = image.GetWidth() / 2, y = image.GetHeight() / 2;
        // Half a degree left and right samples the same fog path just outside the solar limb.
        const int skyOffsetPixels = 10;
        float outside = (image.GetPixel(x - skyOffsetPixels, y).R + image.GetPixel(x + skyOffsetPixels, y).R) * 0.5f;
        return image.GetPixel(x, y).R - outside;
    }
}
