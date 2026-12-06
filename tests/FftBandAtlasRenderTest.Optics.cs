using Godot;
using System;
using System.Threading.Tasks;

public partial class FftBandAtlasRenderTest
{
    private const float OpticalWindRms = 0.08f;
    private const string OpticalProbe = """
        shader_type canvas_item;
        render_mode unshaded, blend_disabled;
        #include "res://world/weather/fft_sampling.gdshaderinc"
        #include "res://world/weather/wind_sea_face.gdshaderinc"
        #include "res://world/weather/sea_slope_variation.gdshaderinc"
        uniform vec2 probe_source;
        uniform vec4 probe_pixels_m;
        uniform float probe_minor_fraction = 1.0;
        uniform float probe_rotation = 0.0;
        uniform vec4 offshore_slope_amplitudes;
        uniform vec4 inverse_surface_map = vec4(1.0, 0.0, 0.0, 1.0);
        uniform float sea_wind_speed_mps = 4.0;
        #include "res://world/weather/offshore_fft_optics.gdshaderinc"
        void fragment() {
            int column = int(FRAGCOORD.x);
            float pixel_m = probe_pixels_m[column];
            float range_m = column == 0 ? 12.0 : (column == 1 ? 60.0 : 112.0);
            float depth_m = int(FRAGCOORD.y) == 0 ? 48.0 : 17.0;
            vec2 across = vec2(cos(probe_rotation), sin(probe_rotation));
            mat2 gradient = pixel_m * mat2(probe_minor_fraction * across, vec2(-across.y, across.x));
            FftOpticalSlopes cache = unused_fft_slopes();
            vec3 optical = offshore_fft_face(probe_source, offshore_fft_footprint(gradient, pixel_m), depth_m, range_m, vec3(1.0), cache);
            COLOR = vec4(optical, residual_wind_train_gain(depth_m));
        }
        """;

    private async Task CheckOpticalContributions()
    {
        var field = FoamTransport.CreateField(new(4, 2), new Shader { Code = OpticalProbe }, out var pass);
        Root.AddChild(field);
        field.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        float metresPerRadian = Peaks[2] / Mathf.Tau;
        var pixels = new Vector4(0.1f, 2f * metresPerRadian, 3f * metresPerRadian, 4f);
        pass.SetShaderParameter("fft_snapshot_timing", new Vector2(TimeBlend, SnapshotInterval));
        pass.SetShaderParameter("fft_sea_gains", new Vector2(0, OpticalWindRms));
        pass.SetShaderParameter("probe_source", Source);
        pass.SetShaderParameter("probe_pixels_m", pixels);
        pass.SetShaderParameter("slope_variation_strength", 0f);
        pass.SetShaderParameter("offshore_slope_amplitudes", OpticalWindRms * new Vector4(0, 1, 0.24f, 0.08f));
        foreach (float weight in new[] { 0f, 1f, 2f })
            await CheckOpticalWeight(field, pass, pixels, weight);
        await CheckOpticalDirection(field, pass, pixels);
        field.Free();
    }

    private async Task CheckOpticalDirection(SubViewport field, ShaderMaterial pass, Vector4 pixels)
    {
        pass.SetShaderParameter("probe_minor_fraction", 0.2f);
        pass.SetShaderParameter("fft_chop_slope_covariance", new Vector3(1f, 0f, 0.16f));
        await CheckOpticalWeight(field, pass, pixels, 1f, 0.4f);
        pass.SetShaderParameter("probe_rotation", Mathf.Pi / 2f);
        await CheckOpticalWeight(field, pass, pixels, 1f);
        pass.SetShaderParameter("probe_rotation", Mathf.Pi / 4f);
        pass.SetShaderParameter("fft_chop_slope_covariance", new Vector3(0.58f, 0.42f, 0.58f));
        await CheckOpticalWeight(field, pass, pixels, 1f, 0.4f);
    }

    private async Task CheckOpticalWeight(SubViewport field, ShaderMaterial pass, Vector4 pixels, float weight, float footprintScale = 1f)
    {
        var authored = new Vector4(0, 0, weight, 0);
        using var atlas = MakeAtlas(4, authored);
        pass.SetShaderParameter("fft_sea_field", atlas);
        pass.SetShaderParameter("fft_band_contributions", authored);
        await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
        using var image = field.GetTexture().GetImage();
        for (int y = 0; y < 2; y++)
        for (int x = 0; x < 4; x++)
            CheckOpticalSample(image.GetPixel(x, y), weight,
                ReferenceOpticalGain(footprintScale * pixels[x] * Mathf.Tau / Peaks[2]), y == 0 ? 1f : 0.5f);
        GD.Print($"FFT optics {weight}x, footprint {footprintScale:F2}: near slope {image.GetPixel(0, 0).R:F6}, intermediate/tail/far variance " +
            $"{image.GetPixel(1, 0).B:F6}/{image.GetPixel(2, 0).B:F6}/{image.GetPixel(3, 0).B:F6}, residual train {image.GetPixel(0, 0).A:F6}.");
    }

    private static float ReferenceOpticalGain(float phaseStep)
    {
        const float HalfGainPhase = 2f, MinimumGain = 1f / 256f;
        float phase = phaseStep / HalfGainPhase;
        return Mathf.Max(0f, (Mathf.Pow(0.5f, phase * phase) - MinimumGain) / (1f - MinimumGain));
    }

    private static void CheckOpticalSample(Color measured, float weight, float resolved, float depthGain)
    {
        float amplitude = OpticalWindRms * 0.24f * weight * depthGain;
        float slopePower = Mathf.Pow(amplitude * Mathf.Tau / Peaks[2], 2);
        float oldPower = 0.22f * (0.135f * 0.135f + 0.11f * 0.11f + 0.08f * 0.08f);
        float tile = InterpolatedMarker(2) * amplitude * resolved;
        var expected = new Color(Dx.Y * tile, Dz.Y * tile, slopePower * (1f - resolved * resolved),
            Mathf.Sqrt(Mathf.Max(0f, 1f - slopePower / oldPower)));
        for (int i = 0; i < 4; i++)
            if (!float.IsFinite(measured[i]) || Mathf.Abs(measured[i] - expected[i]) > Math.Max(0.000002f, Mathf.Abs(expected[i]) * 0.002f))
                throw new InvalidOperationException($"FFT optics {weight}x at resolve {resolved}, depth {depthGain}: GPU {measured}, expected {expected}.");
    }
}
