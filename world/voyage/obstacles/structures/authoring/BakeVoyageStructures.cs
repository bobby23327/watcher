using Godot;
using System;
using System.IO;
using System.Threading.Tasks;

public partial class BakeVoyageStructures : AsyncSceneTest
{
    protected override Task RunTest()
    {
        Directory.CreateDirectory(ProjectSettings.GlobalizePath($"{VoyageStructureKit.Directory}/models"));
        foreach (string detail in new[] { "near", "proxy" })
        {
            var material = GD.Load<ShaderMaterial>($"{VoyageStructureKit.Directory}/structure_{detail}.tres")
                ?? throw new InvalidOperationException($"Missing shared {detail} structure material.");
            foreach (VoyageObstacleKind kind in Enum.GetValues<VoyageObstacleKind>())
            {
                var obstacle = new VoyageObstacle(string.Empty, kind, 0, Vector2.Zero, 0f, 0);
                if (!obstacle.IsMegastructure) continue;
                Bake(obstacle, material, detail == "proxy");
                Bake(obstacle with { Variant = 1 }, material, detail == "proxy");
            }
        }
        Quit();
        return Task.CompletedTask;
    }

    private static void Bake(VoyageObstacle obstacle, Material material, bool proxy)
    {
        StructureAssembly source = VoyageStructureKit.Assemble(obstacle, proxy ? StructureBuild.Proxy : StructureBuild.Near);
        var root = source.Visual(material);
        var scene = new PackedScene();
        Error packed = scene.Pack(root);
        if (packed != Error.Ok) throw new InvalidOperationException($"Could not pack {obstacle.Kind}: {packed}.");
        string path = VoyageStructureKit.VisualScenePath(obstacle, proxy);
        Error saved = ResourceSaver.Save(scene, path, ResourceSaver.SaverFlags.Compress);
        root.Free();
        if (saved != Error.Ok) throw new InvalidOperationException($"Could not save {path}: {saved}.");
        GD.Print($"{path}: {source.TriangleCount} triangles.");
    }
}
