#if TOOLS
using Godot;
using System;

[Tool]
public partial class FinishImport : EditorScenePostImport
{
    public enum Finish
    {
        Concrete,
        Ferrous,
        Brass,
        Walnut,
        Oilskin,
        Canvas,
    }

    public static readonly Shader PaintShader = GD.Load<Shader>("res://world/materials/painted_finish.gdshader");
    public static readonly Godot.Collections.Dictionary<string, FinishImport.Finish> Finishes = new()
    {
        ["ShutterConcrete"] = Finish.Concrete,
        ["WeatheredSteel"] = Finish.Ferrous,
        ["OxidePrimer"] = Finish.Ferrous,
        ["beam"] = Finish.Ferrous,
        ["oxide"] = Finish.Ferrous,
        ["AgedBrass"] = Finish.Brass,
        ["brass"] = Finish.Brass,
        ["walnut"] = Finish.Walnut,
        ["raincoat"] = Finish.Oilskin,
        ["canvas"] = Finish.Canvas
    };

    public override GodotObject _PostImport(Node scene)
    {
        Godot.Collections.Dictionary<Material, ShaderMaterial> materials = new();
        foreach (MeshInstance3D node in scene.FindChildren("*", "MeshInstance3D", true, false))
        {
            for (int index = 0; index < node.Mesh.GetSurfaceCount(); index++)
            {
                var original = node.Mesh.SurfaceGetMaterial(index) as StandardMaterial3D;
                if (original == null || !Finishes.ContainsKey(original.ResourceName))
                    continue;
                if (!materials.ContainsKey(original))
                {
                    materials[original] = Paint(original);
                }
                node.Mesh.SurfaceSetMaterial(index, materials[original]);
            }
        }
        return scene;
    }

    private ShaderMaterial Paint(StandardMaterial3D source)
    {
        if (source.AlbedoTexture == null)
            throw new InvalidOperationException("Painted finishes require authored pigments.");
        var material = new ShaderMaterial();
        material.ResourceName = source.ResourceName;
        material.Shader = PaintShader;
        material.SetShaderParameter("finish", (int)Finishes[source.ResourceName]);
        material.SetShaderParameter("pigment_map", source.AlbedoTexture);
        material.SetShaderParameter("rough_factor", source.Roughness);
        material.SetShaderParameter("metal_factor", source.Metallic);
        if (source.RoughnessTexture != null)
        {
            material.SetShaderParameter("orm", source.RoughnessTexture);
        }
        if (source.NormalEnabled)
        {
            material.SetShaderParameter("base_normal", source.NormalTexture);
            material.SetShaderParameter("base_relief", source.NormalScale);
        }
        return material;
    }
}
#endif
