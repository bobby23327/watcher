using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class OffshoreFoamReplay
{
    private const int HillProbeSide = 16;
    private const float HillProbeWidth = 16f;
    private sealed record HillFoamMeasurement(float[] Chart, float MacroHeightM, float ContactP95ErrorM,
        float ContactMaxErrorM, float ParcelP95ErrorM, float ParcelMaxErrorM, float BareHillBirth,
        float SameShortCrestBirth, float NearFilmPeak);
    private const string HillProbeCode = """
        shader_type canvas_item;
        render_mode unshaded, blend_disabled;
        #include "res://world/weather/foam_surface.gdshaderinc"
        uniform vec2 chart_center;
        uniform float width_m;
        uniform float height_datum;
        void fragment() {
            vec2 point = chart_center + (UV - 0.5) * width_m;
            vec2 first_orbit;
            FoamSurface surface = foam_surface_at(point, first_orbit);
            float water = surface.displacement.y + tide_mean_height(surface.source, point);
            vec4 hill = surface.hill;
            // Keep the real hill and compress its tangent plane, with no short-wave elevation above it.
            mat2 folded = mat2(vec2(0.56, 0.0), vec2(0.0, 0.88));
            float hill_alone = parcel_breaking_weight(surface.source, hill, hill.x, folded, hill.yz, 48.0);
            float onset = mix(OFFSHORE_WHITECAP_COMPRESSION.x, OFFSHORE_WHITECAP_COMPRESSION.y, squall);
            mat2 spilling = mat2(vec2(1.0 - onset - 0.5 * BREAKING_COMPRESSION_RAMP, 0.0), vec2(0.0, 1.0));
            float rolling = parcel_breaking_weight(surface.source, hill, hill.x + 1.8 * wave_scale, spilling, hill.yz, 48.0);
            float residual = length(surface.source + surface.displacement.xz - point);
            COLOR = vec4(water - height_datum, hill_alone, rolling, residual);
        }
        """;

    private async Task CheckHillFoam()
    {
        _sea.SetHillStrengthPreview(1f);
        await Advance(2);
        var (crest, trough) = HillExtremes();
        using var shader = new Shader { Code = HillProbeCode };
        var field = FoamTransport.CreateField(new(HillProbeSide, HillProbeSide), shader, out var pass);
        Root.AddChild(field);
        _sea.BindHillMaterial(pass);
        pass.SetShaderParameter("width_m", HillProbeWidth);
        var crestMetrics = await CheckHillSite(crest, field, pass);
        var troughMetrics = await CheckHillSite(trough, field, pass);
        Require(crestMetrics.SameShortCrestBirth > troughMetrics.SameShortCrestBirth + 0.01f,
            $"The same incipient short-wave fold must spill more on the hill than in the valley: {crestMetrics}, {troughMetrics}.");
        await CheckHillContact(crest);
        var macro = (OceanHillConfig)_sea.HillConfig.Duplicate();
        macro.ViewMode = OceanHillView.MacroOnly;
        _sea.ApplyHillConfig(macro);
        await Advance(12);
        Require(IsClear(), "The macro-only geometry view retained breaking or contact film.");
        WriteJson("hills", new { crest = crestMetrics, trough = troughMetrics, macro_only_clear = true });
        GD.Print($"Same short crest on the hill/in the valley: {crestMetrics.SameShortCrestBirth:F4}/{troughMetrics.SameShortCrestBirth:F4}. " +
            $"Foam contact P95 errors: {crestMetrics.ContactP95ErrorM:F4}/{troughMetrics.ContactP95ErrorM:F4} m.");
        field.Free();
    }

    private (Vector2 Crest, Vector2 Trough) HillExtremes()
    {
        Vector2 crest = default, trough = default;
        float lowest = float.PositiveInfinity, highest = float.NegativeInfinity;
        for (int z = 256; z < 2304; z += 24)
        for (int x = -1024; x < 1024; x += 24)
        {
            var chart = new Vector2(x, z);
            float height = _sea.SampleMacroHeightAndGradient(chart).X;
            if (height > highest) { highest = height; crest = chart; }
            if (height < lowest) { lowest = height; trough = chart; }
        }
        Require(highest > 2f && lowest < -1f, $"Expected offshore crests and valleys at this seed, found [{lowest}, {highest}] m.");
        return (crest, trough);
    }

    private async Task<HillFoamMeasurement> CheckHillSite(Vector2 chart, SubViewport field, ShaderMaterial pass)
    {
        Pose(chart, 5f + _sea.SampleMacroHeightAndGradient(chart).X, 21f);
        await Advance(12);
        CopyHillProbeState(pass);
        pass.SetShaderParameter("chart_center", chart);
        // Keep the HDR probe's half-float colour precision on wave-scale differences above this crest.
        float datum = Mathf.Round(_sea.SampleMacroHeightAndGradient(chart).X);
        pass.SetShaderParameter("height_datum", datum);
        field.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        await Draw();
        using var image = field.GetTexture().GetImage();
        return MeasureHillSite(chart, datum, image);
    }

    private HillFoamMeasurement MeasureHillSite(Vector2 chart, float datum, Image image)
    {
        var errors = new float[HillProbeSide * HillProbeSide];
        var residuals = new float[errors.Length];
        float falseBirth = 0f, breaking = 0f;
        for (int z = 0; z < HillProbeSide; z++)
        for (int x = 0; x < HillProbeSide; x++)
        {
            Color sample = image.GetPixel(x, z);
            Vector2 point = chart + ((new Vector2(x, z) + Vector2.One * 0.5f) / HillProbeSide - Vector2.One * 0.5f) * HillProbeWidth;
            errors[x + z * HillProbeSide] = Mathf.Abs(datum + sample.R - _sea.SampleVoyageHeight(point));
            residuals[x + z * HillProbeSide] = sample.A;
            falseBirth = Mathf.Max(falseBirth, sample.G);
            breaking += sample.B / errors.Length;
        }
        Array.Sort(errors);
        Array.Sort(residuals);
        int rank = (int)(0.95f * (errors.Length - 1));
        float p95 = errors[rank];
        Require(falseBirth < 0.0001f && breaking > 0.05f, $"Bare hill source {falseBirth}, breaking short crest source {breaking}.");
        Require(errors[^1] <= OceanWaterline.ToleranceMeters,
            $"At {chart} the foam contact surface missed the buoyancy surface by {errors[^1]:F4} m (P95 {p95:F4} m).");
        Require(residuals[rank] < 0.003f && residuals[^1] < 0.01f, $"A foam parcel missed its waterline at {chart}.");
        return new(Pair(chart), _sea.SampleMacroHeightAndGradient(chart).X, p95, errors[^1], residuals[rank], residuals[^1], falseBirth, breaking,
            ReadField(true).Film.Max());
    }

    private void CopyHillProbeState(ShaderMaterial pass)
    {
        FoamTransport.SyncSurface(_water, pass);
        foreach (string name in new[] { "squall", "wave_clock", "ocean_wind", "voyage_open_water",
            "voyage_shelf", "voyage_shelf_domain", "voyage_shelf_axes" })
            pass.SetShaderParameter(name, _water.GetShaderParameter(name));
    }

    private async Task CheckHillContact(Vector2 crest)
    {
        Pose(crest, _sea.SampleMacroHeightAndGradient(crest).X + 5f, 19f);
        await Advance(12);
        float water = _sea.SampleVoyageHeight(crest);
        var dry = crest + Vector2.Right * 12f;
        var touching = ContactBody(crest, water, 2.4f);
        var suspended = ContactBody(dry, _sea.SampleVoyageHeight(dry) + 8f, 2.4f);
        for (int i = 0; i < 30; i++)
        {
            touching.Position = new(crest.X, _sea.SampleVoyageHeight(crest), crest.Y);
            await Advance(1);
        }
        Vector2 wetFilm = ReadContact(crest), dryFilm = ReadContact(dry);
        Require(wetFilm.X > 0.12f && wetFilm.Y > 0.12f && dryFilm.Length() < 0.003f,
            $"Hill contact needs a wetted footprint at both history scales. Wet {wetFilm}, suspended {dryFilm}.");
        WriteJson("hill-contacts", new { chart = Pair(crest), water_y = water, wet_near_far = Pair(wetFilm), dry_near_far = Pair(dryFilm) });
        touching.Free();
        suspended.Free();
    }
}
