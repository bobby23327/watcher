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
        uniform vec4 offshore_slope_amplitudes;
        uniform vec4 inverse_surface_map = vec4(1.0, 0.0, 0.0, 1.0);
        uniform float wave_clock = 3.375;
        uniform float sea_wind_speed_mps = 4.0;
        #include "res://world/weather/offshore_fft_optics.gdshaderinc"
        void fragment() {
            int column = int(FRAGCOORD.x);
            float pixel_m = column == 0 ? 0.1 : (column == 1 ? 2.0 / (TAU / 4.0) : 4.0);
            float range_m = column == 0 ? 12.0 : (column == 1 ? 60.0 : 112.0);
            float depth_m = int(FRAGCOORD.y) == 0 ? 48.0 : 17.0;
            vec3 optical = offshore_fft_face(probe_source, pixel_m, depth_m, range_m);
            COLOR = vec4(optical, residual_wind_train_gain(depth_m));
        }
        """;

    private async Task CheckOpticalContributions()
    {
        var field = FoamTransport.CreateField(new(3, 2), new Shader { Code = OpticalProbe }, out var pass);
        Root.AddChild(field);
        field.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        pass.SetShaderParameter("fft_sea_times", new Vector2(3, 4));
        pass.SetShaderParameter("fft_sea_gains", new Vector2(0, OpticalWindRms));
        pass.SetShaderParameter("probe_source", Source);
        pass.SetShaderParameter("slope_variation_strength", 0f);
        pass.SetShaderParameter("offshore_slope_amplitudes", OpticalWindRms * new Vector4(0, 1, 0.24f, 0.08f));
        foreach (float weight in new[] { 0f, 1f, 2f })
        {
            var authored = new Vector4(0, 0, weight, 0);
            using var atlas = MakeAtlas(4, authored);
            pass.SetShaderParameter("fft_sea_field", atlas);
            pass.SetShaderParameter("fft_band_contributions", authored);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = field.GetTexture().GetImage();
            for (int y = 0; y < 2; y++)
            for (int x = 0; x < 3; x++)
                CheckOpticalSample(image.GetPixel(x, y), weight, 1f - 0.5f * x, y == 0 ? 1f : 0.5f);
            GD.Print($"FFT optics {weight}x: near slope {image.GetPixel(0, 0).R:F6}, intermediate/far variance " +
                $"{image.GetPixel(1, 0).B:F6}/{image.GetPixel(2, 0).B:F6}, residual train {image.GetPixel(0, 0).A:F6}.");
        }
        field.Free();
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
