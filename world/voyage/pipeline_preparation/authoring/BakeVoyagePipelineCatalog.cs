#if TOOLS
using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;

public partial class BakeVoyagePipelineCatalog : AsyncSceneTest
{
    private const string Destination = "res://world/voyage/pipeline_preparation/voyage_surfaces.scn";
    private const string ReferenceOption = "--catalog-reference=";
    private const int MaximumSamples = 192;
    private const int MaximumBytes = 96 * 1024;
    private const int Transform2DFloats = 8, Transform3DFloats = 12, ColorFloats = 4;
    private static readonly string[] RequiredShaders =
    [
        "world/voyage/legacy_watch/materials/debris.gdshader",
        "world/ecology/specimens.gdshader",
        "world/voyage/island_hlod/steady.gdshader",
        "world/voyage/island_hlod/dither.gdshader",
        "world/voyage/obstacles/structures/structure_weathering.gdshader",
        "world/voyage/obstacles/surface/voyage_structure_reflection_capture.gdshader",
        "world/island/rope_bridge/plank.gdshader",
        "world/island/rope_bridge/hemp.gdshader"
    ];
    private static readonly StringName Capture = "pipeline_capture";
    private static readonly StringName DitherProgress = "hlod_progress";
    private readonly VoyagePipelineMaterials _materials = new();
    private readonly HashSet<SampleKey> _keys = [];
    private readonly ResourcePreloader _catalog = new() { Name = "VoyageSurfaces" };

    private readonly record struct SampleKey(string Material, VoyagePipelineMesh.Layout Layout,
        VoyagePipelineMesh.Layout? Shadow, bool Skinned, bool Capture, bool Fade, bool Transparent,
        MultiMesh.TransformFormatEnum? Batch, bool Colors, bool CustomData,
        GeometryInstance3D.ShadowCastingSetting CastShadow, GeometryInstance3D.GIModeEnum GI);

    protected override Task RunTest()
    {
        try
        {
            VoyagePipelineSources.Read(Root, Add);
            ReportCoverage("Sources", _keys);
            string reference = OS.GetCmdlineUserArgs().SingleOrDefault(arg => arg.StartsWith(ReferenceOption, StringComparison.Ordinal));
            if (reference != null) AddReference(reference[ReferenceOption.Length..]);
            Save();
            Quit();
            return Task.CompletedTask;
        }
        finally { _catalog.Free(); }
    }

    private void Add(VoyagePipelineSources.Source source, Mesh mesh, int surface, Material material)
    {
        var key = Describe(source, mesh, surface, material);
        if (!_keys.Add(key)) return;
        if (_keys.Count > MaximumSamples) throw new InvalidDataException($"The voyage pipeline catalog exceeded {MaximumSamples} samples.");
        var materialSeed = _materials.Seed(material, key.Material);
        var sample = VoyagePipelineMesh.Create(key.Layout, materialSeed);
        if (key.Shadow is { } shadowFormat) sample.ShadowMesh = VoyagePipelineMesh.Create(shadowFormat);
        var instance = source.Batch != null ? Batch(sample, source.Batch, materialSeed) : new MeshInstance3D { Mesh = sample };
        Configure(instance, source, materialSeed);
        var entry = source.Skinned ? Skinned((MeshInstance3D)instance) : instance;
        entry.Name = $"Surface{_keys.Count:D3}_{source.Group}";
        if (source.Capture) entry.SetMeta(Capture, true);
        AddEntry(entry);
    }

    private SampleKey Describe(VoyagePipelineSources.Source source, Mesh mesh, int surface, Material material)
    {
        var shadow = (mesh as ArrayMesh)?.ShadowMesh;
        var shadowLayout = shadow != null ? VoyagePipelineMesh.ReadLayout(shadow, surface) : (VoyagePipelineMesh.Layout?)null;
        var batch = source.Batch;
        return new(_materials.Identify(material), VoyagePipelineMesh.ReadLayout(mesh, surface), shadowLayout,
            source.Skinned, source.Capture, source.Fade, source.Transparent, batch?.TransformFormat, batch?.UseColors == true,
            batch?.UseCustomData == true, source.CastShadow, source.GI);
    }

