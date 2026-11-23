#if TOOLS
using Godot;

[Tool]
public partial class PatinaImport : EditorScenePostImport
{
    public static readonly Shader HardwareShader = GD.Load<Shader>("res://world/lighthouse/patina.gdshader");
    public static readonly Color FerrousOxide = new Color("#885332");
    public static readonly Color CopperOxide = new Color("#629187");
    public static readonly Color Lichen = new Color("#50574b");
    public static readonly Color WoodGrain = new Color("#514638");
    public static readonly Godot.Collections.Dictionary<string, Godot.Collections.Array> Finishes = new()
    {
        ["Dressed granite"] = new Godot.Collections.Array { Lichen, 0.94f },
        ["Salted sandstone"] = new Godot.Collections.Array { Lichen, 0.72f },
        ["Weathered copper"] = new Godot.Collections.Array { CopperOxide, 0.92f },
        ["Folded copper seams"] = new Godot.Collections.Array { CopperOxide, 0.78f },
        ["Tarred cast iron"] = new Godot.Collections.Array { FerrousOxide, 0.74f },
        ["Verdigris enamel"] = new Godot.Collections.Array { FerrousOxide, 0.54f },
        ["Oxidised fasteners"] = new Godot.Collections.Array { FerrousOxide, 0.86f },
        ["Salt bleached oak"] = new Godot.Collections.Array { WoodGrain, 0.93f },
        ["Worn brass"] = new Godot.Collections.Array { CopperOxide, 0.5f }
    };

    public override GodotObject _PostImport(Node scene)
    {
        foreach (Node node in scene.FindChildren("*", "MeshInstance3D", true, false))
        {
            var geometry = ((MeshInstance3D)node).Mesh;
            for (int index = 0; index < geometry.GetSurfaceCount(); index++)
            {
                var finish = geometry.SurfaceGetMaterial(index) as StandardMaterial3D;
                if (finish != null && Finishes.ContainsKey(finish.ResourceName))
                {
                    geometry.SurfaceSetMaterial(index, WeatheredFinish(finish));
                }
            }
        }
        return scene;
    }

    private ShaderMaterial WeatheredFinish(StandardMaterial3D source)
    {
        var patina = new ShaderMaterial();
        Godot.Collections.Array finish = Finishes[source.ResourceName];
        patina.Shader = HardwareShader;
        patina.ResourceName = source.ResourceName;
        patina.SetShaderParameter("pigment", source.AlbedoColor);
        patina.SetShaderParameter("metalness", source.Metallic);
        patina.SetShaderParameter("deposit", finish[0]);
        patina.SetShaderParameter("pitting", finish[1]);
        patina.SetShaderParameter("timber_grain", source.ResourceName == "Salt bleached oak" ? 1.0f : 0.0f);
        return patina;
    }
}
#endif
