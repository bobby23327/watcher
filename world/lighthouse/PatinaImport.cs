using Godot;
using System;
using System.Collections.Generic;

#if TOOLS
[Tool]
public partial class PatinaImport : EditorScenePostImport
{
    public override GodotObject _PostImport(Node scene)
    {
        foreach (Node node in scene.FindChildren("*", "MeshInstance3D", true, false))
        {
            var geometry = ((MeshInstance3D)node).Mesh;
            for (int index = 0; index < geometry.GetSurfaceCount(); index++)
            {
                if (geometry.SurfaceGetMaterial(index) is StandardMaterial3D source &&
                    LighthousePatina.TryCreate(source, out var finish))
                    geometry.SurfaceSetMaterial(index, finish);
            }
        }
        return scene;
    }
}
#endif

internal static class LighthousePatina
{
    internal const string DressedGranite = "Dressed granite";
    private const string SaltBleachedOak = "Salt bleached oak";
    private static readonly Shader HardwareShader = GD.Load<Shader>("res://world/lighthouse/patina.gdshader")
        ?? throw new InvalidOperationException("Lighthouse finishes require the patina shader.");
    private static readonly Color FerrousOxide = new("#885332");
    private static readonly Color CopperOxide = new("#629187");
    private static readonly Color Lichen = new("#50574b");
    private static readonly Color WoodGrain = new("#514638");
    private static readonly Dictionary<string, (Color Deposit, float Pitting)> Finishes = new()
    {
        [DressedGranite] = (Lichen, 0.94f),
        ["Salted sandstone"] = (Lichen, 0.72f),
        ["Weathered copper"] = (CopperOxide, 0.92f),
        ["Folded copper seams"] = (CopperOxide, 0.78f),
        ["Tarred cast iron"] = (FerrousOxide, 0.74f),
        ["Verdigris enamel"] = (FerrousOxide, 0.54f),
        ["Oxidised fasteners"] = (FerrousOxide, 0.86f),
        [SaltBleachedOak] = (WoodGrain, 0.93f),
        ["Worn brass"] = (CopperOxide, 0.5f)
    };

    internal static bool TryCreate(StandardMaterial3D source, out ShaderMaterial patina)
    {
        if (!Finishes.TryGetValue(source.ResourceName, out var finish))
        {
            patina = default;
            return false;
        }
        patina = new ShaderMaterial { Shader = HardwareShader, ResourceName = source.ResourceName };
        patina.SetShaderParameter("pigment", source.AlbedoColor);
        patina.SetShaderParameter("metalness", source.Metallic);
        patina.SetShaderParameter("deposit", finish.Deposit);
        patina.SetShaderParameter("pitting", finish.Pitting);
        patina.SetShaderParameter("timber_grain", source.ResourceName == SaltBleachedOak ? 1f : 0f);
        return true;
    }
}