    private void AddEntry(Node3D entry)
    {
        try
        {
            var packed = new PackedScene();
            if (packed.Pack(entry) != Error.Ok) throw new InvalidDataException($"Cannot pack voyage pipeline sample {entry.Name}.");
            _catalog.AddResource(entry.Name, packed);
        }
        finally { entry.Free(); }
    }

    private static GeometryInstance3D Batch(Mesh mesh, MultiMesh source, Material material)
    {
        var batch = new MultiMesh
        {
            Mesh = mesh, TransformFormat = source.TransformFormat,
            UseColors = source.UseColors, UseCustomData = source.UseCustomData, InstanceCount = 1
        };
        batch.Buffer = BatchBuffer(source, material);
        return new MultiMeshInstance3D { Multimesh = batch };
    }

    private static float[] BatchBuffer(MultiMesh source, Material material)
    {
        bool spatial = source.TransformFormat == MultiMesh.TransformFormatEnum.Transform3D;
        int transform = spatial ? Transform3DFloats : Transform2DFloats;
        int customStart = transform + (source.UseColors ? ColorFloats : 0);
        var buffer = new float[customStart + (source.UseCustomData ? ColorFloats : 0)];
        // The headless renderer persists whole buffers, while individual setters are no-ops.
        buffer[0] = buffer[5] = 1f;
        if (spatial) buffer[10] = 1f;
        if (source.UseColors) Array.Fill(buffer, 1f, transform, ColorFloats);
        if (source.UseCustomData)
        {
            var sourceBuffer = source.Buffer;
            if (sourceBuffer.Length >= buffer.Length) Array.Copy(sourceBuffer, customStart, buffer, customStart, ColorFloats);
            if (material is ShaderMaterial shader && shader.Shader.ResourcePath.EndsWith("/bridge_ribbon.gdshader", StringComparison.Ordinal))
                buffer[customStart + 2] = 0.35f;
        }
        return buffer;
    }

    private static Node3D Skinned(MeshInstance3D instance)
    {
        var skeleton = new Skeleton3D();
        skeleton.AddBone("Sample");
        var skin = new Skin();
        skin.AddBind(0, Transform3D.Identity);
        instance.Skeleton = "..";
        instance.Skin = skin;
        skeleton.AddChild(instance);
        instance.Owner = skeleton;
        return skeleton;
    }

    private static void Configure(GeometryInstance3D sample, VoyagePipelineSources.Source source, Material material)
    {
        sample.CastShadow = source.CastShadow;
        sample.GIMode = source.GI;
        if (source.Transparent) sample.Transparency = 0.5f;
        if (source.Fade)
        {
            sample.VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Self;
            sample.VisibilityRangeEnd = 16f;
            sample.VisibilityRangeEndMargin = 2f;
        }
        if (material is ShaderMaterial shader && shader.Shader.ResourcePath.EndsWith("/dither.gdshader", StringComparison.Ordinal))
            sample.SetInstanceShaderParameter(DitherProgress, 0.5f);
    }

    private void Save()
    {
        using var packed = new PackedScene();
        if (packed.Pack(_catalog) != Error.Ok) throw new InvalidDataException("Cannot pack the voyage pipeline catalog.");
        var error = ResourceSaver.Save(packed, Destination, ResourceSaver.SaverFlags.Compress);
        if (error != Error.Ok) throw new IOException($"Cannot save {Destination}: {error}.");
        var bytes = new FileInfo(ProjectSettings.GlobalizePath(Destination)).Length;
        if (bytes > MaximumBytes) throw new InvalidDataException($"The voyage pipeline catalog occupies {bytes} bytes.");
        var reloaded = ResourceLoader.Load<PackedScene>(Destination, cacheMode: ResourceLoader.CacheMode.Ignore)
            ?? throw new InvalidDataException($"Cannot reload {Destination}.");
        var contents = reloaded.Instantiate<ResourcePreloader>();
        try { Check(contents); }
        finally { contents.Free(); }
        GD.Print($"Voyage pipeline catalog: {_keys.Count} samples, {bytes} bytes.");
    }

