#if TOOLS
using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

internal sealed class VoyagePipelineMaterials
{
    private readonly Dictionary<string, Material> _seeds = [];
    private ImageTexture _texel;
    private ImageTexture _bridgeState;

    internal string Identify(Material material) => material switch
    {
        null => "default",
        ShaderMaterial { Shader: { } shader } when shader.ResourcePath.EndsWith(".gdshader", StringComparison.Ordinal) => shader.ResourcePath,
        BaseMaterial3D generated => GeneratedKey(generated),
        _ => throw new InvalidDataException($"Unsupported voyage material {material.ResourcePath} ({material.GetClass()}).")
    };

    private static string GeneratedKey(BaseMaterial3D material)
    {
        var key = new StringBuilder(material.GetClass());
        var properties = material.GetPropertyList();
        foreach (var property in properties)
        {
            var name = property["name"].AsStringName();
            var type = (Variant.Type)property["type"].AsInt32();
            var usage = (PropertyUsageFlags)property["usage"].AsInt32();
            if (!usage.HasFlag(PropertyUsageFlags.Storage) || type is not (Variant.Type.Bool or Variant.Type.Int)) continue;
            if (name == Resource.PropertyName.ResourceLocalToScene || name == Material.PropertyName.RenderPriority) continue;
            var value = material.Get(name);
            key.Append('|').Append(name).Append('=').Append(type == Variant.Type.Bool ? (value.AsBool() ? 1 : 0) : value.AsInt64());
        }
        for (int index = 0; index < (int)BaseMaterial3D.TextureParam.Max; index++)
            if (material.GetTexture((BaseMaterial3D.TextureParam)index) != null) key.Append("|texture:").Append(index);
        return key.ToString();
    }

    internal Material Seed(Material original, string key)
    {
        if (original == null) return null;
        if (_seeds.TryGetValue(key, out var saved)) return saved;
        Material seed = original is ShaderMaterial shader ? CreateShaderMaterial(shader.Shader) :
            CopyGenerated((BaseMaterial3D)original);
        _seeds.Add(key, seed);
        return seed;
    }

    private ShaderMaterial CreateShaderMaterial(Shader shader)
    {
        var seed = new ShaderMaterial { Shader = shader };
        if (shader.ResourcePath is not ("res://world/island/rope_bridge/hemp.gdshader" or
            "res://world/island/rope_bridge/bridge_hitch.gdshader" or "res://world/island/rope_bridge/bridge_ribbon.gdshader"))
            return seed;
        // Rig shaders read a deformation chart even for a single stationary bay.
        seed.SetShaderParameter("bridge_state", _bridgeState ??= EmptyBridgeState());
        seed.SetShaderParameter("bridge_origin", new Vector3(-0.4f, 0.3f, 0f));
        seed.SetShaderParameter("bridge_run", new Vector3(0.8f, 0f, 0f));
        seed.SetShaderParameter("bridge_side", Vector3.Back);
        seed.SetShaderParameter("bridge_bays", 1);
        seed.SetShaderParameter("bridge_width", 0.35f);
        seed.SetShaderParameter("bridge_fittings", new Vector4(BridgeJoinery.DeckRopeOffset, BridgeRopes.CarrierDepth, 0.03f, 0.3f));
        return seed;
    }

    private static ImageTexture EmptyBridgeState()
    {
        using var image = Image.CreateEmpty(2, 3, false, Image.Format.Rgbaf);
        return ImageTexture.CreateFromImage(image);
    }

    private BaseMaterial3D CopyGenerated(BaseMaterial3D original)
    {
        var seed = (BaseMaterial3D)original.Duplicate();
        seed.ResourceLocalToScene = false;
        seed.NextPass = null;
        // Generated shader branches can depend on a texture being assigned.
        for (int index = 0; index < (int)BaseMaterial3D.TextureParam.Max; index++)
        {
            var channel = (BaseMaterial3D.TextureParam)index;
            if (seed.GetTexture(channel) != null) seed.SetTexture(channel, _texel ??= CreateTexel());
        }
        return seed;
    }

    private static ImageTexture CreateTexel()
    {
        using var image = Image.CreateEmpty(1, 1, false, Image.Format.Rgba8);
        image.Fill(Colors.White);
        return ImageTexture.CreateFromImage(image);
    }
}
#endif
