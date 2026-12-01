using Godot;
using System;
using System.Threading.Tasks;

public partial class CloudWallSunsetTest : AsyncSceneTest
{
    private const double LateSunHour = 16.85;
    private const float FrontDistanceMeters = 8000f;
    private const float EyeHeightMeters = 4f;
    private const float CameraFovDegrees = 45f;
    private const int Seed = 73;
    private const int SettleFrames = 24;
    private const int PixelStride = 4;
    private const float MaximumBlockedBeam = 0.01f;
    private const float MinimumOpenWarmth = 0.05f;
    private const float MaximumBlockedWarmthFraction = 0.25f;
    private const float MinimumOppositeWarmthFraction = 0.75f;
    private const string CaptureDirectory = "user://cloud-wall-sunset";
    private static readonly StringName WallCarriers = "cloud_wall_light_carriers";
    private static readonly Vector2I SunsetViewSize = new(720, 420);
    private static readonly Vector2 SkyRows = new(0f, 0.34f);
    private static readonly Vector2 WaterRows = new(0.53f, 0.88f);
    private readonly record struct Sunset(float Beam, float SkyWarmth, float WaterWarmth);
    private Weather _weather;
    private ShaderMaterial _water;
    private Vector3 _sun;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new NotSupportedException("Cloud wall sunset requires Forward+.");
        SetUpWeather();
        var open = await SampleSunset("open");
        float facing = WindFacingSun();
        PlaceFront(facing);
        var blocked = await SampleSunset("blocked");
        PlaceFront(Mathf.PosMod(facing + 180f, 360f));
        var opposite = await SampleSunset("opposite");
        if (open.Beam != 1f || opposite.Beam != 1f || blocked.Beam > MaximumBlockedBeam)
            throw new InvalidOperationException("An approaching wall must extinguish the low beam in its own direction.");
        VerifyWarmth("sky", open.SkyWarmth, blocked.SkyWarmth, opposite.SkyWarmth);
        VerifyWarmth("water", open.WaterWarmth, blocked.WaterWarmth, opposite.WaterWarmth);
        Quit();
    }

    private void SetUpWeather()
    {
        Root.Size = SunsetViewSize;
        var eye = new Camera3D { Position = Vector3.Up * EyeHeightMeters, Fov = CameraFovDegrees };
        Root.AddChild(eye);
        _weather = GD.Load<PackedScene>("res://world/weather/weather.tscn").Instantiate<Weather>();
        _weather.SolarCarrier = SeaCloudShadows.SolarCarrierMode.Unoccluded;
        Root.AddChild(_weather);
        _weather.SetProcess(false);
        _weather.Clock.SetProcess(false);
        if (_weather.Clock.SetHour(LateSunHour) != Error.Ok)
            throw new InvalidOperationException("The fixed sunset hour is invalid.");
        _sun = _weather.Clock.SunDirection();
        eye.LookAt(eye.Position + _sun);
        _water = (ShaderMaterial)_weather.GetNode<Ocean>("Sea").MaterialOverride;
    }

    private float WindFacingSun() => Mathf.PosMod(Mathf.RadToDeg(Mathf.Atan2(_sun.X, -_sun.Z)), 360f);

    private void PlaceFront(float fromDegrees) =>
        _weather.RestoreCloudWall(new(fromDegrees, -FrontDistanceMeters, Weather.DefaultCloudWallSpeedMetersPerSecond, Seed, 0d));

    private async Task<Sunset> SampleSunset(string captureName)
    {
        _weather._Process(0);
        for (int frame = 0; frame < SettleFrames; frame++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = Root.GetTexture().GetImage();
        if (image == null || image.IsEmpty())
            throw new InvalidOperationException("The sunset comparison needs a rendered frame.");
        if (Array.IndexOf(OS.GetCmdlineUserArgs(), "capture") >= 0) SaveFrame(captureName, image);
        float beam = _water.GetShaderParameter(WallCarriers).AsVector3().X;
        var sample = new Sunset(beam, Warmth(image, SkyRows), Warmth(image, WaterRows));
        GD.Print($"Sunset {captureName}: beam={sample.Beam:F4}, sky warmth={sample.SkyWarmth:F4}, water warmth={sample.WaterWarmth:F4}.");
        return sample;
    }

    private static float Warmth(Image image, Vector2 rows)
    {
        float warmth = 0f;
        int count = 0;
        int height = image.GetHeight();
        int width = image.GetWidth();
        for (int y = (int)(rows.X * height); y < (int)(rows.Y * height); y += PixelStride)
        for (int x = 0; x < width; x += PixelStride)
        {
            var color = image.GetPixel(x, y);
            warmth += Mathf.Max(0f, color.R - color.B);
            count++;
        }
        return warmth / count;
    }

    private static void VerifyWarmth(string surface, float open, float blocked, float opposite)
    {
        if (open < MinimumOpenWarmth || blocked > open * MaximumBlockedWarmthFraction ||
            opposite < open * MinimumOppositeWarmthFraction)
            throw new InvalidOperationException($"The wall should only remove the direct sunset warmth from the {surface} it screens.");
    }

    private static void SaveFrame(string name, Image image)
    {
        var result = DirAccess.MakeDirRecursiveAbsolute(CaptureDirectory);
        if (result != Error.Ok) throw new InvalidOperationException($"Cannot create sunset capture directory: {result}.");
        result = image.SavePng($"{CaptureDirectory}/{name}.png");
        if (result != Error.Ok) throw new InvalidOperationException($"Cannot save {name} sunset capture: {result}.");
    }
}
