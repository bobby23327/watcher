using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;

/// <summary>Measures the production foam wall on a flat, drifting patch before water lighting or presentation.</summary>
public partial class OffshoreFoamTiling : AsyncSceneTest
{
    private const int Side = 900;
    private const float TexelMeters = 0.032f;
    private const float FarPixelMeters = 0.80f;
    private const float WaveSeconds = 34.375f;
    private const double MaxOldPeriodCorrelation = 0.35;
    private static readonly Vector2 MaterialOrigin = new(-8.35f, 816.73f);
    private sealed record Moments(double mean, double standard_deviation, float min, float max);
    private sealed record Lag(int multiple, double meters, int pixels, int pairs_per_axis, double x, double z);
    private sealed record Sample(string texture, string scale, float reference_mix, float tile_ratio,
        Moments near, Moments far, double near_minus_far_mean, Lag[] old_periods);

    protected override async Task RunTest()
    {
        var args = OS.GetCmdlineUserArgs();
        Require(args.Length == 2 && args[0] is "capture" or "verify", "Use -- capture|verify OUTPUT_DIRECTORY.");
        Require(RenderingServer.GetCurrentRenderingDriverName() == "d3d12" && RenderingServer.GetRenderingDevice() != null,
            "The foam tiling probe requires a D3D12 rendering device.");
        string output = Directory.CreateDirectory(ProjectSettings.GlobalizePath(args[1])).FullName;
        var water = GD.Load<ShaderMaterial>("res://world/weather/swell_spectrum.tres");
        using var shader = new Shader { Code = ProbeSource(water.Shader) };
        var target = FoamTransport.CreateField(new(Side, Side), shader, out var pass);
        Root.AddChild(target);
        await Bind(pass, water);
        List<Sample> samples = [];
        foreach (bool reference in new[] { true, false })
        foreach (bool residual in new[] { false, true })
            samples.Add(await Observe(target, pass, reference, residual, output));
        WriteReport(output, samples);
        foreach (var sample in samples) Validate(sample, args[0] == "verify");
        target.Free();
        Quit();
    }

    private static string ProbeSource(Shader water)
    {
        // These are shared with the visible water. Supply their exact declarations when compiling its include as a canvas pass.
        var declarations = water.Code.Split('\n');
        string Constant(string name) => declarations.Single(line => line.StartsWith("const ", StringComparison.Ordinal)
            && line.Contains(" " + name + " =", StringComparison.Ordinal));
        string film = GD.Load<ShaderInclude>("res://world/weather/offshore_foam_film.gdshaderinc").Code;
        string expression = film.Contains("float offshore_foam_pattern(", StringComparison.Ordinal)
            ? "offshore_foam_pattern(p, grad, pixel_m, fresh)" : "offshore_film_wall(p, grad, pixel_m, tile_ratio)";
        return ShaderHeader + "\n" + Constant("PRIMARY_WEB_DRIFT_MPS") + "\n" + Constant("MIN_VISIBLE_FOAM_FILM") + "\n"
            + ShaderBody.Replace("PRODUCTION_WALL", expression, StringComparison.Ordinal);
    }

    private async Task Bind(ShaderMaterial pass, ShaderMaterial water)
    {
        foreach (string name in new[] { "wind_sea_detail", "offshore_foam_density", "breakup" })
        {
            var texture = water.GetShaderParameter(name).As<Texture2D>();
            Require(texture != null, $"The production water material has no {name} texture.");
            if (texture is NoiseTexture2D noise) await WaitForNoise(noise);
            pass.SetShaderParameter(name, texture);
        }
        pass.SetShaderParameter("material_origin", MaterialOrigin);
        pass.SetShaderParameter("wave_clock", WaveSeconds);
        pass.SetShaderParameter("near_pixel_m", TexelMeters);
        pass.SetShaderParameter("far_pixel_m", FarPixelMeters);
    }

    private async Task WaitForNoise(NoiseTexture2D noise)
    {
        var size = new Vector2I(noise.Width, noise.Height);
        using (var image = noise.GetImage())
            if (image?.GetSize() == size) return;
        // The first GPU draw must see the generated sea noise, including when run in a cold worktree.
        await ToSignal(noise, Resource.SignalName.Changed);
        using var ready = noise.GetImage();
        Require(ready?.GetSize() == size, "The production sea-noise texture did not finish generating.");
    }

    private async Task<Sample> Observe(SubViewport target, ShaderMaterial pass, bool reference, bool residual, string output)
    {
        string texture = reference ? "reference" : "wind";
        string scale = residual ? "residual" : "fresh";
        float mix = reference ? 1f : 0f;
        float ratio = residual ? 0.40f : 1f;
        pass.SetShaderParameter("offshore_foam_reference_mix", mix);
        pass.SetShaderParameter("tile_ratio", ratio);
        pass.SetShaderParameter("fresh", residual ? 0f : 1f);
        target.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = target.GetTexture().GetImage();
        var (near, far) = ReadMasks(image);
        string prefix = Path.Combine(output, $"{texture}-{scale}");
        SaveLinear(prefix + "-near.png", near);
        SaveLinear(prefix + "-far.png", far);
        var n = Describe(near);
        var f = Describe(far);
        double oldPeriod = (reference ? 3.2 : 7.2) * ratio;
        var lags = Enumerable.Range(1, 3).Select(i => MeasureLag(near, i, oldPeriod)).ToArray();
        GD.Print($"{texture} {scale}: near {n.mean:F4} ± {n.standard_deviation:F4}, far {f.mean:F4}; " +
            string.Join(", ", lags.Select(v => $"{v.meters:F2} m X/Z {v.x:F3}/{v.z:F3}")));
        return new(texture, scale, mix, ratio, n, f, n.mean - f.mean, lags);
    }

