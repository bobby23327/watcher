using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class OffshoreFoamReplay
{
    private async Task CheckFoamLevels()
    {
        var far = ReadField();
        var near = ReadField(true);
        Require(Mathf.IsEqualApprox(far.Cell, 1.25f) && Mathf.IsEqualApprox(near.Cell, 0.25f) &&
            near.Side == 192 && far.Side == 192, "Unexpected outer or fine foam footprint.");
        var target = FindOuterFilm(far);
        Pose(target, 5f, 24f);
        _sea._Process(0);
        await Draw();
        AssertSameField(far, ReadField(), "leaving only the fine domain");
        Require(CurrentNearDomain.W == 0f, "A disjoint fine window survived inside the outer domain.");
        for (int i = 0; i < 8 && CurrentNearDomain.W == 0f; i++) await Advance(1);
        var first = ReadField(true);
        int inherited = first.Film.Where((film, i) => first.Source[i] < 0.001f && film > 0.02f).Count();
        Require(inherited > 0, "New fine texels lost the overlapping source-free outer film.");
        await CheckFoamTransition();
        await CheckBandSources(inherited);
        await CheckBandMemory();
        await CheckLevelControls();
        await CheckRetainedVolume();
        GD.Print($"Foam windows {far.Cell:F2} / {near.Cell:F2} m per texel, {inherited} occupied source-free fine texels on entry.");
    }

    private async Task CheckLevelControls()
    {
        var owner = _sea.GetNode<OffshoreFoam>("OffshoreFoam");
        var fine = ReadField(true);
        owner.ConfigureLevels(OffshoreFoamCoverage.Near, false);
        AssertSameField(fine, ReadField(true), "disabling the outer level");
        await Advance(8);
        Require(CurrentDomain.W == 0f && CurrentNearDomain.W > 0f, "The near-only profile published outer history.");
        owner.ConfigureLevels(OffshoreFoamCoverage.Far, false);
        await Advance(8);
        Require(CurrentDomain.W > 0f && CurrentNearDomain.W == 0f && PublishedBands == null, "The far-only profile published fine history.");
        owner.ConfigureLevels(OffshoreFoamCoverage.Disabled, false);
        await Advance(8);
        Require(IsClear(), "The disabled foam levels retained or published a texture.");
        owner.ConfigureLevels(OffshoreFoamCoverage.Both, true);
        await Advance(60);
        Require(CurrentDomain.W > 0f && CurrentNearDomain.W > 0f, "Both foam levels must restart after disabling them.");
    }

    private void PresentFilm(bool visible, Vector4 far, Vector4 near)
    {
        _water.SetShaderParameter(DomainUniform, visible ? far : Vector4.Zero);
        _water.SetShaderParameter(NearDomainUniform, visible ? near : Vector4.Zero);
    }

    private async Task CheckBandSources(int inherited)
    {
        var production = GD.Load<Shader>("res://world/weather/offshore_foam_transport.gdshader").Code;
        using var shader = new Shader { Code = production[..production.IndexOf("void fragment()", StringComparison.Ordinal)] + BandProbe };
        var view = FoamTransport.CreateField(new(5, 2), shader, out var pass);
        pass.SetShaderParameter("ocean_wind", Vector2.Right);
        Root.AddChild(view);
        view.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        await Draw();
        using var strip = view.GetTexture().GetImage();
        var values = Enumerable.Range(0, 5).Select(i => strip.GetPixel(i, 0)).ToArray();
        Require(values.Take(4).All(c => c.R > 0.18f) && values[4].R <= 0.001f && values.All(c => c.B <= 0.001f),
            "A compressed individual band should spill on the front and stop on the back even with an area-preserving combined map.");
        Require(values[2].G < values[2].R * 0.5f && values[3].G <= 0.001f, "The coarse history aliased fine-band breaking.");
        WriteJson("foam-levels", new { inherited_source_free_texels = inherited,
            near_birth = values.Select(c => c.R), far_birth = values.Select(c => c.G), back_birth = values.Select(c => c.B) });
        view.Free();
    }

    private static Vector2 FindOuterFilm(Field field)
    {
        var center = new Vector2(field.Domain.X, field.Domain.Y);
        Vector2 winner = center;
        float best = 0f;
        for (int y = field.Side / 8; y < field.Side * 7 / 8; y++)
        for (int x = field.Side / 8; x < field.Side * 7 / 8; x++)
        {
            var offset = new Vector2(x + 0.5f - field.Side / 2f, y + 0.5f - field.Side / 2f) * field.Cell;
            if (Mathf.Max(Mathf.Abs(offset.X), Mathf.Abs(offset.Y)) <= 52f) continue;
            int index = y * field.Side + x;
            float residual = field.Film[index] * (1f - field.Source[index]);
            if (residual <= best) continue;
            best = residual;
            winner = center + offset;
        }
        Require(best > 0.03f, "The outer window contains no measurable trail for the fine scroll test.");
        return winner;
    }

    private async Task CheckFoamTransition()
    {
        const int samples = 5;
        using var shader = new Shader { Code = LevelProbe };
        var view = FoamTransport.CreateField(new(samples, 2), shader, out var pass);
        using var nearWave = ConstantField(new Color(0.20f, 0f, 0f, 0.70f));
        using var farWave = ConstantField(new Color(0.80f, 0f, 0f, 0.30f));
        using var contact = ConstantField(new Color(0.65f, 0.25f, 0f, 1f));
        pass.SetShaderParameter(NearDomainUniform, new Vector4(5, -3, 1f / 48f, 1));
        pass.SetShaderParameter(DomainUniform, new Vector4(5, -3, 1f / 240f, 1));
        pass.SetShaderParameter(NearHistoryUniform, nearWave);
        pass.SetShaderParameter(HistoryUniform, farWave);
        pass.SetShaderParameter("offshore_contact_history", contact);
        pass.SetShaderParameter("offshore_contact_active", true);
        Root.AddChild(view);
        view.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        await Draw();
        using var strip = view.GetTexture().GetImage();
        for (int i = 0; i < samples; i++) CheckLevelPixel(strip.GetPixel(i, 0), i);
        view.Free();
    }

    private static void CheckLevelPixel(Color sample, int index)
    {
        var near = new Vector3(0.20f, 0.70f, 0.65f);
        var far = new Vector3(0.80f, 0.30f, 0.25f);
        float weight = index < 2 ? 0f : index > 2 ? 1f : 0.5f;
        var observed = new Vector3(sample.R, sample.G, sample.B);
        Require(observed.DistanceTo(near.Lerp(far, weight)) < 0.003f, $"Level transition sample {index}: {observed}.");
    }

    private static ImageTexture ConstantField(Color value)
    {
        using var image = Image.CreateEmpty(2, 2, false, Image.Format.Rgbah);
        image.Fill(value);
        return ImageTexture.CreateFromImage(image);
    }

    private const string LevelProbe = """
        shader_type canvas_item;
        render_mode unshaded, blend_disabled;
        #include "res://world/weather/offshore_foam_sampling.gdshaderinc"
        void fragment() {
            float e[5] = {0.0, 0.35, 0.42, 0.49, 0.55};
            vec2 p = offshore_foam_near_domain.xy + vec2(e[int(FRAGCOORD.x)] / offshore_foam_near_domain.z, 0.0);
            vec2 uv = (p - offshore_foam_domain.xy) * offshore_foam_domain.z + 0.5;
            COLOR = vec4(offshore_history_layers(p, p, uv), 1.0);
        }
        """;

    private const string BandProbe = """
        void fragment() {
            FoamSurface test;
            test.mapping = mat2(1.0);
            test.gradient = vec2(0.0);
            test.band_compression = vec4(0.0);
            int i = int(FRAGCOORD.x);
            if (i < 4) test.band_compression[i] = 0.5;
            float fine = breaking_band_source(test, 0.25);
            float coarse = breaking_band_source(test, 1.25);
            test.gradient = vec2(1.0, 0.0);
            COLOR = vec4(fine, coarse, breaking_band_source(test, 0.25), 1.0);
        }
        """;
}
