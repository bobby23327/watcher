using Godot;
using System;
using System.Threading.Tasks;

public partial class WeatherLightContinuity : AsyncSceneTest
{
    private Weather _weather;
    private MaritimeLight _air;
    private ShaderMaterial _water;
    private ShaderMaterial ReflectedSky => (ShaderMaterial)_weather.GetNode<SubViewport>("SeaSkyReflection/SkyMap0").GetChild<ColorRect>(0).Material;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null) throw new NotSupportedException("Cloud continuity requires a graphics device.");
        var observer = new Camera3D();
        Root.AddChild(observer);
        _weather = GD.Load<PackedScene>("res://world/weather/weather.tscn").Instantiate<Weather>();
        Root.AddChild(_weather);
        _air = _weather.GetNode<MaritimeLight>("MaritimeAir");
        _water = (ShaderMaterial)_weather.GetNode<Ocean>("Sea").MaterialOverride;
        _weather.SetProcess(false);
        _weather.Clock.SetProcess(false);
        _weather.Clock.SetHour(15.65);
        _weather.SelectPreset(WeatherPreset.Squall);
        _weather._Process(_weather.TransitionSeconds + 0.1);
        _weather.Clock.SetRateMultiplier(0);
        for (int i = 0; i < 25; i++)
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            _weather._Process(0);
        }
        CheckReplacementLight();
        VerifyPausedEdits();
        // Compare against the replacement texture after its asynchronous readback has completed.
        for (int i = 0; i < 12; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        CheckPublishedLight();
        VerifyWallDiffuseFalloff(observer);
        _weather.QueueFree();
        await ToSignal(_weather, Node.SignalName.TreeExited);
        GD.Print("Paused lighting edits and cloud readback continuity passed.");
        Quit(0);
    }

    private void VerifyWallDiffuseFalloff(Camera3D observer)
    {
        var origin = observer.GlobalPosition;
        float openAmbient = _air.Environment.AmbientLightEnergy;
        if (openAmbient <= 0f) throw new InvalidOperationException("The open scene needs measurable ambient light.");
        _weather.StartCloudWall(0f, seed: 73);
        var front = _air.Clouds.GetShaderParameter("cloud_wall_front").AsVector4();
        var inside = new Vector3(-front.X, 0f, -front.Y);
        float startDistance = _weather.CloudWallDistanceAt(origin);
        (float Depth, float Gain)[] samples = [(-250f, 1f), (0f, 1f), (125f, 0.875f), (250f, 0.6f),
            (375f, 0.325f), (500f, 0.20f), (800f, 0.20f)];
        foreach (var sample in samples)
        {
            observer.GlobalPosition = origin + inside * (sample.Depth + startDistance);
            _weather._Process(0);
            float ambient = _air.Environment.AmbientLightEnergy / openAmbient;
            float carrier = _water.GetShaderParameter("cloud_wall_light_carriers").AsVector3().Z;
            GD.Print($"Wall diffuse at {sample.Depth:F0} m: ambient {ambient:P1}, water carrier {carrier:P1}.");
            if (Mathf.Abs(ambient - sample.Gain) > 0.005f || Mathf.Abs(carrier - sample.Gain) > 0.005f)
                throw new InvalidOperationException($"Expected {sample.Gain:P1} wall diffuse gain at {sample.Depth:F0} m.");
        }
        observer.GlobalPosition = origin;
        _weather.ClearCloudWall();
    }

    private void CheckPublishedLight()
    {
        using var map = _water.GetShaderParameter("sea_cloud_near_later").As<Texture2D>().GetImage();
        int centre = map.GetWidth() / 2;
        float expected = 0;
        for (int y = centre - 1; y <= centre; y++)
        for (int x = centre - 1; x <= centre; x++)
            expected += map.GetPixel(x, y).R * 0.25f;
        float received = _weather.GetNode<SeaCloudShadows>("SeaCloudShadows").IslandTransmission;
        if (!Mathf.IsEqualApprox(received, expected))
            throw new InvalidOperationException($"Replacement cloud readback {received} disagrees with the projection {expected}.");
    }

    private void CheckReplacementLight()
    {
        float before = _air.Sun.LightEnergy;
        _weather.SelectPreset(WeatherPreset.Thundershower);
        _weather._Process(1.0 / 60);
        float pending = _air.Sun.LightEnergy;
        GD.Print($"Covered island sun before / awaiting replacement projection: {before:F5}, {pending:F5}.");
        if (before > 0.10f || !Mathf.IsEqualApprox(before, pending))
            throw new InvalidOperationException("Invalidating an overcast projection flashed the island into full sunlight.");
    }

    private ShaderMaterial ActiveProjection()
    {
        var texture = _water.GetShaderParameter("sea_cloud_later").As<Texture2D>();
        foreach (var child in _weather.GetNode("SeaCloudShadows").GetChildren())
            if (child is SubViewport map && map.GetTexture().GetRid() == texture.GetRid())
                return (ShaderMaterial)map.GetChild<ColorRect>(0).Material;
        throw new InvalidOperationException("Sea has no bound solar projection.");
    }

    private void VerifyPausedEdits()
    {
        _weather.Clock.SetHour(15.70);
        _weather._Process(1.0 / 60);
        var sun = _weather.Clock.SunDirection();
        bool moved = ReflectedSky.GetShaderParameter("solar_direction").AsVector3().IsEqualApprox(sun)
            && ActiveProjection().GetShaderParameter("sun_direction").AsVector3().IsEqualApprox(sun);
        _weather.SetConditions(new AirConditions(25, 20, 40));
        _weather._Process(1.0 / 60);
        var slope = _air.Clouds.GetShaderParameter("rain_slope").AsVector2();
        bool turned = ReflectedSky.GetShaderParameter("rain_slope").AsVector2().IsEqualApprox(slope)
            && ActiveProjection().GetShaderParameter("rain_slope").AsVector2().IsEqualApprox(slope);
        GD.Print($"Paused sky, water reflection and cloud projection agree after time / wind edits: {moved}, {turned}.");
        if (!moved || !turned) throw new InvalidOperationException("A frozen cache missed a change to the visible sky.");
        var map = _water.GetShaderParameter("sea_sky_current").As<Texture2D>().GetRid();
        var cloud = ActiveProjection();
        for (int i = 0; i < 30; i++)
        {
            _weather._Process(1.0 / 60);
            if (map != _water.GetShaderParameter("sea_sky_current").As<Texture2D>().GetRid() || cloud != ActiveProjection())
                throw new InvalidOperationException("An unchanged paused sky was recaptured.");
        }
    }
}
