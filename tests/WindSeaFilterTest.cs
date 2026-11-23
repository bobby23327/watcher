using Godot;
using System;
using System.Threading.Tasks;

public partial class WindSeaFilterTest : AsyncSceneTest
{
    private const int ProbeSide = 64;
    private const float NearPixelM = 0.04f;
    private const float FarPixelM = 8.0f;
    private const float MinimumRoughnessGain = 0.05f;
    private const float MaxResidualSlopeRatio = 0.12f;
    private const string ProbeShader = """
        shader_type canvas_item;
        render_mode unshaded, blend_disabled;
        #include "res://world/weather/wind_sea_face.gdshaderinc"
        uniform float pixel_m;
        uniform float calm;
        void fragment() {
            WindFace face = sample_wind_face(FRAGCOORD.xy * pixel_m, 2.2, 0.57, 0.7, calm);
            COLOR = vec4(dot(face.slope, face.slope), face.roughness, 0.0, 1.0);
        }
        """;

    private readonly ShaderMaterial _probe = new();
    private readonly SubViewport _field = new();

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new InvalidOperationException("Wind-sea filtering requires a graphics device.");
        BuildProbe();
        var near = await SamplePatch(NearPixelM, 0.0f);
        var far = await SamplePatch(FarPixelM, 0.0f);
        var calm = await SamplePatch(NearPixelM, 1.0f);
        GD.Print($"Near / far / calm (slope energy, roughness): {near} / {far} / {calm}");
        if (!(near.X > 0 && far.X <= MaxResidualSlopeRatio * near.X && far.Y > near.Y + MinimumRoughnessGain))
            throw new InvalidOperationException("Subpixel slope energy must broaden the reflection as the ripple field recedes.");
        if (!(Mathf.IsZeroApprox(calm.X) && calm.Y > 0 && calm.Y < near.Y))
            throw new InvalidOperationException("Dead calm must keep a smooth, stationary reflection.");
        Quit();
    }

    private void BuildProbe()
    {
        _field.Size = new Vector2I(ProbeSide, ProbeSide);
        _field.Disable3D = true;
        _field.UseHdr2D = true;
        _field.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        Root.AddChild(_field);
        _probe.Shader = new Shader { Code = ProbeShader };
        _probe.SetShaderParameter("wind_sea_detail", GD.Load<Texture2D>("res://world/weather/wind_sea_detail.res"));
        _field.AddChild(new ColorRect { Size = (Vector2)_field.Size, Material = _probe });
    }

    private async Task<Vector2> SamplePatch(float pixelM, float calm)
    {
        _probe.SetShaderParameter("pixel_m", pixelM);
        _probe.SetShaderParameter("calm", calm);
        for (int frame = 0; frame < 3; frame++)
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = _field.GetTexture().GetImage();
        var sum = Vector2.Zero;
        for (int y = 0; y < ProbeSide; y++)
        for (int x = 0; x < ProbeSide; x++)
        {
            var sample = image.GetPixel(x, y);
            sum += new Vector2(sample.R, sample.G);
        }
        return sum / (ProbeSide * ProbeSide);
    }
}
