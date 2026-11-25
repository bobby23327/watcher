using Godot;
using System;

internal static class RippleSurfaceVariant
{
    private const string Functions = "void fragment() {";
    private const string SurfaceNormal = "sea_face_normal(foam, reflection_cover, ROUGHNESS)";
    private const string Include = "#include \"res://world/weather/wading/ripple_normal.gdshaderinc\"";
    private const string Perturb = "wading_face(" + SurfaceNormal + ", water_position.xz, FRONT_FACING)";

    internal static void Install(ShaderMaterial material, bool sampleNormals = true)
    {
        string source = material.Shader.Code;
        // Only the laboratory instance specializes the production shader, keeping the control scene intact.
        source = InsertOnce(source, Functions, Include + "\n" + Functions);
        var variant = new Shader { Code = InsertOnce(source, SurfaceNormal, sampleNormals ? Perturb : SurfaceNormal) };
        if (variant.GetShaderUniformList().Count == 0) throw new InvalidOperationException("Invalid ripple surface shader.");
        var parameters = new System.Collections.Generic.Dictionary<StringName, Variant>();
        foreach (var uniform in material.Shader.GetShaderUniformList())
        {
            using var entry = uniform.AsGodotDictionary();
            StringName name = entry["name"].AsStringName();
            parameters.Add(name, material.GetShaderParameter(name));
        }
        material.Shader = variant;
        foreach (var parameter in parameters) material.SetShaderParameter(parameter.Key, parameter.Value);
    }

    private static string InsertOnce(string source, string anchor, string replacement)
    {
        int at = source.IndexOf(anchor, StringComparison.Ordinal);
        if (at < 0 || source.IndexOf(anchor, at + anchor.Length, StringComparison.Ordinal) >= 0)
            throw new InvalidOperationException($"Cannot uniquely locate the wading shader hook: {anchor}");
        return source.Replace(anchor, replacement, StringComparison.Ordinal);
    }
}
