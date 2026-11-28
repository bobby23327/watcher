using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class SeaSlopeVariationTest : AsyncSceneTest
{
    private const int Side = FftSea.Side;
    private const float TileMeters = 160f;
    private const string Probe = """
        shader_type canvas_item;
        render_mode unshaded, blend_disabled;
        #include "res://world/weather/sea_slope_variation.gdshaderinc"
        void fragment() {
            vec2 chart = (FRAGCOORD.xy - 0.5) * (160.0 / 64.0) - vec2(160.0);
            float range_m = FRAGCOORD.x < 128.0 ? 100.0 : (FRAGCOORD.x < 192.0 ? 0.0 : 25.0);
            vec4 weight = sea_optical_band_weights(chart, 0.1, range_m);
            COLOR = vec4(weight.x, weight.z, 0.0, 1.0);
        }
        """;

    protected override async Task RunTest()
    {
        foreach (float domain in new[] { 384f, 512f }) CheckMask(domain);
        if (RenderingServer.GetRenderingDevice() != null) await CheckPublishedWeights();
        Quit();
    }

    private static void CheckMask(float domain)
    {
        var plan = new FftSeaTransform(Side);
        var spectrum = FftSeaSpectrum.CreateOffshore(plan, domain, FftSea.LongSeed);
        using var fair = FftSea.CreateSlopeVariation(plan, spectrum, OffshoreSwellState.Fair);
        using var repeat = FftSea.CreateSlopeVariation(plan, spectrum, OffshoreSwellState.Fair);
        using var storm = FftSea.CreateSlopeVariation(plan, spectrum, OffshoreSwellState.Storm);
        using var calm = FftSea.CreateSlopeVariation(plan, spectrum, OffshoreSwellState.Calm);
        byte[] data = fair.GetData();
        Require(data.SequenceEqual(repeat.GetData()), "The same initial swell changed its spectral patch map.");
        Require(!data.SequenceEqual(storm.GetData()), "Independent initial swell systems produced the same patch map.");
        Require(calm.GetData().Take(Side * Side).Max() > 0, "A sea opened in calm cannot develop wind patches.");
        Require(fair.GetFormat() == Image.Format.R8 && fair.GetMipmapCount() == 6, "Expected a complete 64² R8 mip chain.");
        int quiet = data.Take(Side * Side).Count(x => x == 0);
        int rough = data.Take(Side * Side).Count(x => x >= 128);
        Require(quiet > Side * Side / 3 && rough > Side * Side / 16, "The map lacks quiet or rough regions.");
        CheckDirectTransform(fair, spectrum);
        GD.Print($"Slope patches {domain:F0} m: {quiet} quiet and {rough} above half range in {Side * Side} texels, {data.Length} bytes including mips.");
    }

    private static void CheckDirectTransform(Image image, FftSeaSpectrum spectrum)
    {
        var seeds = new Vector4[spectrum.ModeCount];
        spectrum.WriteOffshoreSeeds(OffshoreSwellState.Fair, seeds);
        var real = seeds.Select(s => (s.X + (double)s.Z) * 0.5).ToArray();
        double normalizer = Math.Sqrt(2 * real.Sum(c => c * c));
        double maxError = 0;
        for (int z = 0; z < Side; z += 9)
        for (int x = 0; x < Side; x += 7)
        {
            double sum = 0;
            for (int m = 0; m < real.Length; m++)
            {
                int bin = spectrum.PositiveModes[m];
                sum += real[m] * Math.Cos(Math.Tau / Side * (x * (bin % Side) + z * (bin / Side)));
            }
            double expected = Math.Clamp(sum / normalizer, 0, 1);
            maxError = Math.Max(maxError, Math.Abs(image.GetPixel(x, z).R - expected));
        }
        Require(maxError <= 0.002, $"The spectral mask disagrees with direct Fourier evaluation by {maxError:F6}.");
    }

    private async Task CheckPublishedWeights()
    {
        var sea = new FftSea();
        Root.AddChild(sea);
        sea.Setup(Vector2.Right);
        using var shader = new Shader { Code = Probe };
        using var material = new ShaderMaterial { Shader = shader };
        sea.BindTo(material);
        Require(material.GetShaderParameter("fft_slope_variation").AsGodotObject() is Texture2D,
            "The live FFT field did not bind its optical slope texture.");
        var viewport = new SubViewport { Size = new(4 * Side, Side), Disable3D = true, UseHdr2D = true };
        viewport.AddChild(new ColorRect { Size = viewport.Size, Material = material });
        Root.AddChild(viewport);
        material.SetShaderParameter("slope_variation_period_m", TileMeters);
        material.SetShaderParameter("slope_variation_strength", 0f);
        using var neutral = await DrawWeights(viewport);
        material.SetShaderParameter("slope_variation_strength", 0.65f);
        using var patches = await DrawWeights(viewport);
        CheckWeights(neutral, patches);
        viewport.Free();
        sea.Free();
    }

    private async Task<Image> DrawWeights(SubViewport viewport)
    {
        viewport.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        return viewport.GetTexture().GetImage();
    }

    private static void CheckWeights(Image neutral, Image patches)
    {
        int stronger = 0;
        for (int z = 0; z < Side; z++)
        for (int x = 0; x < Side; x++)
        {
            var a = neutral.GetPixel(x, z);
            var b = patches.GetPixel(x, z);
            var repeated = patches.GetPixel(x + Side, z);
            Require(Mathf.IsEqualApprox(a.R, 1) && Mathf.IsEqualApprox(a.G, 1), "Zero strength changed the optical slopes.");
            Require(Math.Abs(b.R - repeated.R) < 0.001f && Math.Abs(b.G - repeated.G) < 0.001f,
                "The slope variation jumped across a chart tile.");
            var near = patches.GetPixel(x + 2 * Side, z);
            var halfway = patches.GetPixel(x + 3 * Side, z);
            Require(Mathf.IsEqualApprox(near.R, 1f) && Mathf.IsEqualApprox(near.G, 1f)
                && Math.Abs(1f - halfway.R - (1f - b.R) * Mathf.Pow(0.5f, 0.4f)) < 0.002f,
                "The spectral patch did not follow the continuous view-distance curve.");
            if (b.R < 0.7f && b.G > 1.12f) stronger++;
        }
        Require(stronger > Side * Side / 16, "The published variation texture never selected short-wave-dominant slopes.");
        GD.Print($"GPU slope A/B: {stronger}/{Side * Side} chart points retain under 70% coarse and over 112% fine optical response.");
    }

    private static void Require(bool value, string message)
    {
        if (!value) throw new InvalidOperationException(message);
    }
}
