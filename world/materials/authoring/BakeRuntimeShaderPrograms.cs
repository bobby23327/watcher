#if TOOLS
using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class BakeRuntimeShaderPrograms : AsyncSceneTest
{
    private const string Destination = "res://world/materials/runtime_shader_programs.scn";
    private static readonly string[] GameResourceRoots = ["res://game", "res://world"];
    private static readonly HashSet<string> SkinnedShaderSources = new(StringComparer.Ordinal)
    {
        "res://game/keeper/keeper_finish.gdshader",
        "res://world/island/rope_bridge/plank.gdshader",
        "res://world/materials/model_paint/empty_surface.gdshader",
        "res://world/weather/gulls/art/plumage.gdshader",
    };

    protected override Task RunTest()
    {
        var programs = new ResourcePreloader { Name = "RuntimeShaderPrograms" };
        try
        {
            var paths = GameResourceRoots.SelectMany(FindShaderPaths).Order(StringComparer.Ordinal).ToArray();
            if (paths.Length == 0 || !SkinnedShaderSources.IsSubsetOf(paths))
                throw new InvalidDataException("The runtime shader samples no longer match the game resource tree.");
            foreach (string path in paths) AddPrograms(programs, path);
            Save(programs);
            GD.Print($"Saved {programs.GetResourceList().Length} programs from {paths.Length} authored shaders to {Destination}.");
        }
        finally { programs.Free(); }
        Quit();
        return Task.CompletedTask;
    }

    private static IEnumerable<string> FindShaderPaths(string directory)
    {
        if (Godot.FileAccess.FileExists(directory.PathJoin(".gdignore"))) yield break;
        foreach (string file in DirAccess.GetFilesAt(directory))
            if (file.EndsWith(".gdshader", StringComparison.Ordinal)) yield return directory.PathJoin(file);
        foreach (string child in DirAccess.GetDirectoriesAt(directory))
            foreach (string path in FindShaderPaths(directory.PathJoin(child))) yield return path;
    }

    private static void AddPrograms(ResourcePreloader programs, string path)
    {
        var source = GD.Load<Shader>(path) ?? throw new FileNotFoundException($"Missing runtime shader {path}.", path);
        programs.AddResource(path, new ShaderMaterial { Shader = source });
        if (!ModelPaintShaderSource.TryCompose(source.Code, path, useUv: false, out string rigid)) return;
        programs.AddResource($"{path}/ModelPaint", new ShaderMaterial { Shader = new Shader { Code = rigid } });
        if (!SkinnedShaderSources.Contains(path)) return;
        if (!ModelPaintShaderSource.TryCompose(source.Code, path, useUv: true, out string skinned))
            throw new InvalidDataException($"Expected a ModelPaint shader variant with skin UVs for {path}.");
        programs.AddResource($"{path}/ModelPaintSkinUv", new ShaderMaterial { Shader = new Shader { Code = skinned } });
    }

    private static void Save(ResourcePreloader programs)
    {
        // The export preset includes these materials without instantiating them during play.
        using var packed = new PackedScene();
        if (packed.Pack(programs) != Error.Ok) throw new InvalidDataException("Cannot pack runtime shader samples.");
        var error = ResourceSaver.Save(packed, Destination, ResourceSaver.SaverFlags.Compress);
        if (error != Error.Ok) throw new IOException($"Cannot save {Destination}: {error}.");
    }
}
#endif
