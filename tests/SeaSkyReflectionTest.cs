using Godot;
using System;
using System.Threading.Tasks;

public partial class SeaSkyReflectionTest : AsyncSceneTest
{
    private const string ProbeCode = """
        shader_type canvas_item;
        render_mode unshaded, blend_disabled;
        #include "res://world/weather/horizon_light.gdshaderinc"
        #include "res://world/weather/sea_sky_reflection.gdshaderinc"
        uniform vec3 sample_ray;
        void fragment() {
            vec3 ray = UV.x < 0.5 ? sample_ray : vec3(-sample_ray.z, sample_ray.y, sample_ray.x);
            COLOR = vec4(sea_sky_radiance(ray, 0.16, 0.0, 0.0), 1.0);
        }
        """;
    private readonly SeaSkyReflection _cache = new();
    private readonly ShaderMaterial _probe = new();
    private readonly Camera3D _eye = new() { Fov = 16f, CullMask = 0 };
    private SubViewport _skyView, _waterView;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null) throw new NotSupportedException("The sky comparison requires Forward+.");
        var air = GD.Load<PackedScene>("res://world/weather/sky.tscn").Instantiate<MaritimeLight>();
        Root.AddChild(air);
        SetUpViews(air);
        Root.AddChild(_cache);
        _cache.Bind(air.Clouds, _probe);
        var vapor = air.Clouds.GetShaderParameter("vapor").As<Texture2D>();
        using var noise = vapor.GetImage();
        if (noise == null) await ToSignal(vapor, Resource.SignalName.Changed);
        await CompareSky(air.Clouds, new Vector3(0.10f, 0.38f, 0.92f).Normalized());
        await CompareSky(air.Clouds, new Vector3(-0.68f, 0.09f, 0.72f).Normalized());
        Quit();
    }

    private void SetUpViews(MaritimeLight air)
    {
        _skyView = new SubViewport { Size = new Vector2I(33, 33), UseHdr2D = true, World3D = new World3D(),
            DebugDraw = Viewport.DebugDrawEnum.InternalBuffer, RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        _eye.Environment = new Godot.Environment { BackgroundMode = Godot.Environment.BGMode.Sky, Sky = air.Environment.Sky };
        _eye.Compositor = air.Compositor;
        MaritimeLight.RendererFor(air.Environment).SetReflection(default, _eye.Environment.GetRid());
        _eye.Position = new Vector3(-10, 3, 32);
        _skyView.AddChild(_eye);
        Root.AddChild(_skyView);
        _waterView = new SubViewport { Size = new Vector2I(4, 2), UseHdr2D = true, Disable3D = true,
            RenderTargetUpdateMode = SubViewport.UpdateMode.Always };
        _probe.Shader = new Shader { Code = ProbeCode };
        _waterView.AddChild(new ColorRect { Size = _waterView.Size, Material = _probe });
        Root.AddChild(_waterView);
    }

    private async Task CompareSky(ShaderMaterial sky, Vector3 sun)
    {
        sky.SetShaderParameter("solar_direction", sun);
        _cache.Update(_eye.Position, sun, WeatherPreset.SeaBreeze, 0, 0);
        float aligned = 0, rotated = 0;
        foreach (float pitch in new[] { 0.23f, 0.57f, 1.03f })
        for (int i = 0; i < 8; i++)
        {
            float yaw = i * Mathf.Tau / 8 + 0.13f;
            var ray = new Vector3(Mathf.Cos(yaw) * Mathf.Cos(pitch), Mathf.Sin(pitch), Mathf.Sin(yaw) * Mathf.Cos(pitch));
            _eye.LookAt(_eye.GlobalPosition + ray, Vector3.Up);
            _probe.SetShaderParameter("sample_ray", ray);
            for (int frame = 0; frame < 3; frame++)
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var reflected = _waterView.GetTexture().GetImage();
            using var visible = _skyView.GetTexture().GetImage();
            Color target = visible.GetPixel(16, 16);
            aligned += ColorError(target, reflected.GetPixel(0, 0));
            rotated += ColorError(target, reflected.GetPixel(3, 0));
        }
        GD.Print($"Sky altitude {sun.Y:F2}, mean reflected RGB error aligned {aligned / 24:F4}, rotated {rotated / 24:F4}.");
        if (!(aligned < rotated * 0.6f && rotated / 24 > 0.025f))
            throw new InvalidOperationException("The water must reflect the visible cloud in the same direction.");
    }

    private static float ColorError(Color a, Color b) =>
        (Mathf.Abs(a.R - b.R) + Mathf.Abs(a.G - b.G) + Mathf.Abs(a.B - b.B)) / 3;
}
