using Godot;
using System;
using System.Threading.Tasks;

public partial class SeaCloudShadowTest : AsyncSceneTest
{
    private const int ReadbackFrames = 3;
    private const float MinimumShadowRange = 0.65f;
    private const float MaximumBrdfMeanError = 0.014f;
    private static readonly Vector3 Sunset = new Vector3(-0.700225f, 0.217752f, 0.679903f).Normalized();
    private static readonly Vector3 Noon = new Vector3(0.0f, 0.36f, 0.93f).Normalized();
    private const string Native = "shader_type spatial; render_mode diffuse_burley, specular_schlick_ggx;";
    private const string Extensions = """
        #include "res://world/weather/sea_scattering.gdshaderinc"
        #include "res://world/weather/sea_cloud_light.gdshaderinc"
        uniform float test_visibility = 1.0;
        """;
    private const string Surface = """
        void fragment(){
            NORMAL=normalize(vec3((UV.x-0.5)*1.4,(UV.y-0.5)*0.55,1.0));
            ROUGHNESS=0.15+0.55*UV.y;
            SPECULAR=sqrt(0.0204/0.16);
            ALBEDO=vec3(0.04,0.14,0.18);
        """;
    private const string WaterColumnSurface = """
        void fragment() {
            float solar_multiplier = sea_cloud_transmission(vec3(0.0));
            SeaMedium medium = sea_water_medium(0.0, 0.0);
            ALBEDO = vec3(0.0);
            EMISSION = sea_water_radiance(medium, vec3(0.0), vec3(0.23, 0.25, 0.20), vec2(6.0, 4.0), solar_multiplier);
        }
        """;
    private const string LampColumnSurface = """
        uniform float test_storm = 0.0;
        uniform float test_column_m = 0.0;
        void fragment() {
            ALBEDO = vec3(0.0);
            sea_light_transmission = vec4(0.0);
            sea_foam_light = vec2(0.0);
            vec3 scatter = sea_lamp_column_scatter(sea_water_medium(test_storm, 0.0), test_column_m);
            sea_column_light = vec4(scatter, 0.0);
        }
        """;
    private readonly ShaderMaterial _water = new();
    private readonly SeaCloudShadows _cache = new();
    private readonly DirectionalLight3D _sun = new();
    private readonly Camera3D _camera = new();
    private readonly MeshInstance3D _plane = new();
    private readonly Vector3 _testSun = new Vector3(0.57f, 0.10f, 0.81f).Normalized();

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new InvalidOperationException("Sea cloud projections require a graphics device.");
        Root.Size = new Vector2I(240, 180);
        var air = GD.Load<PackedScene>("res://world/weather/sky.tscn").Instantiate<MaritimeLight>();
        var sky = (ShaderMaterial)air.Environment.Sky.SkyMaterial;
        air.Free();
        _water.Shader = new Shader { Code = Native + "\n" + Extensions + "\n" + Surface + "sea_sun_visibility=test_visibility;}" };
        Root.AddChild(_cache);
        _cache.Setup(sky, _water);
        var noise = sky.GetShaderParameter("vapor").As<Texture2D>();
        using var ready = noise.GetImage();
        if (ready == null) await ToSignal(noise, Resource.SignalName.Changed);
        await CheckProjection(sky);
        await CheckFairWeatherIsland();
        await CheckAnvilShadow(sky);
        await CheckIslandLightDirection(sky);
        CheckCascadeScheduling();
        ConfigureRig();
        await CheckLights();
        await CheckWaterColumn();
        await CheckLampColumn();
        Quit();
    }

    private async Task CheckFairWeatherIsland()
    {
        const float MaximumCoveredTransmission = 0.7f;
        for (int heading = 0; heading < 8; heading++)
        {
            float angle = heading * Mathf.Tau / 8;
            var sun = new Vector3(Mathf.Cos(angle), 0.18f, Mathf.Sin(angle)).Normalized();
            _cache.Update(_water, sun, Vector2.Zero, 100f, 1f);
            await WaitForIslandSample();
            using var map = _water.GetShaderParameter("sea_cloud_near_later").As<Texture2D>().GetImage();
            int mid = map.GetWidth() / 2;
            float direct = (map.GetPixel(mid, mid).R + map.GetPixel(mid - 1, mid).R
                + map.GetPixel(mid, mid - 1).R + map.GetPixel(mid - 1, mid - 1).R) * 0.25f;
            if (Mathf.Abs(direct - _cache.IslandTransmission) > 0.002f)
                throw new InvalidOperationException("Ordinary cloud cover must drive the island's directional light.");
            if (direct > MaximumCoveredTransmission) continue;
            GD.Print($"Fair-weather cloud over the island: direct transmission {direct:F4}.");
            return;
        }
        throw new InvalidOperationException("The reference sky must contain a shaded heading without a storm cell.");
    }

    private void CheckCascadeScheduling()
    {
        var center = new Vector2(23f, -67f);
        _cache.Update(_water, Noon, Vector2.Zero, 100, 0, 0, center);
        var initial = _cache.Capture();
        if (!initial.Active || initial.CenterXZ != center || initial.Near.DomainMeters != SeaCloudShadows.NearDomainMeters
            || initial.Far.DomainMeters != SeaCloudShadows.DomainMeters || initial.Near.Later == initial.Far.Later)
            throw new InvalidOperationException("Near and offshore shadows require separate projections centered on the station.");
        _cache.Update(_water, Noon, Vector2.Zero, 101, 1, 0.02f, center);
        var throttled = _cache.Capture();
        if (throttled.Near.Later != initial.Near.Later || throttled.Far.Later != initial.Far.Later)
            throw new InvalidOperationException("Fast environmental time bypassed the cloud projection cadence.");
        _cache.Update(_water, Noon, Vector2.Zero, 102, 1, 0.031f, center);
        var near = _cache.Capture();
        if (near.Near.Earlier != initial.Near.Later || near.Near.Later == initial.Near.Later || near.Far.Later != initial.Far.Later)
            throw new InvalidOperationException("The first periodic refresh must advance only the near cascade.");
        _cache.Update(_water, Noon, Vector2.Zero, 103, 1, 0.06f, center);
        var far = _cache.Capture();
        if (far.Near.Later != near.Near.Later || far.Far.Earlier != near.Far.Later || far.Far.Later == near.Far.Later)
            throw new InvalidOperationException("The next periodic refresh must advance only the far cascade.");
    }

    private async Task CheckIslandLightDirection(ShaderMaterial sky)
    {
        sky.SetShaderParameter("storm_cell", new Vector4(-32, 0, 1, 0));
        sky.SetShaderParameter("cell_axis", Vector2.Right);
        var blocked = new Vector3(-1, 0.24f, 0).Normalized();
        var clear = new Vector3(1, 0.24f, 0).Normalized();
        _cache.Update(_water, blocked, Vector2.Zero, 0, 1, true);
        await WaitForIslandSample();
        float shadow = _cache.IslandTransmission;
        _cache.Update(_water, clear, Vector2.Zero, 0, 1, true);
        await WaitForIslandSample();
        float open = _cache.IslandTransmission;
        if (shadow > 0.10 || open < 0.98)
            throw new InvalidOperationException($"Fixed HP storm failed directional light check: {shadow} vs {open}.");
        GD.Print($"Fixed HP storm, same source elevation: island transmission {shadow:F3} (blocked), {open:F3} (clear).");
        sky.SetShaderParameter("storm_cell", Vector4.Zero);
        _cache.Update(_water, clear, Vector2.Zero, 0, 1);
    }

    private async Task CheckAnvilShadow(ShaderMaterial sky)
    {
        _cache.Update(_water, Vector3.Up, Vector2.Zero, 0, 1);
        using var baseline = await GetMap();
        sky.SetShaderParameter("storm_cell", new Vector4(-9, 0, 1, 0));
        sky.SetShaderParameter("cell_axis", Vector2.Right);
        _cache.Update(_water, Vector3.Up, Vector2.Zero, 0, 1);
        using var covered = await GetMap();
        float clearMax = Range(baseline, 0, baseline.GetWidth() - 1).Y;
        float shadowMax = Range(covered, 0, covered.GetWidth() - 1).Y;
        if (clearMax < 0.5f || shadowMax > 0.035f)
            throw new InvalidOperationException($"Anvil failed to shade the sea through low cloud gaps: {clearMax} -> {shadowMax}.");
        sky.SetShaderParameter("storm_cell", Vector4.Zero);
        GD.Print($"Anvil passage: maximum sea sunlight {clearMax:F3} -> {shadowMax:F3}.");
    }

    private async Task CheckProjection(ShaderMaterial sky)
    {
        var transport = new AirConditions(AirConditions.DefaultBearing, AirConditions.GaleSpeed, 0);
        var wind = new CloudWind(transport);
        wind.Advance(transport, 2.0f);
        sky.SetShaderParameter("cloud_drift", wind.LowDriftKm);
        _cache.Update(_water, Sunset, Vector2.Zero, 2.0f, 1.0f);
        using var dusk = await GetMap();
        await CheckCloudBands(dusk, sky);
        var range = Range(dusk, SeaCloudShadows.MapSide / 2 - 4, SeaCloudShadows.MapSide / 2 + 4);
        if (range.Y - range.X < MinimumShadowRange)
            throw new InvalidOperationException($"Evening cloud gap failed to cast onto the island sea: {range}");
        _cache.Update(_water, Noon, Vector2.Zero, 2.0f, 1.0f);
        using var noon = await GetMap();
        double movingSun = Difference(dusk, noon);
        wind.Advance(transport, 98.0f);
        sky.SetShaderParameter("cloud_drift", wind.LowDriftKm);
        _cache.Update(_water, Noon, Vector2.Zero, 100.0f, 1.0f);
        using var windy = await GetMap();
        double movingCloud = Difference(noon, windy);
        if (Math.Min(movingSun, movingCloud) < 0.04)
            throw new InvalidOperationException("Projected sunlight must follow the sun and the advected sky.");
        _cache.Update(_water, -Noon, Vector2.Zero, 100.0f, 0.1f);
        if (_water.GetShaderParameter("sea_cloud_active").AsSingle() != 0)
            throw new InvalidOperationException("Sunless water must stop using the day map.");
        GD.Print($"Evening island T={range}; mean map change sun={movingSun:F3}, wind={movingCloud:F3}.");
    }

    private async Task CheckCloudBands(Image projection, ShaderMaterial sky)
    {
        var material = new ShaderMaterial { Shader = GD.Load<Shader>("res://tests/sea_cloud_reference.gdshader") };
        material.SetShaderParameter("sun_direction", Sunset);
        material.SetShaderParameter("cloud_clock", 2.0f);
        material.SetShaderParameter("cloud_drift", sky.GetShaderParameter("cloud_drift"));
        material.SetShaderParameter("shadow_domain_m", SeaCloudShadows.DomainMeters);
        material.SetShaderParameter("vapor", sky.GetShaderParameter("vapor"));
        material.SetShaderParameter("billows", sky.GetShaderParameter("billows"));
        var field = new SubViewport { Size = projection.GetSize(), Disable3D = true, UseHdr2D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Once };
        field.AddChild(new ColorRect { Size = field.Size, Material = material });
        Root.AddChild(field);
        await WaitForReadback();
        using var reference = field.GetTexture().GetImage();
        var result = EvaluateBands(reference, projection);
        field.QueueFree();
        GD.Print($"Two-band reference: mean error {result.X:F4}, peak scud shadow {result.Y:F3}, error there {result.Z:F3}.");
        if (result.X > 0.02f || result.Y < 0.15f || result.Z > 0.12f)
            throw new InvalidOperationException("Sea projection must reproduce the additional low-cloud shadow under sunlit gaps.");
    }

    private static Vector3 EvaluateBands(Image reference, Image projection)
    {
        var result = Vector3.Zero;
        for (int y = 0; y < reference.GetHeight(); y++)
        for (int x = 0; x < reference.GetWidth(); x++)
        {
            var bands = reference.GetPixel(x, y);
            float predicted = bands.R * bands.G;
            float error = Mathf.Abs(predicted - projection.GetPixel(x, y).R);
            result.X += error;
            float scudShadow = bands.R - predicted;
            if (scudShadow > result.Y)
            {
                result.Y = scudShadow;
                result.Z = error;
            }
        }
        result.X /= reference.GetWidth() * reference.GetHeight();
        return result;
    }
    private async Task<Image> GetMap()
    {
        await WaitForReadback();
        return _water.GetShaderParameter("sea_cloud_later").As<Texture2D>().GetImage();
    }

    private void ConfigureRig()
    {
        _plane.Mesh = new QuadMesh { Size = new Vector2(4.0f, 3.0f) };
        _plane.MaterialOverride = _water;
        _camera.Projection = Camera3D.ProjectionType.Orthogonal;
        _camera.Size = 3.0f;
        _camera.Position = Vector3.Back * 4.0f;
        _camera.Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = Colors.Black, AmbientLightSource = Godot.Environment.AmbientSource.Disabled,
            ReflectedLightSource = Godot.Environment.ReflectionSource.Disabled, TonemapMode = Godot.Environment.ToneMapper.Linear };
        _sun.LightEnergy = 0.65f;
        Root.AddChild(_camera);
        Root.AddChild(_plane);
        Root.AddChild(_sun);
        _sun.LookAtFromPosition(_testSun * 4.0f, Vector3.Zero);
        _water.SetShaderParameter("sea_scatter_to_sun", _testSun);
    }

    private async Task CheckLights()
    {
        using var clear = await Capture(1.0f);
        using var shadow = await Capture(0.12f);
        var custom = _water.Shader;
        _water.Shader = new Shader { Code = Native + "\n" + Surface + "}" };
        using var engine = await Capture(1.0f);
        _water.Shader = custom;
        double error = Difference(clear, engine);
        if (error > MaximumBrdfMeanError || Difference(clear, shadow) < 0.035)
            throw new InvalidOperationException($"Ocean solar BRDF diverges from clear native lighting (mean {error:F4}) or lacks a shadow.");
        _sun.Visible = false;
        var lamp = new OmniLight3D { Position = new Vector3(1, 1, 2), LightEnergy = 2.0f, OmniRange = 12.0f };
        Root.AddChild(lamp);
        using var localClear = await Capture(1.0f);
        using var localShadow = await Capture(0.12f);
        if (Difference(localClear, localShadow) > 0.001 || localClear.GetPixel(120, 90).Luminance < 0.025)
            throw new InvalidOperationException("Clouds must preserve local marine lights.");
        GD.Print($"Native vs clear sea BRDF mean={error:F4}; solar mask change={Difference(clear,shadow):F4}; local lamp change={Difference(localClear,localShadow):F4}.");
        lamp.QueueFree();
    }

    private async Task<Image> Capture(float visibility)
    {
        _water.SetShaderParameter("test_visibility", visibility);
        await WaitForReadback();
        return Root.GetTexture().GetImage();
    }

    private async Task CheckWaterColumn()
    {
        const float LocalTransmission = 0.72f;
        _sun.Visible = false;
        _water.Shader = new Shader { Code = "shader_type spatial; render_mode ambient_light_disabled;\n" +
            Extensions + "\n" + WaterColumnSurface };
        using var map = Image.CreateEmpty(1, 1, false, Image.Format.Rf);
        map.Fill(new Color(LocalTransmission, 0f, 0f));
        using var projection = ImageTexture.CreateFromImage(map);
        _water.SetShaderParameter("sea_cloud_later", projection);
        _water.SetShaderParameter("sea_cloud_active", 1f);
        _water.SetShaderParameter("sea_cloud_near_active", 0f);
        _water.SetShaderParameter("sea_cloud_blend", 1f);
        await CheckColumnAtLowSun(Vector3.Right);
        await CheckColumnAtLowSun(Vector3.Left);
    }

    private async Task CheckColumnAtLowSun(Vector3 heading)
    {
        const float LowSunSlope = 0.1725f;
        const float ClearIslandGain = 0.90f;
        const float ShadedIslandGain = 0.40f;
        const float MinimumBedBlue = 0.05f;
        const float MaximumRgbDifference = 0.002f;
        _water.SetShaderParameter("sea_scatter_to_sun", (heading + Vector3.Up * LowSunSlope).Normalized());
        var clear = await ReadColumn(ClearIslandGain);
        var shaded = await ReadColumn(ShadedIslandGain);
        var delta = clear - shaded;
        float difference = Mathf.Abs(delta.R) + Mathf.Abs(delta.G) + Mathf.Abs(delta.B);
        GD.Print($"Low sun heading {heading}, clear island {clear}, shaded island {shaded}.");
        if (!(clear.B >= MinimumBedBlue && difference <= MaximumRgbDifference))
            throw new InvalidOperationException("The water column's absorption must depend on local transmission at low sun.");
    }

    private async Task<Color> ReadColumn(float islandGain)
    {
        _water.SetShaderParameter("island_solar_gain", islandGain);
        await WaitForReadback();
        using var image = Root.GetTexture().GetImage();
        return image.GetPixelv(image.GetSize() / 2);
    }

    private async Task CheckLampColumn()
    {
        const float ThinColumnMeters = 0.15f;
        const float DeepColumnMeters = 12.0f;
        const float MinimumDeepGreen = 0.05f;
        const float MinimumHueChange = 0.02f;
        _water.Shader = new Shader { Code = "shader_type spatial; render_mode ambient_light_disabled;\n" +
            "#define AERATED_FOAM_LIGHT\n#define LOCAL_WATER_SCATTER\n" + Extensions + LampColumnSurface };
        var lamp = new SpotLight3D { Position = Vector3.Back * 2.0f, LightEnergy = 0.75f, LightSpecular = 0.0f, SpotRange = 10.0f };
        Root.AddChild(lamp);
        var dry = await ReadLampColumn(0.0f, 0.0f);
        var thin = await ReadLampColumn(0.0f, ThinColumnMeters);
        var clear = await ReadLampColumn(0.0f, DeepColumnMeters);
        var storm = await ReadLampColumn(1.0f, DeepColumnMeters);
        lamp.QueueFree();
        GD.Print($"Lamp water column: dry {dry}, thin {thin}, clear {clear}, storm {storm}.");
        if (dry.Luminance > 0.001f || thin.G <= dry.G || thin.G >= clear.G || clear.G < MinimumDeepGreen)
            throw new InvalidOperationException("Lamp scattering must brighten with water depth and vanish in the dry column.");
        if (storm.G < MinimumDeepGreen || storm.B / storm.G + MinimumHueChange >= clear.B / clear.G ||
            thin.R / thin.G <= clear.R / clear.G + MinimumHueChange)
            throw new InvalidOperationException("Water depth and storm optics must change the color of the scattered lamp light.");
    }

    private async Task<Color> ReadLampColumn(float storm, float depthMeters)
    {
        _water.SetShaderParameter("test_storm", storm);
        _water.SetShaderParameter("test_column_m", depthMeters);
        await WaitForReadback();
        using var image = Root.GetTexture().GetImage();
        return image.GetPixelv(image.GetSize() / 2);
    }

    private async Task WaitForReadback()
    {
        for (int i = 0; i < ReadbackFrames; i++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }

    private async Task WaitForIslandSample()
    {
        int frames = (int)RenderingServer.GetRenderingDevice().GetFrameDelay() + ReadbackFrames;
        for (int frame = 0; frame < frames; frame++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
    }

    private static Vector2 Range(Image image, int low, int high)
    {
        var range = new Vector2(1, 0);
        for (int y = low; y <= high; y++)
        for (int x = low; x <= high; x++)
        {
            var value = image.GetPixel(x, y).R;
            range = new Vector2(Mathf.Min(value, range.X), Mathf.Max(value, range.Y));
        }
        return range;
    }

    private static double Difference(Image a, Image b)
    {
        double sum = 0;
        for (int y = 0; y < a.GetHeight(); y++)
        for (int x = 0; x < a.GetWidth(); x++)
            sum += Math.Abs(a.GetPixel(x, y).Luminance - b.GetPixel(x, y).Luminance);
        return sum / (a.GetWidth() * a.GetHeight());
    }
}
