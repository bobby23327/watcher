#if TOOLS
using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

internal sealed class VoyagePipelineMaterials
{
    internal const string Reef = "res://world/voyage/obstacles/reefs/reef_stone.gdshader";
    internal const string HlodDither = "res://world/voyage/island_hlod/dither.gdshader";
    internal static readonly IReadOnlyList<string> Shaders =
    [
        "res://world/voyage/legacy_watch/materials/debris.gdshader",
        "res://world/ecology/specimens.gdshader",
        "res://world/voyage/island_hlod/steady.gdshader",
        HlodDither,
        Reef,
        VoyageStructureReflection.CaptureShaderPath,
    ];

    private readonly Dictionary<ShaderMaterial, ShaderMaterial> _seeds = [];

    internal static bool Contains(ShaderMaterial material) =>
        material.Shader is { } shader && Shaders.Contains(shader.ResourcePath, StringComparer.Ordinal);

    internal ShaderMaterial Seed(ShaderMaterial source)
    {
        if (_seeds.TryGetValue(source, out var existing)) return existing;
        var seed = (ShaderMaterial)source.Duplicate();
        seed.ResourceLocalToScene = false;
        seed.NextPass = null;
        // The preparation draw uses the shader's sampler defaults instead of loading any survey textures.
        foreach (var property in seed.GetPropertyList())
        {
            var name = property["name"].AsStringName();
            if (name.ToString().StartsWith("shader_parameter/", StringComparison.Ordinal) &&
                seed.Get(name).VariantType == Variant.Type.Object)
                seed.Set(name, default(Variant));
        }
        _seeds.Add(source, seed);
        return seed;
    }
}
#endif
