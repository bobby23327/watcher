using Godot;
using System;
using System.Threading.Tasks;

public partial class CloudVolume : AsyncSceneTest
{
    private const int ReadbackFrames = 8;
    private const int PixelStride = 4;
    private const float ShoreWindSeconds = 45.0f;
    private const float CloudTopWindSeconds = 90.0f;
    private const float VisibleDifference = 2.0f / 255.0f;
    private const float RepeatTolerance = 0.5f / 255.0f;
    private static readonly Vector3 ShoreEye = new(0, 25, 0);
    private static readonly Vector3 AboveCloudEye = new(0, 5500, 0);
    private static readonly Vector3 TowardCloudBase = new(0.2f, 0.85f, -1.0f);
    private static readonly Vector3 TowardCloudTop = new(0.2f, -0.85f, -1.0f);
    private Camera3D _camera;
    private ShaderMaterial _clouds;

    protected override async Task RunTest()
    {
        if (DisplayServer.GetName() == "headless")
            throw new InvalidOperationException("Cloud readback requires a graphics device.");
        Root.Size = new Vector2I(768, 432);
        var air = GD.Load<PackedScene>("res://world/weather/sky.tscn").Instantiate<MaritimeLight>();
        Root.AddChild(air);
        air.Environment.FogEnabled = false;
        _clouds = air.Clouds;
        _camera = new Camera3D();
        Root.AddChild(_camera);
        var banks = _clouds.GetShaderParameter("vapor").As<Texture2D>();
        using var weatherMap = banks.GetImage();
        if (weatherMap == null)
            await ToSignal(banks, Resource.SignalName.Changed);
        await VerifyShoreView();
        await VerifyDownwardView();
        await VerifyMsaaDepth(air);
        GD.Print("Cloud motion, parallax and shell intersections passed.");
        Quit();
    }

    private async Task VerifyShoreView()
    {
        const float lateralTravelMetres = 300.0f;
        using var initial = await Observe(ShoreEye, TowardCloudBase, 0.0f);
        using var east = await Observe(ShoreEye + Vector3.Right * lateralTravelMetres, TowardCloudBase, 0.0f);
        using var later = await Observe(ShoreEye, TowardCloudBase, ShoreWindSeconds);
        using var returned = await Observe(ShoreEye, TowardCloudBase, 0.0f);
        if (Difference(initial, east) < VisibleDifference || Difference(initial, later) < VisibleDifference)
            throw new InvalidOperationException("Shore clouds must respond to both observer translation and wind.");
        if (Difference(initial, returned) > RepeatTolerance)
            throw new InvalidOperationException("Returning to the same observer and wind phase changed the sky.");
    }

    private async Task VerifyDownwardView()
    {
        using var top = await Observe(AboveCloudEye, TowardCloudTop, 0.0f);
        using var movingTop = await Observe(AboveCloudEye, TowardCloudTop, CloudTopWindSeconds);
        using var below = await Observe(ShoreEye, TowardCloudTop, 0.0f);
        using var movingBelow = await Observe(ShoreEye, TowardCloudTop, CloudTopWindSeconds);
        if (Difference(top, movingTop) < VisibleDifference || Difference(below, movingBelow) > RepeatTolerance)
            throw new InvalidOperationException("A downward ray should see moving clouds only from above the layer.");
    }

    private async Task VerifyMsaaDepth(MaritimeLight air)
    {
        Root.Msaa3D = Viewport.Msaa.Msaa2X;
        _camera.LookAtFromPosition(AboveCloudEye, AboveCloudEye + TowardCloudTop, Vector3.Up);
        var shield = new MeshInstance3D
        {
            Mesh = new QuadMesh { Size = new Vector2(4, 7) },
            MaterialOverride = new StandardMaterial3D { ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded,
                AlbedoColor = Colors.Magenta }
        };
        Root.AddChild(shield);
        shield.GlobalTransform = _camera.GlobalTransform.TranslatedLocal(Vector3.Forward * 10);
        var clouds = air.Compositor;
        air.Compositor = new Compositor();
        using var clear = await Observe(AboveCloudEye, TowardCloudTop, 0.0f);
        air.Compositor = clouds;
        using var cloudy = await Observe(AboveCloudEye, TowardCloudTop, 0.0f);
        int x = cloudy.GetWidth() / 2, y = cloudy.GetHeight() / 2;
        var foreground = clear.GetPixel(x, y);
        var composed = cloudy.GetPixel(x, y);
        if (foreground.R < foreground.G + 0.2f || Distance(foreground, composed) > RepeatTolerance)
            throw new InvalidOperationException("MSAA cloud resolve changed an opaque foreground sample.");
        if (Difference(clear, cloudy) < VisibleDifference)
            throw new InvalidOperationException("The MSAA color resolve lost the cloud behind the foreground silhouette.");
        shield.QueueFree();
    }

    private static float Distance(Color a, Color b) =>
        Mathf.Abs(a.R - b.R) + Mathf.Abs(a.G - b.G) + Mathf.Abs(a.B - b.B);

    private async Task<Image> Observe(Vector3 eye, Vector3 direction, float windSeconds)
    {
        _camera.LookAtFromPosition(eye, eye + direction, Vector3.Up);
        var air = new AirConditions(AirConditions.DefaultBearing, AirConditions.FairSpeed, 0);
        var wind = new CloudWind(air);
        wind.Advance(air, windSeconds);
        wind.ApplyTo(_clouds);
        _clouds.SetShaderParameter("cloud_clock", windSeconds);
        for (int i = 0; i < ReadbackFrames; i++)
            await ToSignal(this, SignalName.ProcessFrame);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        return Root.GetTexture().GetImage();
    }

    private static double Difference(Image first, Image second)
    {
        double sum = 0.0;
        int count = 0;
        for (int y = 0; y < first.GetHeight(); y += PixelStride)
        {
            for (int x = 0; x < first.GetWidth(); x += PixelStride)
            {
                sum += Math.Abs(first.GetPixel(x, y).Luminance - second.GetPixel(x, y).Luminance);
                count++;
            }
        }
        return sum / count;
    }
}
