using Godot;
using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;

internal static class ModelPaintShaderSource
{
    private const string Brush = "res://world/materials/model_paint/brush_planes.gdshaderinc";
    private const string Burley = "res://world/materials/model_paint/burley_light.gdshaderinc";
    private static readonly Regex Include = new(@"(?m)^[ \t]*#[ \t]*include[ \t]+""([^""]+)""", RegexOptions.Compiled);
    private static readonly Regex Stage = new(@"\bvoid\s+(vertex|fragment|light)\s*\(\s*\)\s*\{", RegexOptions.Compiled);
    private static readonly Regex Flow = new(@"(?m)^[ \t]*#[ \t]*(\w+)[^\r\n]*|[{}]", RegexOptions.Compiled);
    private static readonly Regex Spatial = new(@"\bshader_type\s+spatial\s*;", RegexOptions.Compiled);
    private static readonly Regex Modes = new(@"\brender_mode\s+([^;]+);", RegexOptions.Compiled);
    private static readonly Regex KeepAuthoredShader = new(@"(?m)^[ \t]*#\s*define\s+(?:MODEL_SURFACE_PAINT|PAINTED_FORM_LIGHT|MODEL_PAINT_OPTICAL)\b", RegexOptions.Compiled);
    private static readonly Regex SharedBrdf = new(@"\b(?:ggx_reflection|schlick_weight|burley_diffuse|ggx_distribution|painted_diffuse_tint|painted_sky_pigment)\s*\(", RegexOptions.Compiled);
    private static readonly Regex CommentOrString = new(@"""[^""\r\n]*""|/\*[\s\S]*?\*/|//[^\r\n]*", RegexOptions.Compiled);
    private static readonly Regex KeepNativeLight = new(@"\b(?:BACKLIGHT|CLEARCOAT|ANISOTROPY|SSS_STRENGTH|SSS_TRANSMITTANCE_COLOR|RIM|LIGHT_VERTEX|diffuse_lambert|diffuse_lambert_wrap|diffuse_toon|specular_toon|specular_disabled|vertex_lighting)\b", RegexOptions.Compiled);
    private const string Sample = "\nMpBrushSample mp_material_sample = mp_sample(mp_stroke_anchor, VERTEX);\n";
    private const string Fragment = "\nmp_finish(mp_material_sample, ALBEDO, NORMAL, ROUGHNESS, METALLIC);\n";
    private const string Direct = "\nmp_surface_specular = SPECULAR;\nmp_diffuse_weight = mix(0.30, 0.78, ROUGHNESS) * (1.0 - METALLIC * 0.58);\n";

    internal static bool TryCompose(string code, string resourcePath, bool useUv, out string paintedCode)
    {
        paintedCode = null;
        ArgumentNullException.ThrowIfNull(code);
        string readable = MaskComments(code);
        if (!Spatial.IsMatch(readable) || KeepAuthoredShader.IsMatch(readable) || IsOpticalPass(readable)) return false;
        string expanded = Expand(code, resourcePath, new HashSet<string>());
        readable = MaskComments(expanded);
        if (KeepAuthoredShader.IsMatch(readable) || IsOpticalPass(readable)) return false;
        bool customLight = Regex.IsMatch(readable, @"\bvoid\s+light\s*\(");
        bool direct = !customLight && !KeepNativeLight.IsMatch(readable) &&
            !SharedBrdf.IsMatch(readable);
        string vertex = VertexAnchor(useUv, Regex.IsMatch(readable, @"\bworld_vertex_coords\b"));
        string prefix = "\n#define MODEL_SURFACE_PAINT\n" + (useUv ? "#define MODEL_PAINT_UV\n" : "") + (direct ? "#define MODEL_PAINT_DIRECT\n" : "") +
            $"#include \"{Brush}\"\n";
        string stages = AddStages(expanded, readable, vertex, Fragment + (direct ? Direct : ""));
        paintedCode = stages.Insert(Spatial.Match(readable).Index + Spatial.Match(readable).Length, prefix) +
            (direct ? $"\n#include \"{Burley}\"\n" : "");
        return true;
    }

    private static bool IsOpticalPass(string source)
    {
        foreach (Match mode in Modes.Matches(source))
            if (Regex.IsMatch(mode.Groups[1].Value, @"\b(unshaded|blend_add|blend_sub|blend_mul|depth_test_disabled)\b") ||
                (mode.Value.Contains("skip_vertex_transform") && mode.Value.Contains("depth_draw_never")))
                return true;
        return source.Contains("hint_screen_texture", StringComparison.Ordinal) ||
            source.Contains("hint_depth_texture", StringComparison.Ordinal);
    }

    private static string VertexAnchor(bool useUv, bool world)
    {
        string local = world ? "(inverse(MODEL_MATRIX) * vec4(VERTEX, 1.0)).xyz" : "VERTEX";
        return $"\nmp_stroke_anchor = {local};\n" + (useUv ? "mp_anchor_uv = UV;\n" : "");
    }

    private static string AddStages(string source, string masked, string vertex, string fragment)
    {
        var output = new StringBuilder(source.Length + 1024);
        int position = 0;
        foreach (Match stage in Stage.Matches(masked))
        {
            string name = stage.Groups[1].Value;
            if (name == "light") continue;
            output.Append(source, position, stage.Index - position);
            output.Append("\n#define MP_HAS_").AppendLine(name.ToUpperInvariant());
            output.Append(source, stage.Index, stage.Length);
            position = stage.Index + stage.Length;
            if (name == "vertex") output.Append(vertex);
            else
            {
                output.Append(Sample);
                int end = FragmentEnd(masked, position);
                output.Append(source, position, end - position).Append(fragment);
                position = end;
            }
        }
        output.Append(source, position, source.Length - position);
        output.Append("\n#ifndef MP_HAS_VERTEX\nvoid vertex() {").Append(vertex).AppendLine("}\n#endif");
        output.Append("#ifndef MP_HAS_FRAGMENT\nvoid fragment() {").Append(Sample).Append(fragment).AppendLine("}\n#endif");
        return output.ToString();
    }

    private static int FragmentEnd(string masked, int position)
    {
        int depth = 1;
        var conditions = new Stack<int>();
        for (Match token = Flow.Match(masked, position); token.Success; token = token.NextMatch())
        {
            if (token.Groups[1].Success)
            {
                string directive = token.Groups[1].Value;
                if (directive is "if" or "ifdef" or "ifndef") conditions.Push(depth);
                else if (conditions.Count > 0 && (directive is "else" or "elif")) depth = conditions.Peek();
                else if (conditions.Count > 0 && directive == "endif") conditions.Pop();
                continue;
            }
            if (token.Value == "{") depth++;
            else if (--depth == 0) return token.Index;
        }
        throw new FormatException("Missing closing brace for the spatial fragment processor.");
    }

    private static string Expand(string code, string owner, HashSet<string> stack)
    {
        // The shader may get instantiated in memory, so resolve original include paths before composing.
        string masked = MaskComments(code);
        var output = new StringBuilder(code.Length);
        int cursor = 0;
        foreach (Match include in Include.Matches(masked))
        {
            string path = include.Groups[1].Value;
            if (!path.StartsWith("res://", StringComparison.Ordinal) && !path.StartsWith("uid://", StringComparison.Ordinal))
                path = owner.GetBaseDir().PathJoin(path).SimplifyPath();
            if (!stack.Add(path)) throw new FormatException($"Circular spatial shader include '{path}'.");
            var file = GD.Load<ShaderInclude>(path) ?? throw new InvalidOperationException($"Missing shader include '{path}'.");
            output.Append(code, cursor, include.Index - cursor).Append("\n// ").AppendLine(path);
            output.AppendLine(Expand(file.Code, file.ResourcePath, stack));
            stack.Remove(path);
            cursor = include.Index + include.Length;
        }
        return output.Append(code, cursor, code.Length - cursor).ToString();
    }

    private static string MaskComments(string source)
    {
        // Protect quoted res:// paths. Whitespace keeps token offsets aligned with the original shader.
        return CommentOrString.Replace(source, match => match.Value[0] == '"' ? match.Value :
            string.Create(match.Length, match.Value, (chars, block) =>
            {
                for (int i = 0; i < chars.Length; i++) chars[i] = block[i] is '\r' or '\n' ? block[i] : ' ';
            }));
    }
}
