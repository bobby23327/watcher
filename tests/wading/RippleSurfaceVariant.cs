using Godot;
using System;

internal static class RippleSurfaceVariant
{
    private const string Perturb = "local_normal = wading_face(local_normal, water_position.xz, FRONT_FACING);";

    internal static void Install(ShaderMaterial material, bool sampleNormals = true)
    {
        if (sampleNormals) return;
        var variant = new Shader { Code = InsertOnce(material.Shader.Code, Perturb, "") };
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
