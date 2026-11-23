using Godot;
using System;
using System.Threading.Tasks;

public partial class SeaCloudShadowTest : AsyncSceneTest
{
    private const int ReadbackFrames = 3;
    private const float MinimumShadowRange = 0.65f;
    private const float MaximumBrdfMeanError = 0.014f;
    private static readonly Vector3 Sunset = new Vector3(-0.855f, 0.131f, 0.503f).Normalized();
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
        await CheckProjection();
        ConfigureRig();
        await CheckLights();
        Quit();
    }

    private async Task CheckProjection()
    {
        _cache.Update(_water, Sunset, Vector2.Zero, 2.0f, 1.0f);
        using var dusk = await GetMap();
        var range = Range(dusk, SeaCloudShadows.MapSide / 2 - 4, SeaCloudShadows.MapSide / 2 + 4);
        if (range.Y - range.X < MinimumShadowRange)
            throw new InvalidOperationException($"Evening cloud gap failed to cast onto the island sea: {range}");
        _cache.Update(_water, Noon, Vector2.Zero, 2.0f, 1.0f);
        using var noon = await GetMap();
        double movingSun = Difference(dusk, noon);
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
    }

    private async Task<Image> Capture(float visibility)
    {
        _water.SetShaderParameter("test_visibility", visibility);
        await WaitForReadback();
        return Root.GetTexture().GetImage();
    }

    private async Task WaitForReadback()
    {
        for (int i = 0; i < ReadbackFrames; i++)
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