    private static (float[] near, float[] far) ReadMasks(Image image)
    {
        Require(image.GetSize() == new Vector2I(Side, Side) && image.GetFormat() == Image.Format.Rgbah,
            "Expected a linear two-dimensional RGBA16F viewport.");
        var values = MemoryMarshal.Cast<byte, Half>(image.GetData());
        float[] near = new float[Side * Side], far = new float[near.Length];
        for (int i = 0; i < near.Length; i++)
        {
            near[i] = (float)values[4 * i];
            far[i] = (float)values[4 * i + 1];
        }
        return (near, far);
    }

    private static Moments Describe(float[] values)
    {
        double mean = values.Average(v => (double)v);
        double variance = values.Average(v => (v - mean) * (v - mean));
        return new(mean, Math.Sqrt(variance), values.Min(), values.Max());
    }

    private static Lag MeasureLag(float[] field, int multiple, double period)
    {
        double meters = multiple * period;
        int lag = (int)Math.Round(meters / TexelMeters);
        Require(lag > 0 && lag < Side && Math.Abs(meters - lag * TexelMeters) < 0.00002,
            $"Old physical period {meters} m does not land on exact texel centres.");
        return new(multiple, meters, lag, Side * (Side - lag), Correlation(field, lag, 0), Correlation(field, 0, lag));
    }

    private static double Correlation(float[] field, int dx, int dz)
    {
        // Use only the actual overlap. Wrapping this finite capture would impose the probe's own repeat.
        double a = 0, b = 0, aa = 0, bb = 0, ab = 0;
        int width = Side - dx, height = Side - dz, offset = dz * Side + dx;
        for (int z = 0; z < height; z++)
        for (int x = 0; x < width; x++)
        {
            int i = z * Side + x;
            double left = field[i], right = field[i + offset];
            a += left;
            b += right;
            aa += left * left;
            bb += right * right;
            ab += left * right;
        }
        int count = width * height;
        double scale = Math.Sqrt((aa - a * a / count) * (bb - b * b / count));
        Require(scale > 0, "Cannot measure periodicity in a constant foam mask.");
        return (ab - a * b / count) / scale;
    }

    private static void SaveLinear(string path, float[] field)
    {
        var gray = new byte[field.Length];
        for (int i = 0; i < field.Length; i++)
            gray[i] = (byte)Math.Clamp((int)Math.Round(255.0 * field[i]), 0, 255);
        using var image = Image.CreateFromData(Side, Side, false, Image.Format.L8, gray);
        if (image.SavePng(path) != Error.Ok) throw new IOException($"Could not write foam density {path}.");
    }

    private static void WriteReport(string output, List<Sample> samples)
    {
        var report = new { size = Side, patch_m = Side * TexelMeters, texel_m = TexelMeters, far_pixel_m = FarPixelMeters,
            material_origin_m = new[] { MaterialOrigin.X, MaterialOrigin.Y }, wave_seconds = WaveSeconds,
            gpu = RenderingServer.GetVideoAdapterName(), driver = RenderingServer.GetCurrentRenderingDriverName().ToString(),
            raw_png = "linear wall density rounded to 8-bit grayscale; statistics use RGBA16F readback", samples };
        File.WriteAllText(Path.Combine(output, "foam-tiling.json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
    }

    private static void Validate(Sample sample, bool verify)
    {
        Require(sample.near.min >= 0 && sample.near.max <= 1 && sample.near.standard_deviation > 0.045,
            $"{sample.texture}/{sample.scale} lost its resolved foam contrast: {sample.near}.");
        Require(sample.far.max - sample.far.min <= 0.001 && Math.Abs(sample.near_minus_far_mean) < 0.065,
            $"{sample.texture}/{sample.scale} far filtering does not preserve the mean coverage: {sample.far} vs {sample.near.mean}.");
        if (!verify) return;
        foreach (var lag in sample.old_periods)
            Require(Math.Max(Math.Abs(lag.x), Math.Abs(lag.z)) < MaxOldPeriodCorrelation,
                $"{sample.texture}/{sample.scale} repeats at {lag.meters:F2} m: X/Z {lag.x:F3}/{lag.z:F3}.");
    }

    private static void Require(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }

    private const string ShaderHeader = """
        shader_type canvas_item;
        render_mode unshaded, blend_disabled;
        #include "res://world/weather/ocean_surface.gdshaderinc"
        uniform sampler2D wind_sea_detail : repeat_enable, filter_linear_mipmap_anisotropic;
        uniform sampler2D breakup : repeat_enable, filter_linear_mipmap;
        uniform float anomaly = 0.0;
        uniform float whitecap_strength = 1.0;
        """;

    private const string ShaderBody = """
        #include "res://world/weather/offshore_foam_film.gdshaderinc"
        uniform vec2 material_origin;
        uniform float near_pixel_m;
        uniform float far_pixel_m;
        uniform float tile_ratio;
        uniform float fresh;
        float probe_wall(vec2 p, mat2 grad, float pixel_m) {
            return PRODUCTION_WALL;
        }
        void fragment() {
            vec2 parcel = material_origin + FRAGCOORD.xy * near_pixel_m + PRIMARY_WEB_DRIFT_MPS * wave_clock;
            mat2 near_grad = mat2(vec2(near_pixel_m, 0.0), vec2(0.0, near_pixel_m));
            mat2 far_grad = mat2(vec2(far_pixel_m, 0.0), vec2(0.0, far_pixel_m));
            COLOR = vec4(probe_wall(parcel, near_grad, near_pixel_m), probe_wall(parcel, far_grad, far_pixel_m), 0.0, 1.0);
        }
        """;
}
