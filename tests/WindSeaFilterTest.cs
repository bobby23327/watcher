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
    private const float WindrowPixelM = 0.11f;
    private const float WindrowOnsetSpeedMps = 12.0f;
    private const float WindrowAspectThreshold = 2.0f;
    private const string ProbeShader = """
        shader_type canvas_item;
        render_mode unshaded, blend_disabled;
        #include "res://world/weather/wind_sea_face.gdshaderinc"
        uniform float pixel_m;
        uniform float calm;
        uniform bool measure_windrows;
        uniform float wind_speed_mps;
        void fragment() {
            vec2 parcel = FRAGCOORD.xy * pixel_m;
            if (measure_windrows) {
                float cover = windrow_cover(parcel, vec2(1.0, 0.0), 2.2) * windrow_forcing(wind_speed_mps);
                COLOR = vec4(abs(dFdx(cover)), abs(dFdy(cover)), 0.0, 1.0);
            } else {
                WindFace face = sample_wind_face(parcel, 2.2, 0.57, 0.7, calm);
                COLOR = vec4(dot(face.slope, face.slope), face.roughness, 0.0, 1.0);
            }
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
        await CheckWindrows();
        Quit();
    }

    private async Task CheckWindrows()
    {
        _probe.SetShaderParameter("measure_windrows", true);
        _probe.SetShaderParameter("wind_speed_mps", WindrowOnsetSpeedMps);
        var onset = await SamplePatch(WindrowPixelM, 0);
        _probe.SetShaderParameter("wind_speed_mps", HorizontalWind.GaleSpeed);
        var gale = await SamplePatch(WindrowPixelM, 0);
        GD.Print($"Windrow along/across gradients at onset and gale: {onset}, {gale}.");
        if (!onset.IsZeroApprox() || gale.X <= 0 || gale.Y < WindrowAspectThreshold * gale.X)
            throw new InvalidOperationException("Only gale foam should present elongated, wind-aligned convergence lines.");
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
        _probe.SetShaderParameter("breakup", GD.Load<Texture2D>("res://world/weather/marine_noise.tres"));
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
