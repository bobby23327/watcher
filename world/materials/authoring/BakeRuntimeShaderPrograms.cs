#if TOOLS
using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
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
        using var programs = new ShaderProgramBake("RuntimeShaderPrograms");
        var paths = GameResourceRoots.SelectMany(path => ShaderProgramBake.FindResources(path, [".gdshader"]))
            .Order(StringComparer.Ordinal).ToArray();
        if (paths.Length == 0 || !SkinnedShaderSources.IsSubsetOf(paths))
            throw new InvalidDataException("The runtime shader samples no longer match the game resource tree.");
        foreach (string path in paths) AddPrograms(programs, path);
        VoyagePipelineSources.ReadPrograms(VoyagePipelineSources.Route.Opening, programs.Observe);
        programs.Save(Destination);
        Quit();
        return Task.CompletedTask;
    }

    private static void AddPrograms(ShaderProgramBake programs, string path)
    {
        Shader source = ShaderProgramBake.Require<Shader>(path);
        programs.AddShader(path, source);
        bool canCompose = programs.AddPaint($"{path}/ModelPaint", source.Code, path, skinUv: false);
        if (canCompose && SkinnedShaderSources.Contains(path))
            programs.AddPaint($"{path}/ModelPaintSkinUv", source.Code, path, skinUv: true, required: true);
    }
}

internal sealed class ShaderProgramBake(string name) : IDisposable
{
    private readonly ResourcePreloader _programs = new() { Name = name };
    private readonly HashSet<string> _generated = new(StringComparer.Ordinal);
    private readonly HashSet<string> _authored = new(StringComparer.Ordinal);
    private readonly HashSet<(ulong Material, bool SkinUv)> _observed = [];
    private int _standardPrograms;

    internal static T Require<T>(string path) where T : Resource =>
        ResourceLoader.Load<T>(path) ?? throw new FileNotFoundException($"Missing bake source {path}.", path);

    internal static IEnumerable<string> FindResources(string directory, string[] extensions)
    {
        if (!DirAccess.DirExistsAbsolute(directory))
            throw new DirectoryNotFoundException($"Missing bake source directory {directory}.");
        if (Godot.FileAccess.FileExists(directory.PathJoin(".gdignore"))) yield break;
        foreach (string file in DirAccess.GetFilesAt(directory))
            if (extensions.Contains(Path.GetExtension(file), StringComparer.Ordinal))
                yield return directory.PathJoin(file);
        foreach (string child in DirAccess.GetDirectoriesAt(directory))
            foreach (string path in FindResources(directory.PathJoin(child), extensions))
                yield return path;
    }

    internal void AddShader(string name, Shader shader)
    {
        if (_authored.Add(shader.ResourcePath))
            _programs.AddResource(name, new ShaderMaterial { Shader = shader });
    }

    internal bool AddPaint(string name, string code, string path, bool skinUv, bool required = false)
    {
        if (ModelPaintShaderSource.TryCompose(code, path, skinUv, out string painted))
        {
            AddGenerated(name, painted);
            return true;
        }
        if (required) throw new InvalidDataException($"Expected a ModelPaint shader variant for {path}.");
        return false;
    }

    internal void Observe(Material material, bool skinUv)
    {
        if (!_observed.Add((material.GetInstanceId(), skinUv))) return;
        if (material is BaseMaterial3D standard)
        {
            string source = ModelPaintStandard.Source(standard);
            if (source != null && ModelPaintShaderSource.TryCompose(source, "", skinUv, out string code)
                && AddGenerated(null, code, "ModelPaintStandard")) _standardPrograms++;
        }
        else if (material is ShaderMaterial { Shader: { } shader })
        {
            string path = shader.ResourcePath;
            if (path.EndsWith(".gdshader", StringComparison.Ordinal)) AddShader(path, shader);
            AddPaint($"{path}/{(skinUv ? "ModelPaintSkinUv" : "ModelPaint")}", shader.Code, path, skinUv);
        }
    }

    internal static string Hash(string code) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(code)));

    private bool AddGenerated(string name, string code, string prefix = "Generated")
    {
        string hash = Hash(code);
        if (!_generated.Add(hash)) return false;
        if (string.IsNullOrEmpty(name) || _programs.HasResource(name)) name = $"{prefix}/{hash}";
        _programs.AddResource(name, new ShaderMaterial { Shader = new Shader { Code = code } });
        return true;
    }

    internal void Save(string destination)
    {
        if (_standardPrograms == 0) throw new InvalidDataException($"{_programs.Name} surveyed no ModelPaintStandard programs.");
        // Export visits the materials without instantiating the catalog during play.
        using var packed = new PackedScene();
        if (packed.Pack(_programs) != Error.Ok) throw new InvalidDataException($"Cannot pack {destination}.");
        var error = ResourceSaver.Save(packed, destination, ResourceSaver.SaverFlags.Compress);
        if (error != Error.Ok) throw new IOException($"Cannot save {destination}: {error}.");
        GD.Print($"Saved {_programs.GetResourceList().Length} programs to {destination}: " +
            $"{_authored.Count} authored, {_generated.Count} generated ({_standardPrograms} ModelPaintStandard).");
    }

    public void Dispose() => _programs.Free();
}
#endif
