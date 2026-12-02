using Godot;
using System;
using System.Threading.Tasks;

public partial class OffshoreFoamReplay
{
    private const float WhitecapHeight = 6f;
    private const float WhitecapPitch = 5f;
    private const float WhitecapYaw = 138f;

    private void SetWhitecapPose()
    {
        Root.Msaa3D = Viewport.Msaa.Msaa2X;
        Pose(Probe, WhitecapHeight, WhitecapPitch, WhitecapYaw);
    }

    private async Task CaptureWhitecapFreeze()
    {
        using var mask = WhitecapMaterial(_water.Shader.Code, probe: true);
        float clock = _sea.VoyageWaveSeconds;
        var camera = _eye.GetCameraTransform();
        using var beauty = await Picture("whitecap-beauty");
        _sea.MaterialOverride = mask;
        using var coverage = await Picture("whitecap-stages");
        _sea.MaterialOverride = _water;
        Require(clock == _sea.VoyageWaveSeconds && camera == _eye.GetCameraTransform(),
            "The whitecap probes must share the same wave time and camera.");
        GD.Print("Whitecap freeze: R=breaking strength, G=fresh surface coverage, B=deep-water blend.");
    }

    private ShaderMaterial WhitecapMaterial(string source, bool probe)
    {
        var shader = new Shader { Code = probe ? WhitecapProbe(source) : source };
        var material = new ShaderMaterial { Shader = shader };
        CopyWhitecapUniforms(material);
        return material;
    }

    private void CopyWhitecapUniforms(ShaderMaterial target)
    {
        foreach (var uniform in target.Shader.GetShaderUniformList())
        {
            var name = uniform.AsGodotDictionary()["name"].AsStringName();
            target.SetShaderParameter(name, _water.GetShaderParameter(name));
        }
    }

    private static string WhitecapProbe(string source)
    {
        source = source.ReplaceLineEndings("\n").TrimEnd();
        source = ProbeDetail(source);
        source = ProbeDeep(source);
        source = PatchProbe(source, "render_mode ", "render_mode unshaded, fog_disabled, ");
        source = PatchProbe(source, "float surface_coverage;", "float surface_coverage;\n\tvec2 stages = vec2(0.0);");
        source = PatchProbe(source, "ALBEDO = deep.pigment;", "ALBEDO = deep.pigment;\n\t\tstages = deep.probe;");
        source = PatchProbe(source, "Whitewater whitewater = shore.whitewater;", """
            Whitewater whitewater = shore.whitewater;
            stages = whitewater.probe;
            if (far_weight > 0.0) stages = mix(stages, deep.probe, far_weight);
            """);
        Require(source.EndsWith('}'), "Could not locate the end of the ocean fragment.");
        return source.Insert(source.Length - 1, "\tif (!FRONT_FACING) discard;\n\tALBEDO = vec3(stages, far_weight);\n\tEMISSION = vec3(0.0);\n\tALPHA = 1.0;\n");
    }

    private static string ProbeDetail(string source)
    {
        source = PatchProbe(source, "struct Whitewater {", "struct Whitewater {\n\tvec2 probe;");
        source = PatchProbe(source, "return Whitewater(bubbles,", "return Whitewater(vec2(0.0), bubbles,");
        source = source.Replace("Whitewater(0.0, 0.0, 0.0, 0.0, 0.0)", "Whitewater(vec2(0.0), 0.0, 0.0, 0.0, 0.0, 0.0)");
        source = PatchProbe(source, "if (!needs_pattern) return finish_foam(air, distant * filter_weight, 0.0, 0.0, 0.0);", """
            if (!needs_pattern) {
                Whitewater water = finish_foam(air, distant * filter_weight, 0.0, 0.0, 0.0);
                water.probe = vec2(breaker, water.surface_foam);
                return water;
            }
            """);
        source = PatchProbe(source, "crest = max(crest, beach_foam_coverage", "float probe_cap = crest.x;\n\tcrest = max(crest, beach_foam_coverage");
        return PatchProbe(source, "add_contact_foam(water, contact, p, pat, history.b);", """
            water.probe = vec2(breaker, min(1.0, probe_cap * whitecap_strength) * (1.0 - anomaly));
            add_contact_foam(water, contact, p, pat, history.b);
            """);
    }

    private static string ProbeDeep(string source)
    {
        source = PatchProbe(source, "struct VoyageDepthFace {", "struct VoyageDepthFace {\n\tvec2 probe;");
        source = PatchProbe(source, "out vec3 emission, out float roughness) {\n\tfloat resolved = voyage_wind_detail_weight",
            "out vec3 emission, out float roughness, out vec2 probe) {\n\tfloat resolved = voyage_wind_detail_weight");
        source = PatchProbe(source, "return fresh;", "probe = vec2(mix(whitecap, local_crest, resolved), fresh);\n\treturn fresh;");
        return PatchProbe(source, "deep.emission, deep.roughness);", "deep.emission, deep.roughness, deep.probe);");
    }

    private static string PatchProbe(string source, string from, string to)
    {
        int at = source.IndexOf(from, StringComparison.Ordinal);
        Require(at >= 0 && at == source.LastIndexOf(from, StringComparison.Ordinal), $"Ambiguous whitecap probe insertion: {from}");
        return source[..at] + to + source[(at + from.Length)..];
    }
}
