using Godot;
using System;
using System.Threading.Tasks;

public partial class FftBandAtlasRenderTest
{
    private const string ContactHeight = """
        #include "res://world/weather/shore_impact/coastal_spray_contact.gdshaderinc"
        float visible_height(vec2 p) { return spray_water_height(p); }
        """;
    private const string RibbonHeight = """
        #include "res://world/weather/wind/airflow.gdshaderinc"
        #include "res://world/weather/wind/ribbon_clearance.gdshaderinc"
        #include "res://world/weather/wind/ribbon_steering.gdshaderinc"
        #include "res://world/weather/wind/ribbon_emission.gdshaderinc"
        #include "res://world/weather/wind/ribbon_coast.gdshaderinc"
        float visible_height(vec2 p) { return ribbon_sea_height(p, 0.0); }
        """;
    private const string HeightProbe = """
        uniform float chart_offset;
        void fragment() {
            int column = int(FRAGCOORD.x);
            float x = column == 0 ? 5.0 : (column == 1 ? 25.0 : 120.0);
            vec2 point = vec2(chart_offset + x, -0.0625);
            float span = swell_grid_span_at(point);
            vec3 orbit;
            vec2 slope;
            mat2 mapping;
            vec4 compression;
            sample_fft_orbits(point, span, 3.375, orbital_steepness, 1.0, true, orbit, slope, mapping, compression);
            float raw_height = fft_wind_displacement(point, fft_snapshot_timing.x).y;
            COLOR = vec4(visible_height(point), orbit.y, raw_height, span);
        }
        """;

    private async Task CheckVisibleWaterHeights()
    {
        foreach (var (probe, clock) in new[] { (ContactHeight, "impact_clock"), (RibbonHeight, "wave_clock") })
        {
            string code = "shader_type canvas_item;\nrender_mode unshaded, blend_disabled;\n" + probe + "\n" + HeightProbe;
            var field = FoamTransport.CreateField(new(3, 2), new Shader { Code = code }, out var pass);
            Root.AddChild(field);
            field.RenderTargetUpdateMode = SubViewport.UpdateMode.Always;
            pass.SetShaderParameter("orbital_steepness", 0f);
            pass.SetShaderParameter("fft_snapshot_timing", new Vector2(TimeBlend, SnapshotInterval));
            pass.SetShaderParameter("fft_sea_gains", new Vector2(0f, Gains[1]));
            pass.SetShaderParameter("swell_grid_half_intervals", 127.5f);
            pass.SetShaderParameter(clock, 3f + TimeBlend);
            for (int band = 2; band < 4; band++) await CheckVisibleBand(field, pass, band);
            field.Free();
        }
    }

    private async Task CheckVisibleBand(SubViewport field, ShaderMaterial pass, int band)
    {
        var contribution = Vector4.Zero;
        contribution[band] = 1f;
        using var atlas = MakeAtlas(4, contribution);
        pass.SetShaderParameter("fft_sea_field", atlas);
        foreach (var (gridCenter, chartOffset, cell) in new[] { (0f, 0f, 0.22f), (125f, 0f, 0.22f), (2048f, 2048f, 0.60f) })
        {
            pass.SetShaderParameter("voyage_grid_center", new Vector2(gridCenter, 0f));
            pass.SetShaderParameter("swell_grid_cell_m", cell);
            pass.SetShaderParameter("chart_offset", chartOffset);
            await ToSignal(RenderingServer.Singleton, RenderingServer.SignalName.FramePostDraw);
            using var image = field.GetTexture().GetImage();
            var grid = new OceanSurfaceGrid(127.5f, cell);
            var points = new[] { 5f, 25f, 120f };
            for (int x = 0; x < points.Length; x++)
            {
                float radius = Mathf.Abs(chartOffset + points[x] - gridCenter);
                float span = grid.SpanAtRadius(radius);
                float raw = Orbit.Y * Gains[band] * InterpolatedMarker(band);
                float resolved = raw * (1f - Mathf.SmoothStep(1.2f, 2.8f, span * Mathf.Tau / Peaks[band]));
                Check(image, x, new Color(resolved, resolved, raw, span));
            }
            if (gridCenter == 0f)
                GD.Print($"FFT visible {Peaks[band]} m near/mid/far: {image.GetPixel(0, 0).R:F5}/{image.GetPixel(1, 0).R:F5}/" +
                    $"{image.GetPixel(2, 0).R:F5}; unfiltered {image.GetPixel(2, 0).B:F5}.");
        }
    }
}
