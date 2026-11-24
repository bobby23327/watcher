using Godot;
using System;
using System.Threading.Tasks;

public partial class ShallowCausticsTest : AsyncSceneTest
{
    private static readonly Vector3 ToSun = new Vector3(0.18f, 0.86f, 0.47f).Normalized();
    private readonly Camera3D _eye = new() { Projection = Camera3D.ProjectionType.Orthogonal, Size = 4 };
    private readonly DirectionalLight3D _sun = new();
    private readonly MeshInstance3D _bed = new();
    private ShaderMaterial _sediment;
    private Ocean _ocean;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null) throw new NotSupportedException("Caustic readback requires a GPU.");
        SetUpReceiver();
        await CheckShorelineDepth();
        _sediment.SetShaderParameter("shelf_sky_irradiance", Vector3.Zero);
        PlaceBed(-2);
        using var still = await Capture(0);
        using var focused = await Capture(1);
        _sediment.SetShaderParameter("wave_clock", 0.5f);
        using var moving = await Capture(1);
        float contrast = Difference(still, focused), motion = Difference(focused, moving);
        if (contrast < 0.005f || motion < 0.005f)
            throw new InvalidOperationException($"Shallow sunlight needs moving contrast: {contrast:F5}, {motion:F5}.");
        await VerifyInactive(6, "dry beach");
        await VerifyInactive(-24, "deep water");
        _sediment.SetShaderParameter("solar_direction", -ToSun);
        await VerifyInactive(-2, "moonlight");
        _sediment.SetShaderParameter("solar_direction", ToSun);
        using var shade = Image.CreateEmpty(2, 2, false, Image.Format.Rgba8);
        shade.Fill(Colors.Black);
        var cloud = ImageTexture.CreateFromImage(shade);
        _sediment.SetShaderParameter("sea_cloud_earlier", cloud);
        _sediment.SetShaderParameter("sea_cloud_later", cloud);
        _sediment.SetShaderParameter("sea_cloud_active", 1f);
        await VerifyInactive(-2, "blocked sun with sky illumination disabled");
        GD.Print($"Shallow caustics mean luminance change: modulation {contrast:F5}, motion {motion:F5}.");
        Quit();
    }

    private void SetUpReceiver()
    {
        Root.Size = new Vector2I(256, 192);
        _ocean = GD.Load<PackedScene>("res://world/weather/ocean.tscn").Instantiate<Ocean>();
        _ocean.Visible = false;
        _ocean.ProcessMode = Node.ProcessModeEnum.Disabled;
        Root.AddChild(_ocean);
        _sediment = (ShaderMaterial)GD.Load<ShaderMaterial>("res://world/island/littoral/sediment.tres").Duplicate();
        _ocean.SetOffshoreRise(0);
        _ocean.BindShelf(_sediment);
        _bed.Mesh = new PlaneMesh { Size = Vector2.One * 9, SubdivideWidth = 15, SubdivideDepth = 15 };
        _bed.MaterialOverride = _sediment;
        _eye.Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Color,
            AmbientLightSource = Godot.Environment.AmbientSource.Disabled, ReflectedLightSource = Godot.Environment.ReflectionSource.Disabled };
        Root.AddChild(_bed);
        Root.AddChild(_eye);
        Root.AddChild(_sun);
        _sun.LookAtFromPosition(ToSun * 4, Vector3.Zero);
        _sediment.SetShaderParameter("solar_direction", ToSun);
    }

    private async Task CheckShorelineDepth()
    {
        const string Probe = """
            shader_type canvas_item;
            render_mode unshaded, blend_disabled;
            #include "res://world/weather/shallow_caustics.gdshaderinc"
            void fragment() {
                vec2 p = vec2(-18, 31) + FRAGCOORD.xy * 0.5;
                COLOR = vec4(4.0 + caustic_receiver(vec3(p.x, 0.0, p.y), 1.0).z, 0.0, 0.0, 1.0);
            }
            """;
        var viewport = new SubViewport { Size = new Vector2I(32, 16), Disable3D = true, UseHdr2D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        Root.AddChild(viewport);
        var probe = new ShaderMaterial { ResourceLocalToScene = true, Shader = new Shader { Code = Probe } };
        _ocean.BindShelf(probe);
        viewport.AddChild(new ColorRect { Size = viewport.Size, Material = probe });
        for (int i = 0; i < 4; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var field = viewport.GetTexture().GetImage();
        float maxError = 0;
        for (int y = 0; y < field.GetHeight(); y++)
        for (int x = 0; x < field.GetWidth(); x++)
        {
            var position = new Vector2(-18, 31) + new Vector2(x + 0.5f, y + 0.5f) * 0.5f;
            maxError = Mathf.Max(maxError, Mathf.Abs(field.GetPixel(x, y).R - 4f - _ocean.SampleHeight(position)));
        }
        if (maxError > 0.025f) throw new InvalidOperationException($"Caustic receiver missed the shoreline by {maxError:F4} m.");
        _ocean.BindShelf(_sediment);
        viewport.QueueFree();
    }

    private void PlaceBed(float height)
    {
        _bed.Position = new Vector3(-9, height, 36);
        _eye.LookAtFromPosition(_bed.Position + Vector3.Up * 4, _bed.Position, Vector3.Forward);
    }

    private async Task VerifyInactive(float height, string condition)
    {
        PlaceBed(height);
        using var off = await Capture(0);
        using var on = await Capture(1);
        if (Difference(off, on) > 0.001f) throw new InvalidOperationException($"Caustic light leaked into {condition}.");
    }

    private async Task<Image> Capture(float strength)
    {
        _sediment.SetShaderParameter("caustic_strength", strength);
        for (int i = 0; i < 4; i++) await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        return Root.GetTexture().GetImage();
    }

    private static float Difference(Image a, Image b)
    {
        double sum = 0;
        for (int y = 0; y < a.GetHeight(); y++)
        for (int x = 0; x < a.GetWidth(); x++)
            sum += Math.Abs(a.GetPixel(x, y).Luminance - b.GetPixel(x, y).Luminance);
        return (float)(sum / (a.GetWidth() * a.GetHeight()));
    }
}
