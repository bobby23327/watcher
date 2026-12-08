#if TOOLS
using Godot;
using System;
using System.Collections.Generic;
using System.Text;

internal sealed class VoyagePipelineMaterials
{
    internal const string Reef = "res://world/voyage/obstacles/reefs/reef_stone.gdshader";
    internal const string HlodDither = "res://world/voyage/island_hlod/dither.gdshader";
    internal const string Runoff = RegionalGraphicsSources.RunoffShader;
    internal const string Searchlight = "res://game/voyage/boat/searchlight_scatter.gdshader";
    internal const string Structure = "res://world/voyage/obstacles/structures/structure_weathering.gdshader";
    internal static readonly IReadOnlyList<string> RequiredShaders =
    [
        "res://world/voyage/legacy_watch/materials/debris.gdshader",
        "res://world/ecology/specimens.gdshader",
        "res://world/voyage/island_hlod/steady.gdshader",
        HlodDither,
        Reef,
        Structure,
        VoyageStructureReflection.CaptureShaderPath,
        Runoff,
        VoyageLeviathanVisuals.SkinShader,
        VoyageLeviathanVisuals.SplashShader,
    ];

    private readonly Dictionary<Material, Material> _seeds = [];
    private readonly PlaceholderTexture2D _texture = new() { Size = Vector2.One };

    internal static bool Contains(Material material) => material is BaseMaterial3D ||
        material is ShaderMaterial { Shader: { } shader } && shader.ResourcePath.EndsWith(".gdshader", StringComparison.Ordinal);

    internal Material Seed(Material source)
    {
        if (_seeds.TryGetValue(source, out var existing)) return existing;
        var seed = (Material)source.Duplicate();
        seed.ResourceLocalToScene = false;
        seed.NextPass = null;
        StripSurveyTextures(seed);
        _seeds.Add(source, seed);
        return seed;
    }

    private void StripSurveyTextures(Material seed)
    {
        foreach (var property in seed.GetPropertyList())
        {
            var name = property["name"].AsStringName();
            var value = seed.Get(name);
            // Keep the native StandardMaterial texture bindings without including high-resolution art.
            if (value.VariantType != Variant.Type.Object) continue;
            if (seed is BaseMaterial3D && value.AsGodotObject() is Texture2D)
                seed.Set(name, _texture);
            else if (name.ToString().StartsWith("shader_parameter/", StringComparison.Ordinal))
                seed.Set(name, default(Variant));
        }
    }

    internal static string Signature(Material material) => material is ShaderMaterial authored ?
        authored.Shader.ResourcePath : StandardSignature((BaseMaterial3D)material);

    private static string StandardSignature(BaseMaterial3D material)
    {
        // Native pipelines may register before the same material is rebound to its ModelPaint program.
        var state = new StringBuilder(material.GetClass()).Append(ModelPaintStandard.Source(material));
        foreach (var property in material.GetPropertyList())
        {
            var name = property["name"].AsStringName();
            if (((PropertyUsageFlags)property["usage"].AsInt64() & PropertyUsageFlags.Storage) == 0 ||
                name.ToString().StartsWith("resource_", StringComparison.Ordinal) || name == "render_priority") continue;
            var value = material.Get(name);
            if (value.VariantType is Variant.Type.Bool or Variant.Type.Int)
                state.Append('|').Append(name).Append('=').Append(value);
            else if (value.VariantType == Variant.Type.Object && value.AsGodotObject() is Texture2D)
                state.Append('|').Append(name);
        }
        return $"Standard/{ShaderProgramBake.Hash(state.ToString())}";
    }
}
#endif
