using Godot;
using System;
using System.Threading.Tasks;

public partial class DaylightUpgradeTest : AsyncSceneTest
{
    private const int TimeoutFrames = 180;
    private readonly Vector2I _captureSize = new(640, 400);
    private Weather _weather;
    private MaritimeLight _air;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new NotSupportedException("Integrated daylight requires Forward+.");
        Root.Size = _captureSize;
        Root.Msaa3D = Viewport.Msaa.Msaa2X;
        ConfigureWeather();
        await WaitForDirectionalSky();
        await VerifyActiveLook();
        await VerifyMidnightLighting();
        _weather.QueueFree();
        await ToSignal(_weather, Node.SignalName.TreeExited);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        GD.Print("Integrated physical sky, lunar direction, staggered reflection, SH and optional compositor modes passed.");
        Quit();
    }

    private void ConfigureWeather()
    {
        _weather = GD.Load<PackedScene>("res://world/weather/weather.tscn").Instantiate<Weather>();
        _air = _weather.GetNode<MaritimeLight>("MaritimeAir");
        _air.AtmosphereMode = MaritimeAtmosphereMode.Physical;
        _air.RefractSolarDisc = _air.PerceptualTwilightPalette = true;
        _air.RainScatteringDirectionality = 0.65f;
        _air.SolarContactStrength = 0.16f;
        _air.SolarFirstCascadeMeters = 16f;
        _air.SheetLightningShadows = MaritimeLight.FlashShadowMode.SingleCascade;
        _air.CloudJitter = CloudRenderEffect.JitterMode.SpatiotemporalBlueNoise;
        _air.DisplayMode = MaritimeDisplayMode.SharedAgx;
        _weather.SkyReflectionQuality = SeaSkyReflection.ReflectionQuality.StaggeredGgx;
        _weather.SolarCarrier = SeaCloudShadows.SolarCarrierMode.Unoccluded;
        _weather.DirectionalSkyBlend = 0.25f;
        _weather.GetNode<IslandClock>("Clock").MoonMode = LunarCycleMode.Synodic;
        Root.AddChild(new Camera3D { Position = new(0, 7, 12) });
        Root.AddChild(_weather);
        Require(_weather.Clock.SetRateMultiplier(0) == Error.Ok, "Cannot pause the test weather.");
        _weather.Clock.RestoreVoyageClock(16.85, IslandClock.DaySeconds * 5.0);
    }

    private async Task WaitForDirectionalSky()
    {
        var sampler = _weather.GetNode<SkyDiffuseIrradiance>("SkyDiffuseIrradiance");
        for (int frame = 0; frame < TimeoutFrames && !sampler.HasSample; frame++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        Require(sampler.HasSample && sampler.Coefficients.Mean.IsFinite() && sampler.Coefficients.Mean.LengthSquared() > 0f,
            "Directional sky had no finite nonzero sample.");
    }

    private async Task VerifyActiveLook()
    {
        for (int i = 0; i < 5; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        Require(_air.Flash.DirectionalShadowMode == DirectionalLight3D.ShadowMode.Orthogonal,
            "The sheet-lightning shadow variant was not applied.");
        Require(_air.Clouds.GetShaderParameter("atmosphere_mode").AsInt32() == (int)MaritimeAtmosphereMode.Physical,
            "Physical atmosphere finished without reaching the sky.");
        Require(!_air.Environment.FogEnabled && _air.Environment.VolumetricFogEnabled,
            "Physical aerial perspective did not take over distance fog while preserving native local volume.");
        var moon = _weather.Clock.SampleMoon();
        Require(_air.Clouds.GetShaderParameter("lunar_direction").AsVector3().IsEqualApprox(moon.Direction) &&
            Mathf.IsEqualApprox(_air.Clouds.GetShaderParameter("lunar_brightness").AsSingle(), moon.Brightness),
            "Sky and the lunar clock disagree.");
        var ocean = (ShaderMaterial)_weather.Sea.MaterialOverride;
        Require(ocean.GetShaderParameter("sea_sky_current_ggx").As<Texture2D>() != null &&
            ocean.GetShaderParameter("sky_diffuse_strength").AsSingle() > 0f, "Ocean is missing the selected lighting inputs.");
    }

    private async Task VerifyMidnightLighting()
    {
        var clock = _weather.Clock;
        using var hold = clock.BeginStoryTimeHold(TimeOnly.MinValue);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var light = clock.Daylight;
        Require(light.SunDirection.Y < 0 && _air.Sun.LightEnergy == 0 &&
            _air.Clouds.GetShaderParameter("solar_direction").AsVector3().IsEqualApprox(light.SunDirection) &&
            _air.Clouds.GetShaderParameter("lunar_direction").AsVector3().IsEqualApprox(light.Moon.Direction),
            "Visible sky and direct lighting did not switch to story midnight in the rendered frame.");
        Require(ActiveReflection().GetShaderParameter("solar_direction").AsVector3().IsEqualApprox(light.SunDirection),
            "The reflection atlas did not cut to midnight.");
        await WaitForDirectionalSky();
        await VerifyNightLightning(light);
        hold.Complete();
        Require(clock.Daylight == light, "Full scene daylight changed when the midnight story resumed.");
    }

    private ShaderMaterial ActiveReflection()
    {
        var water = (ShaderMaterial)_weather.Sea.MaterialOverride;
        var current = water.GetShaderParameter("sea_sky_current").As<Texture2D>().GetRid();
        foreach (var child in _weather.GetNode("SeaSkyReflection").GetChildren())
            if (child is SubViewport map && map.GetTexture().GetRid() == current)
                return (ShaderMaterial)map.GetChild<ColorRect>(0).Material;
        throw new InvalidOperationException("The water did not bind a reflection atlas.");
    }

    private async Task VerifyNightLightning(DaylightSample light)
    {
        _weather.ReplayPreview(WeatherPreset.Squall);
        _weather.Clock.SetRateMultiplier(IslandClock.MaxRate);
        for (int frame = 0; frame < TimeoutFrames; frame++)
        {
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            if (_air.Clouds.GetShaderParameter("lightning").AsSingle() <= 0f) continue;
            Require(_weather.Clock.Daylight == light, "Lightning advanced or released the celestial lock.");
            return;
        }
        throw new InvalidOperationException("No storm flash reached the locked midnight sky.");
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
