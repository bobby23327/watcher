using Godot;
using System;
using System.Threading.Tasks;

public partial class CalmCrossSwellRenderTest : AsyncSceneTest
{
    private const int Side = 40;
    private const float Width = 21f, ClockSeconds = 480.125f, GridSpacing = 0.22f;
    private static readonly Vector2[] Sites = [new(12, 820), new(-81, 901), new(112, 705), new(43, 1024)];
    private const string Probe = """
        shader_type canvas_item;
        render_mode unshaded, blend_disabled;
        #include "res://world/weather/ocean_surface.gdshaderinc"
        uniform vec2 probe_center_m;
        void fragment() {
            vec2 parcel = probe_center_m + (UV - 0.5) * 21.0;
            vec3 orbit; vec2 gradient; mat2 mapping;
            sample_swell_surface(parcel, 0.22, orbit, gradient, mapping);
            vec2 slope = ocean_world_gradient(mapping, gradient);
            float birth = swell_breaking_weight(orbit.y, 1.0 - determinant(mapping), slope, 48.0);
            COLOR = vec4(orbit.y, slope, birth);
        }
        """;
    private readonly record struct Measurement(float RmsSlope, float WhitecapSeed, float MaxHeightError);

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null) throw new InvalidOperationException("Short-swell sampling needs Forward+.");
        var field = FoamTransport.CreateField(new(Side, Side), new Shader { Code = Probe }, out var pass);
        Root.AddChild(field);
        field.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        var previous = await Measure(field, pass, false);
        var ordinary = await Measure(field, pass, true);
        GD.Print($"Ordinary zero wind, 6400 shared samples: previous / present slope RMS {previous.RmsSlope:F4} / {ordinary.RmsSlope:F4}, " +
            $"mean crest source {previous.WhitecapSeed:F4} / {ordinary.WhitecapSeed:F4}, worst height error {ordinary.MaxHeightError:F6} m.");
        // RGBA16F readback quantization scales with the taller 0.85 m fair swell; keep tolerance tight at 3.5 mm.
        if (ordinary.MaxHeightError > 0.0035f || ordinary.RmsSlope < previous.RmsSlope + 0.045f ||
            ordinary.WhitecapSeed > previous.WhitecapSeed + 0.025f)
            throw new InvalidOperationException("The calm sea needs visible crossing slopes, sparse breaking and a shared waterline.");
        field.Free();
        Quit();
    }

    private async Task<Measurement> Measure(SubViewport field, ShaderMaterial pass, bool background)
    {
        var sea = CalmCrossSwellTest.MakeSea(Root, background, Vector2.Right);
        float scale = CalmCrossSwellTest.SampleTime(sea, Vector2.Zero, ClockSeconds, ClockSeconds);
        sea.BindTo(pass);
        pass.SetShaderParameter("wave_scale", scale);
        pass.SetShaderParameter("wave_clock", ClockSeconds);
        pass.SetShaderParameter("orbital_steepness", 0.8f);
        double slope = 0, bubble = 0;
        float error = 0;
        foreach (var site in Sites)
        {
            pass.SetShaderParameter("probe_center_m", site);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = field.GetTexture().GetImage();
            ReadSamples(sea, site, image, ref slope, ref bubble, ref error);
        }
        sea.Free();
        int count = Side * Side * Sites.Length;
        return new((float)Math.Sqrt(slope / count), (float)(bubble / count), error);
    }

    private static void ReadSamples(FftSea sea, Vector2 site, Image image, ref double slope, ref double bubble, ref float error)
    {
        for (int z = 0; z < Side; z++)
        for (int x = 0; x < Side; x++)
        {
            var point = site + (new Vector2(x + 0.5f, z + 0.5f) / Side - Vector2.One * 0.5f) * Width;
            var pixel = image.GetPixel(x, z);
            slope += pixel.G * pixel.G + pixel.B * pixel.B;
            bubble += pixel.A;
            error = Mathf.Max(error, Mathf.Abs(pixel.R - sea.SampleDisplacement(point, GridSpacing).Y));
        }
    }
}
