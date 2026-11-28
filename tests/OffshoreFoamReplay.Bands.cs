using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class OffshoreFoamReplay
{
    private Texture2D PublishedBands => _water.GetShaderParameter("offshore_foam_band_history").As<Texture2D>();
    private readonly record struct Pulse(Color Film, float Combined, float Strongest);

    private async Task CheckBandMemory()
    {
        using var live = PublishedBands.GetImage();
        Require(live.GetSize() == new Vector2I(128, 128) && live.GetFormat() == Image.Format.Rgbah,
            "The active close patch must publish four half-float band histories.");
        var peak = new float[4];
        for (int y = 0; y < live.GetHeight(); y++)
        for (int x = 0; x < live.GetWidth(); x++)
        {
            var film = live.GetPixel(x, y);
            for (int i = 0; i < peak.Length; i++) peak[i] = Math.Max(peak[i], film[i]);
        }
        int activeBands = peak.Count(v => v > 0.001f);
        Require(activeBands >= (_storm ? peak.Length : 1), $"Unexpected live breaking-wave film peaks: {string.Join(", ", peak)}.");
        using var shader = new Shader { Code = PulseProbe };
        var first = FoamTransport.CreateField(new(2, 2), shader, out var a);
        var second = FoamTransport.CreateField(new(2, 2), shader, out var b);
        Root.AddChild(first);
        Root.AddChild(second);
        var swell = await BandPulse(first, a, null, new Vector4(1, 0, 0, 0), 0.50f);
        var both = await BandPulse(second, b, first, new Vector4(0, 0, 0, 1), 0.25f);
        b.SetShaderParameter("previous", default(Variant));
        var aged = await BandPulse(first, a, second, Vector4.Zero, 1f);
        VerifyBandPulses(peak, swell, both, aged);
        first.Free();
        second.Free();
    }

    private async Task<Pulse> BandPulse(SubViewport target, ShaderMaterial pass, SubViewport previous, Vector4 source, float dt)
    {
        pass.SetShaderParameter("previous", previous?.GetTexture());
        pass.SetShaderParameter("pulse", source);
        pass.SetShaderParameter("dt", dt);
        target.RenderTargetUpdateMode = SubViewport.UpdateMode.Once;
        await Draw();
        using var image = target.GetTexture().GetImage();
        var coverage = image.GetPixel(1, 0);
        return new(image.GetPixel(0, 0), coverage.R, coverage.G);
    }

    private void VerifyBandPulses(float[] peak, Pulse swell, Pulse overlap, Pulse aged)
    {
        Require(swell.Film.R > 0.1f && swell.Film.A < 0.001f, "The first swell pulse entered a second band.");
        Require(overlap.Film.R > 0.1f && overlap.Film.A > 0.1f && overlap.Combined > overlap.Strongest + 0.06f,
            $"The later ripple displaced the older swell film: {overlap}.");
        float longRetention = aged.Film.R / overlap.Film.R, rippleRetention = aged.Film.A / overlap.Film.A;
        Require(Mathf.Abs(longRetention - Mathf.Exp(-0.65f)) < 0.01f && Mathf.Abs(rippleRetention - Mathf.Exp(-2.10f)) < 0.01f,
            $"Incorrect one-second swell/ripple film retention: {longRetention:F3}/{rippleRetention:F3}.");
        WriteJson("band-film", new { live_max = peak, swell_after_first = swell.Film.R, swell_at_overlap = overlap.Film.R,
            ripple_at_overlap = overlap.Film.A, combined_coverage = overlap.Combined, strongest_channel = overlap.Strongest,
            swell_retention_1s = longRetention, ripple_retention_1s = rippleRetention });
        GD.Print($"Time-separated swell/ripple foam: {overlap.Film.R:F3} / {overlap.Film.A:F3}, union {overlap.Combined:F3}, " +
            $"one-second retention {longRetention:F3} / {rippleRetention:F3}.");
    }

    private const string PulseProbe = """
        shader_type canvas_item;
        render_mode unshaded, blend_disabled;
        #include "res://world/weather/offshore_foam_band_response.gdshaderinc"
        uniform sampler2D previous : hint_default_transparent, repeat_disable, filter_nearest;
        uniform vec4 pulse;
        uniform float dt;
        void fragment() {
            vec4 film = offshore_band_step(textureLod(previous, vec2(0.25), 0.0), pulse, 0.5, dt);
            float strongest = max(max(film.x, film.y), max(film.z, film.w));
            COLOR = FRAGCOORD.x < 1.0 ? film : vec4(offshore_band_union(film), strongest, 0.0, 1.0);
        }
        """;
}