    private void Check(ResourcePreloader contents)
    {
        var names = contents.GetResourceList();
        int captures = 0;
        foreach (var name in names)
        {
            var entry = ((PackedScene)contents.GetResource(name)).Instantiate<Node3D>();
            try
            {
                CheckSample(entry);
                if (entry.HasMeta(Capture)) captures++;
            }
            finally { entry.Free(); }
        }
        if (names.Length != _keys.Count || captures != _keys.Count(key => key.Capture))
            throw new InvalidDataException("Reloaded voyage pipeline catalog has different samples.");
        CheckDependencies();
        foreach (var group in names.GroupBy(name => name.ToString().Split('_')[1]))
            GD.Print($"  {group.Key}: {group.Count()} samples");
    }

    private static void CheckDependencies()
    {
        var dependencies = ResourceLoader.GetDependencies(Destination);
        foreach (var dependency in dependencies)
            if (!dependency.EndsWith(".gdshader", StringComparison.Ordinal))
                throw new InvalidDataException($"Unexpected voyage pipeline dependency {dependency}.");
        foreach (var shader in RequiredShaders)
            if (!dependencies.Any(dependency => dependency.EndsWith(shader, StringComparison.Ordinal)))
                throw new InvalidDataException($"The voyage pipeline catalog is missing {shader}.");
    }

    private void AddReference(string path)
    {
        var current = _keys.ToHashSet();
        var prior = new HashSet<SampleKey>();
        var reference = ResourceLoader.Load<PackedScene>(path)
            ?? throw new FileNotFoundException($"Missing voyage pipeline reference catalog {path}.", path);
        var catalog = reference.Instantiate<ResourcePreloader>();
        try
        {
            foreach (var name in catalog.GetResourceList())
            {
                var entry = ((PackedScene)catalog.GetResource(name)).Instantiate<Node3D>();
                try { ReadReference(entry, prior); }
                finally { entry.Free(); }
            }
        }
        finally { catalog.Free(); }
        ReportCoverage("Reference", prior);
        GD.Print($"Coverage difference: sources only {current.Except(prior).Count()}, reference only {prior.Except(current).Count()}.");
        ReportCoverage("Combined", _keys);
    }

    private void ReadReference(Node3D entry, HashSet<SampleKey> prior)
    {
        var sample = CheckSample(entry);
        var batch = (sample.Draw as MultiMeshInstance3D)?.Multimesh;
        var source = new VoyagePipelineSources.Source(entry.Name.ToString().Split('_')[1], sample.Draw, batch,
            entry is Skeleton3D, entry.HasMeta(Capture));
        var material = sample.Mesh.SurfaceGetMaterial(0);
        var key = Describe(source, sample.Mesh, 0, material);
        if (!prior.Add(key)) throw new InvalidDataException($"Duplicate sample {entry.Name} in reference catalog.");
        Add(source, sample.Mesh, 0, material);
    }

    private static void ReportCoverage(string name, HashSet<SampleKey> keys)
    {
        string signatures = string.Join('\n', keys.Select(key => key.ToString()).Order(StringComparer.Ordinal));
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(signatures)));
        GD.Print($"{name} voyage pipeline coverage: {keys.Count} signatures, SHA-256 {hash}.");
    }

    private static (GeometryInstance3D Draw, ArrayMesh Mesh) CheckSample(Node child)
    {
        var draw = child is Skeleton3D skeleton ? skeleton.GetChild(0) : child;
        if (child is Skeleton3D pose &&
            (pose.GetBoneCount() != 1 || draw is not MeshInstance3D { Skin: { } }))
            throw new InvalidDataException($"Invalid skeleton in voyage pipeline entry {child.Name}.");
        var mesh = draw switch
        {
            MeshInstance3D instance when instance is { Visible: true } => instance.Mesh,
            MultiMeshInstance3D batch when batch is { Visible: true, Multimesh: { InstanceCount: 1, Buffer.Length: > 0 } }
                => batch.Multimesh.Mesh,
            _ => throw new InvalidDataException($"Invalid voyage pipeline entry {child.Name}.")
        };
        if (mesh is not ArrayMesh array || array.GetSurfaceCount() != 1 || array.SurfaceGetArrayLen(0) != 3)
            throw new InvalidDataException($"{child.Name} must contain one representative triangle.");
        var bounds = mesh.GetAabb();
        if (!bounds.HasSurface() || bounds.Position.Abs().Max(bounds.End.Abs()).LengthSquared() > 3f)
            throw new InvalidDataException($"{child.Name} has invalid preparation bounds.");
        return ((GeometryInstance3D)draw, array);
    }
}
#endif
