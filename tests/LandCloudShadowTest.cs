using Godot;
using System;
using System.Threading.Tasks;

public partial class LandCloudShadowTest : AsyncSceneTest
{
    private static readonly Vector2I Size = new(160, 96);
    private static readonly Vector3 SunDirection = new Vector3(0.08f, 0.36f, 0.93f).Normalized();
    private const float MaximumClearError = 0.013f;
    private const string Receiver = """
        #define LAND_CLEARCOAT
        #define LAND_RIM
        #include "res://world/weather/solar_land_light.gdshaderinc"
        """;
    private const string Surface = """
        void fragment() {
            ALBEDO = vec3(0.22, 0.26, 0.35);
            SPECULAR = mix(0.25, 0.62, UV.x);
            METALLIC = 0.72 * UV.y;
            ROUGHNESS = mix(0.15, 0.82, UV.y);
            CLEARCOAT = smoothstep(0.15, 0.80, UV.x);
            CLEARCOAT_ROUGHNESS = 0.54;
            BACKLIGHT = vec3(0.035, 0.020, 0.010);
            RIM = 0.10;
            RIM_TINT = 0.35;
        """;
    private const string Normals = "NORMAL = normalize(vec3((UV.x - 0.5) * 1.6, (UV.y - 0.5) * 0.7, 1.0)); }";
    private const string CloudInputs = """
            land_specular = SPECULAR;
            land_rim = vec2(RIM, RIM_TINT);
            land_coat = vec2(CLEARCOAT, CLEARCOAT_ROUGHNESS);
            land_sun_visibility = solar_cloud_transmission((INV_VIEW_MATRIX * vec4(VERTEX, 1.0)).xyz, solar_direction);
        """;
    private readonly DirectionalLight3D _sun = new();
    private readonly ShaderMaterial _land = new();
    private readonly MeshInstance3D _wall = new();
    private ShaderMaterial _native;
    private ImageTexture _cloud;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new NotSupportedException("Solid cloud shadows require Forward+.");
        Configure();
        using var native = await Capture(_native);
        using var clear = await Capture(_land);
        int width = clear.GetWidth();
        float error = MeanError(clear, native, 0, width);
        if (error > MaximumClearError) throw new InvalidOperationException($"Clear solid BRDF mean error {error:F5}.");
        await VerifyPaintedForm(clear);
        _sun.LightEnergy *= 0.2f;
        BindCloud();
        using var broken = await Capture(_land);
        float shaded = MeanError(clear, broken, width / 8, width / 4);
        float exposed = MeanError(clear, broken, width * 3 / 4, width * 7 / 8);
        var opaque = broken.GetPixel(width / 4, broken.GetHeight() / 2);
        var opening = broken.GetPixel(3 * width / 4, broken.GetHeight() / 2);
        if (shaded < 0.05f || opaque.Luminance > 0.005f || opening.Luminance < 0.05f || exposed > 0.012f)
            throw new InvalidOperationException($"Solar mask failed across the shore: shadow {shaded:F4}, gap {exposed:F4}.");
        await VerifyCliffHeight(broken);
        await VerifyOtherLights();
        GD.Print($"Solid cloud shadows: clear BRDF mean error={error:F5}; shaded patch change={shaded:F4}; gap={exposed:F4}.");
        Quit();
    }

    private async Task VerifyPaintedForm(Image clear)
    {
        var nativeShader = _land.Shader;
        using var painted = new Shader { Code = nativeShader.Code
            .Replace("#define LAND_CLEARCOAT", "#define PAINTED_FORM_LIGHT\n#define LAND_CLEARCOAT")
            .Replace("void fragment()", "uniform float amount;\nvoid fragment()")
            .Replace("land_specular = SPECULAR;", "painted_form_strength = amount;\nland_specular = SPECULAR;") };
        _land.Shader = painted;
        _land.SetShaderParameter("amount", 1f);
        using var grouped = await Capture(_land);
        _land.SetShaderParameter("amount", 0f);
        using var continuous = await Capture(_land);
        float change = MeanError(grouped, continuous, 0, clear.GetWidth());
        if (change < 0.004f || MeanError(continuous, clear, 0, clear.GetWidth()) > 0.002f)
            throw new InvalidOperationException($"Material diffuse response did not follow its paint weight: {change:F5}.");
        _land.Shader = nativeShader;
    }

    private void Configure()
    {
        Root.Size = Size;
        const string Header = "shader_type spatial;\nrender_mode diffuse_burley, specular_schlick_ggx;\n";
        _native = new ShaderMaterial { Shader = new Shader { Code = Header + Surface + "\n" + Normals } };
        _land.Shader = new Shader { Code = Header + Receiver + "\n" + Surface + "\n" + CloudInputs + "\n" + Normals };
        _land.SetShaderParameter("solar_direction", SunDirection);
        _wall.Mesh = new QuadMesh { Size = new Vector2(4, 2.4f) };
        var environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color,
            BackgroundColor = Colors.Black, AmbientLightSource = Godot.Environment.AmbientSource.Disabled,
            ReflectedLightSource = Godot.Environment.ReflectionSource.Disabled, TonemapMode = Godot.Environment.ToneMapper.Linear };
        var camera = new Camera3D { Position = Vector3.Back * 4, Size = 2.4f, Projection = Camera3D.ProjectionType.Orthogonal,
            Environment = environment };
        Root.AddChild(camera);
        Root.AddChild(_wall);
        Root.AddChild(_sun);
        _sun.LightEnergy = 0.7f;
        _sun.LookAtFromPosition(SunDirection * 4f, Vector3.Zero);
    }

    private void BindCloud()
    {
        using var pattern = Image.CreateEmpty(32, 4, false, Image.Format.Rgba8);
        pattern.Fill(Colors.Black);
        pattern.FillRect(new Rect2I(16, 0, 16, 4), Colors.White);
        _cloud = ImageTexture.CreateFromImage(pattern);
        _land.SetShaderParameter("sea_cloud_earlier", _cloud);
        _land.SetShaderParameter("sea_cloud_later", _cloud);
        _land.SetShaderParameter("sea_cloud_domain_m", 6f);
        _land.SetShaderParameter("sea_cloud_active", 1f);
        _land.SetShaderParameter("island_solar_gain", 0.2f);
    }

    private async Task VerifyCliffHeight(Image atShore)
    {
        const float Rise = 6f;
        // Preserve the projected Z coordinate so the same X boundary crosses a raised wall.
        var raised = new Vector3(0, Rise, Rise * SunDirection.Z / SunDirection.Y);
        _wall.Position += raised;
        Root.GetCamera3D().Position += raised;
        using var atCliff = await Capture(_land);
        int x = 5 * atShore.GetWidth() / 8, y = atShore.GetHeight() / 2;
        if (atShore.GetPixel(x, y).Luminance < 0.05f || atCliff.GetPixel(x, y).Luminance > 0.005f)
            throw new InvalidOperationException("A raised receiving point must follow its own ray through the cloud bank.");
        _wall.Position -= raised;
        Root.GetCamera3D().Position -= raised;
    }

    private async Task VerifyOtherLights()
    {
        _sun.Hide();
        var lightning = new DirectionalLight3D { LightEnergy = 0.4f };
        Root.AddChild(lightning);
        lightning.LookAtFromPosition(new Vector3(-1, 1, 2), Vector3.Zero);
        Root.AddChild(new OmniLight3D { Position = new Vector3(1, 1, 2), LightEnergy = 1.5f, OmniRange = 8f });
        using var covered = await Capture(_land);
        _land.SetShaderParameter("sea_cloud_active", 0f);
        using var clear = await Capture(_land);
        using var native = await Capture(_native);
        float error = MeanError(clear, native, 0, clear.GetWidth());
        if (MeanError(clear, covered, 0, clear.GetWidth()) > 0.001f || error > MaximumClearError)
            throw new InvalidOperationException($"Cloud masking corrupted local or lightning BRDF: native error {error:F5}.");
    }

    private async Task<Image> Capture(ShaderMaterial material)
    {
        _wall.MaterialOverride = material;
        for (int i = 0; i < 4; i++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        return Root.GetTexture().GetImage();
    }

    private static float MeanError(Image a, Image b, int first, int end)
    {
        double sum = 0;
        for (int y = 0; y < a.GetHeight(); y++)
        for (int x = first; x < end; x++)
        {
            var delta = a.GetPixel(x, y) - b.GetPixel(x, y);
            sum += Math.Max(Math.Abs(delta.R), Math.Max(Math.Abs(delta.G), Math.Abs(delta.B)));
        }
        return (float)(sum / ((end - first) * a.GetHeight()));
    }
}
