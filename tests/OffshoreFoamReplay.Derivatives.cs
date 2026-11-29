using Godot;
using System;
using System.Threading.Tasks;

public partial class OffshoreFoamReplay
{
    private const string FftAtlas = "fft_sea_field";

    private const string FilmFragment = """
            void fragment() {
                if (!FRONT_FACING) discard;
                vec2 parcel = water_position.xz - orbital_sweep;
                vec2 dx = dFdx(parcel), dy = dFdy(parcel);
                float shelf;
                float column = water_position.y - water_sounding(water_position.xz, shelf).z;
                float film = offshore_surface_film(water_position.xz, parcel, mat2(dx, dy),
                        sqrt(max(dot(dx, dx), dot(dy, dy))), column, 0.0);
                float range_m = length(world_surface - CAMERA_POSITION_WORLD);
                float band = range_m < 36.0 ? 0.0 : (range_m < 88.0 ? 0.5 : 1.0);
                ALBEDO = vec3(band, film * 0.5, 1.0);
                ALPHA = 1.0;
            }
            """;

    private const string BirthFragment = """
            void fragment() {
                HillMeshTangents face = hill_mesh_tangents(water_position.xz, hill_face.yz, hill_projection,
                        mesh_slopes, mesh_inverse_map, mesh_short.xyz, mesh_crests.z);
                if (!FRONT_FACING) discard;
                float shelf;
                vec3 sounding = water_sounding(water_position.xz, shelf);
                float elevation = crest_height * max(0.001, wave_scale);
                vec2 source = water_position.xz - orbital_sweep;
                float breaking = hill_breaking_weight(source, hill_face, elevation, face.short_and_compression.w,
                        face.slopes.xy, sounding.x + water_position.y - elevation);
                float birth = crest_front_breaking(source, breaking);
                ALBEDO = vec3(1.0, 0.5 * birth, 1.0);
                ALPHA = 1.0;
            }
            """;

    private async Task CaptureDerivatives()
    {
        Pose(Probe, 5f, 26f);
        var domain = CurrentDomain;
        var near = CurrentNearDomain;
        var spectral = _water.GetShaderParameter(FftAtlas).As<Texture2D>();
        var scales = _water.GetShaderParameter("fft_detail_scale_m").AsVector4();
        using var central = ShortWindDerivativeReference.CentralDifferenceAtlas(spectral, new(scales.X, scales.Y));
        PresentFilm(false, domain, near);
        using var exact = await Picture("wind-spectral");
        _water.SetShaderParameter(FftAtlas, central);
        using var difference = await Picture("wind-central");
        _water.SetShaderParameter(FftAtlas, spectral);
        PresentFilm(true, domain, near);
        using var probe = CoverageProbe(false);
        _sea.MaterialOverride = probe;
        probe.SetShaderParameter(FftAtlas, spectral);
        using var exactSource = await Picture("source-spectral");
        probe.SetShaderParameter(FftAtlas, central);
        using var centralSource = await Picture("source-central");
        _sea.MaterialOverride = _water;
        WriteJson("derivatives", new { wave_seconds = _sea.VoyageWaveSeconds, beauty = PixelDifference(exact, difference),
            source = CompareSources(exactSource, centralSource) });
    }

    private ShaderMaterial CoverageProbe(bool film)
    {
        var source = _water.Shader.Code;
        int fragment = source.IndexOf("void fragment() {", StringComparison.Ordinal);
        Require(fragment >= 0, "Cannot locate the ocean fragment stage.");
        // Use the same displaced vertices, samplers, footprint and coverage function as the production material.
        string body = film ? FilmFragment : BirthFragment;
        var shader = new Shader { Code = source[..fragment].Replace("render_mode ", "render_mode unshaded, fog_disabled, ") + body };
        var diagnostic = new ShaderMaterial { Shader = shader };
        foreach (var uniform in shader.GetShaderUniformList())
        {
            var name = uniform.AsGodotDictionary()["name"].AsStringName();
            diagnostic.SetShaderParameter(name, _water.GetShaderParameter(name));
        }
        return diagnostic;
    }

    private static object CompareSources(Image spectral, Image central)
    {
        spectral.Convert(Image.Format.Rgb8);
        central.Convert(Image.Format.Rgb8);
        var b = spectral.GetData();
        var a = central.GetData();
        int shared = 0, before = 0, after = 0, both = 0;
        // An sRGB green code of 80 corresponds to 0.16 birth concentration in the linear probe.
        for (int i = 0; i < a.Length; i += 3)
        {
            if (Math.Min(Math.Min(a[i], b[i]), Math.Min(a[i + 2], b[i + 2])) < 240) continue;
            shared++;
            bool old = a[i + 1] >= 80, current = b[i + 1] >= 80;
            if (old) before++;
            if (current) after++;
            if (old && current) both++;
        }
        Require(shared > 0 && Math.Min(before, after) > 0, "The diagnostic did not isolate the rendered breaking source.");
        return new { shared_water_pixels = shared, central_active = before, spectral_active = after,
            retained = both, new_positions = after - both, removed_positions = before - both };
    }
}
