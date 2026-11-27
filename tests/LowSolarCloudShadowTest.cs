using Godot;
using System;
using System.Threading.Tasks;

public partial class LowSolarCloudShadowTest : AsyncSceneTest
{
    private const float CliffHeight = 50f;
    private const float Tolerance = 0.003f;
    private const float FarTransmission = 0.75f;
    private const float NearTransmission = 0.25f;
    private const string ProbeShader = """
        shader_type canvas_item;
        render_mode unshaded, blend_disabled;
        #include "res://world/weather/solar_cloud_projection.gdshaderinc"
        uniform vec3 point_m;
        uniform vec3 current_light;
        void fragment() {
            vec2 sunlight = solar_cloud_transmission_and_coverage(point_m, current_light);
            COLOR = vec4(sunlight, 0.0, 1.0);
        }
        """;

    private readonly SeaCloudShadows _cache = new();
    private readonly ShaderMaterial _water = new() { Shader = new Shader { Code = ProbeShader } };

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new NotSupportedException("The low-sun cloud shadow test requires a graphics device.");
        var air = GD.Load<PackedScene>("res://world/weather/sky.tscn").Instantiate<MaritimeLight>();
        var sky = (ShaderMaterial)air.Environment.Sky.SkyMaterial;
        air.Free();
        Root.AddChild(_cache);
        _cache.Setup(sky, _water);
        await VerifyCache();
        VerifyCarrierModes();
        VerifyMoonSampling();
        await VerifyWorldSampling();
        GD.Print("Low-sun cloud receivers, temporal ray metadata and sea-level island probe passed.");
        Quit();
    }

    private async Task VerifyCache()
    {
        foreach (float degrees in new[] { 1f, 2f, 4f })
        {
            var light = LightAt(degrees);
            var center = new Vector2(27f, -44f);
            _cache.Update(_water, light, Vector2.Zero, 100f, 0, 0, center);
            var before = _cache.Capture();
            Require(before.CenterXZ == center && before.Near.LaterProjection == Ray(light, CliffHeight)
                && before.Far.LaterProjection == Ray(light, 0f), $"Invalid near/far geometry at {degrees}°.");
            _cache.Update(_water, LightAt(degrees + 0.1f), Vector2.Zero, 100.33f, 1f / 3f, 1f / 60f, center);
            var throttled = _cache.Capture();
            Require(throttled.Near == before.Near && throttled.Far == before.Far, "20× advanced a projection early.");
            await VerifyIslandProbe();
        }
    }

    private async Task VerifyIslandProbe()
    {
        for (int frame = 0; frame < 6; frame++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        var probe = _cache.GetNode<SubViewport>("IslandCloudProbe");
        var pass = (ShaderMaterial)probe.GetChild<ColorRect>(0).Material;
        Require(pass.GetShaderParameter("shadow_plane_y_m").AsSingle() == 0f, "Island illumination must stay at sea level.");
        using var image = probe.GetTexture().GetImage();
        float direct = (image.GetPixel(0, 0).R + image.GetPixel(0, 1).R
            + image.GetPixel(1, 0).R + image.GetPixel(1, 1).R) * 0.25f;
        Require(Mathf.Abs(_cache.IslandTransmission - direct) < Tolerance, "Island light did not read the independent probe.");
    }

    private void VerifyMoonSampling()
    {
        var sun = -LightAt(9f);
        var moon = new Vector3(0f, 0.5f, Mathf.Sqrt(0.75f));
        var center = Vector2.Zero;
        _cache.Update(_water, sun, new Vector2(1f, 0f), 100f, 0, 0, center, true, moon);
        var lit = _cache.Capture();
        Require(!lit.Active && lit.Near.LaterProjection == Ray(moon, 0f),
            "The night probe must follow the actual moon without applying solar shadows.");
        _cache.Update(_water, sun, new Vector2(1f, 0f), 101f, 1f, 1f, center, true, -moon);
        var unlit = _cache.Capture();
        Require(unlit.Near.Later == lit.Near.Later && _cache.IslandGain == 1f,
            "A moon below sea level must suspend nocturnal sampling.");
    }

    private void VerifyCarrierModes()
    {
        var sun = LightAt(4.1f);
        var center = _cache.Capture().CenterXZ;
        _cache.SolarCarrier = SeaCloudShadows.SolarCarrierMode.Unoccluded;
        _cache.Update(_water, sun, Vector2.Zero, 101f, 0, 0, center);
        Require(_cache.SolarCarrierGain == 1f && _water.GetShaderParameter("island_solar_gain").AsSingle() == 1f,
            "Unoccluded direct lighting must use the original local transmittance.");
        _cache.SolarCarrier = SeaCloudShadows.SolarCarrierMode.IslandSample;
        _cache.Update(_water, sun, Vector2.Zero, 101f, 0, 0, center);
        Require(_cache.SolarCarrierGain == _cache.IslandGain && _water.GetShaderParameter("island_solar_gain").AsSingle() == _cache.IslandGain,
            "Island-sampled direct lighting must preserve the same carrier for the receiver.");
    }

    private async Task VerifyWorldSampling()
    {
        using var material = new ShaderMaterial { Shader = _water.Shader };
        var oldLight = LightAt(1);
        var currentLight = LightAt(4);
        using var nearMap = UniformMap(NearTransmission);
        using var farMap = UniformMap(FarTransmission);
        BindProjection(material, "sea_cloud_near", nearMap, oldLight, CliffHeight);
        BindProjection(material, "sea_cloud", farMap, oldLight, 0f);
        material.SetShaderParameter("sea_cloud_active", 1f);
        material.SetShaderParameter("sea_cloud_near_active", 1f);
        material.SetShaderParameter("current_light", currentLight);
        var probe = new SubViewport { Size = new Vector2I(2, 2), Disable3D = true, UseHdr2D = true };
        probe.AddChild(new ColorRect { Size = probe.Size, Material = material });
        Root.AddChild(probe);
        float cliff = await Sample(probe, material, new Vector3(0f, CliffHeight, 0f));
        float shore = await Sample(probe, material, Vector3.Zero);
        Require(Mathf.Abs(cliff - NearTransmission) < Tolerance, "The lookout did not receive near-map transmission.");
        Require(Mathf.Abs(shore - FarTransmission) < Tolerance, "The shore did not fall back to the unshifted far atlas.");
        await VerifyTemporalRays(probe, material, oldLight);
        probe.QueueFree();
    }

    private async Task VerifyTemporalRays(SubViewport probe, ShaderMaterial material, Vector3 oldLight)
    {
        using var shifted = StepMap();
        material.SetShaderParameter("sea_cloud_near_earlier", shifted);
        material.SetShaderParameter("sea_cloud_near_later", shifted);
        material.SetShaderParameter("sea_cloud_near_earlier_projection", Ray(oldLight, CliffHeight));
        material.SetShaderParameter("sea_cloud_near_later_projection", Ray(LightAt(4), CliffHeight));
        material.SetShaderParameter("sea_cloud_near_blend", 0.5f);
        float mixed = await Sample(probe, material, new Vector3(100f, 53f, 0f));
        Require(Mathf.Abs(mixed - 0.5f) < Tolerance, "The two cached directions did not sample opposite sides of the shadow.");
    }

    private static void BindProjection(ShaderMaterial material, string prefix, Texture2D map, Vector3 light, float height)
    {
        material.SetShaderParameter(prefix + "_earlier", map);
        material.SetShaderParameter(prefix + "_later", map);
        material.SetShaderParameter(prefix + "_earlier_projection", Ray(light, height));
        material.SetShaderParameter(prefix + "_later_projection", Ray(light, height));
    }

    private async Task<float> Sample(SubViewport probe, ShaderMaterial material, Vector3 point)
    {
        material.SetShaderParameter("point_m", point);
        probe.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = probe.GetTexture().GetImage();
        return image.GetPixel(0, 0).R;
    }

    private static ImageTexture UniformMap(float value)
    {
        using var image = Image.CreateEmpty(2, 2, false, Image.Format.Rgbah);
        image.Fill(new Color(value, 0f, 0f, 1f));
        return ImageTexture.CreateFromImage(image);
    }

    private static ImageTexture StepMap()
    {
        using var image = Image.CreateEmpty(64, 2, false, Image.Format.Rgbah);
        image.Fill(Colors.Black);
        image.FillRect(new Rect2I(32, 0, 32, 2), Colors.White);
        return ImageTexture.CreateFromImage(image);
    }

    private static Vector3 LightAt(float elevationDegrees)
    {
        float elevation = Mathf.DegToRad(elevationDegrees);
        return new Vector3(Mathf.Cos(elevation), Mathf.Sin(elevation), 0f);
    }

    private static Vector4 Ray(Vector3 light, float height) => new(light.X, light.Y, light.Z, height);

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }
}
