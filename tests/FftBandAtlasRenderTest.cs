using Godot;
using System;
using System.Threading.Tasks;

public partial class FftBandAtlasRenderTest : AsyncSceneTest
{
    private const int Side = 64, LayerRows = Side + 1, TileRows = 3 * LayerRows;
    private const float Choppiness = 0.65f, TimeBlend = 0.375f, Tolerance = 0.003f;
    private const float SnapshotInterval = 1f, HistoryOffset = -0.25f, LongWaveClock = 16_777_216f;
    private static readonly float[] Domains = [512f, 80f, 24f, 8f];
    private static readonly float[] Peaks = [76.8f, 10f, 4f, 1.4f];
    private static readonly float[] Gains = [0.8f, 0.5f, 0.12f, 0.04f];
    private static readonly Vector2 Source = new(-24.0625f, -0.0625f);
    private static readonly Vector3 Orbit = new(0.29f, 0.8f, -0.16f);
    private static readonly Vector3 Dx = new(-0.10f, 0.18f, 0.035f);
    private static readonly Vector3 Dz = new(0.045f, -0.12f, -0.07f);
    private const string Probe = """
        shader_type canvas_item;
        render_mode unshaded, blend_disabled;
        #include "res://world/weather/ocean_surface.gdshaderinc"
        uniform vec2 probe_source;
        uniform float probe_span;
        uniform float probe_offset_s;
        void fragment() {
            vec3 orbit;
            vec2 slope;
            mat2 mapping;
            vec4 compression;
            sample_fft_orbits(probe_source, probe_span, wave_clock, orbital_steepness, 1.0, true, orbit, slope, mapping, compression);
            int column = int(FRAGCOORD.x);
            COLOR = vec4(orbit, 1.0);
            if (column == 1) COLOR = vec4(slope, 0.0, 1.0);
            if (column == 2) COLOR = vec4(mapping[0], mapping[1]);
            if (column == 3) COLOR = compression;
            if (column == 4) COLOR = vec4(fft_wind_displacement(probe_source, fft_snapshot_timing.x), 1.0);
            if (column == 5) {
                vec3 short_form;
                vec4 curvature;
                sample_fft_orbits_with_short_form_at_offset(probe_source, probe_span, wave_clock + probe_offset_s,
                        probe_offset_s, orbital_steepness, 1.0, 1.0, vec3(1.0, 0.0, 0.0), FFT_NOMINAL_WIND_GAINS,
                        false, orbit, slope, mapping, compression, short_form, curvature);
                COLOR = vec4(orbit, 1.0);
            }
        }
        """;

    protected override async Task RunTest()
    {
        if (RenderingServer.GetRenderingDevice() == null)
            throw new InvalidOperationException("FFT atlas verification requires the Forward+ renderer.");
        var field = FoamTransport.CreateField(new(6, 2), new Shader { Code = Probe }, out var pass);
        Root.AddChild(field);
        field.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
        pass.SetShaderParameter("orbital_steepness", Choppiness);
        pass.SetShaderParameter("fft_sea_gains", new Vector2(Gains[0], Gains[1]));
        pass.SetShaderParameter("fft_snapshot_timing", new Vector2(TimeBlend, SnapshotInterval));
        pass.SetShaderParameter("wave_clock", LongWaveClock);
        pass.SetShaderParameter("probe_offset_s", HistoryOffset);
        pass.SetShaderParameter("probe_source", Source);
        foreach (int bands in new[] { 2, 4 })
        {
            using var texture = MakeAtlas(bands, Vector4.One);
            pass.SetShaderParameter("fft_sea_field", texture);
            foreach (float span in new[] { 0.12f, 0.60f, 1.35f, 6f })
            {
                pass.SetShaderParameter("probe_span", span);
                await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
                using var pixels = field.GetTexture().GetImage();
                CheckPass(pixels, bands, span);
            }
        }
        field.Free();
        await CheckOpticalContributions();
        await CheckVisibleWaterHeights();
        await CheckAuthoredDetailScales();
        GD.Print("Two- and four-band GPU displacement, slope, Jacobians, raw wind, spatial LOD and lookback passed at the atlas seam.");
        Quit();
    }

    private static ImageTexture MakeAtlas(int bands, Vector4 contributions)
    {
        using var image = Image.CreateEmpty(Side, 2 * bands * TileRows, false, Image.Format.Rgbaf);
        for (int frame = 0; frame < 2; frame++)
        for (int band = 0; band < bands; band++)
        for (int z = 0; z <= Side; z++)
        {
            int row = (frame * bands + band) * TileRows + z;
            float marker = Marker(band, frame, z % Side) * contributions[band];
            image.FillRect(new(0, row, Side, 1), Pixel(Orbit * marker, 0f));
            image.FillRect(new(0, row + LayerRows, Side, 1), Pixel(Dx * marker, Dz.Y * marker));
            image.FillRect(new(0, row + 2 * LayerRows, Side, 1), Pixel(Dz * marker, 0f));
        }
        return ImageTexture.CreateFromImage(image);
    }

    private static float Marker(int band, float frame, int row) => (band + 1f) * (0.5f + frame) + row / (float)Side;

    private static float InterpolatedMarker(int band, float blend = TimeBlend)
    {
        float z = Mathf.PosMod(Source.Y, Domains[band]) * Side / Domains[band];
        int row = Mathf.FloorToInt(z);
        return Mathf.Lerp(Marker(band, blend, row), Marker(band, blend, (row + 1) % Side), z - row);
    }

    private static void CheckPass(Image image, int bands, float span)
    {
        var compression = Vector4.Zero;
        float sum = 0f, raw = 0f, history = 0f;
        for (int i = 0; i < bands; i++)
        {
            float gain = Gains[i] * InterpolatedMarker(i);
            if (i > 0) raw += gain;
            float resolved = 1f - Mathf.SmoothStep(1.2f, 2.8f, span * Mathf.Tau / Peaks[i]);
            gain *= resolved;
            history += Gains[i] * InterpolatedMarker(i, TimeBlend + HistoryOffset / SnapshotInterval) * resolved;
            float a = gain * Choppiness;
            compression[i] = 1f - ((1f + a * Dx.X) * (1f + a * Dz.Z) - a * a * Dx.Z * Dz.X);
            sum += gain;
        }
        var axes = new Vector3(Choppiness, 1f, Choppiness);
        float horizontal = Choppiness * sum;
        Check(image, 0, Pixel(Orbit * axes * sum, 1f));
        Check(image, 1, new(Dx.Y * sum, Dz.Y * sum, 0f));
        Check(image, 2, new(1f + Dx.X * horizontal, Dx.Z * horizontal, Dz.X * horizontal, 1f + Dz.Z * horizontal));
        Check(image, 3, new(compression.X, compression.Y, compression.Z, compression.W));
        Check(image, 4, Pixel(Orbit * raw, 1f));
        Check(image, 5, Pixel(Orbit * axes * history, 1f));
    }

    private static Color Pixel(Vector3 xyz, float alpha) => new(xyz.X, xyz.Y, xyz.Z, alpha);

    private static void Check(Image image, int x, Color expected)
    {
        var actual = image.GetPixel(x, 0);
        for (int channel = 0; channel < 4; channel++)
            if (!float.IsFinite(actual[channel]) || Mathf.Abs(actual[channel] - expected[channel]) > Tolerance)
                throw new InvalidOperationException($"FFT atlas probe {x}, channel {channel}: GPU {actual}, expected {expected}.");
    }
}
