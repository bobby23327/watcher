#if TOOLS
using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

public partial class BakeVoyagePipelineCatalog : AsyncSceneTest
{
    private const string Destination = "res://world/voyage/pipeline_preparation/voyage_surfaces.scn";
    private const string ReferenceOption = "--catalog-reference=";
    private const int MaximumSamples = 96;
    private const int MaximumBytes = 96 * 1024;
    private const int Transform2DFloats = 8, Transform3DFloats = 12, ColorFloats = 4;
    private static readonly StringName DitherProgress = "hlod_progress";
    private readonly VoyagePipelineMaterials _materials = new();
    private readonly HashSet<SampleKey> _keys = [];
    private readonly ResourcePreloader _catalog = new() { Name = "VoyageSurfaces" };

    private readonly record struct SampleKey(string Material, VoyagePipelineMesh.Layout Layout,
        VoyagePipelineMesh.Layout? Shadow, bool Skinned, bool Fade, bool Transparent,
        MultiMesh.TransformFormatEnum? Batch, bool Colors, bool CustomData,
        GeometryInstance3D.ShadowCastingSetting CastShadow, GeometryInstance3D.GIModeEnum GI,
        VoyagePipelineSources.Attachment Target);

    protected override Task RunTest()
    {
        try
        {
            VoyagePipelineSources.ReadSamples(Add);
            var surveyed = _keys.Select(key => key.Material).ToHashSet(StringComparer.Ordinal);
            if (!surveyed.IsSupersetOf(VoyagePipelineMaterials.RequiredShaders))
                throw new InvalidDataException($"Missing voyage samples: {string.Join(", ", VoyagePipelineMaterials.RequiredShaders.Except(surveyed))}.");
            var fog = VoyagePipelineSources.ReadSearchlight();
            fog.Name = VoyageSurfacePreparation.SearchlightSample;
            fog.Material = _materials.Seed(fog.Material);
            AddEntry(fog);
            ReportCoverage("Sources", _keys);
            string reference = OS.GetCmdlineUserArgs().SingleOrDefault(arg => arg.StartsWith(ReferenceOption, StringComparison.Ordinal));
            if (reference != null) CompareReference(reference[ReferenceOption.Length..]);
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
        var materialSeed = _materials.Seed(material);
        var sample = VoyagePipelineMesh.Create(key.Layout);
        if (key.Shadow is { } shadowFormat) sample.ShadowMesh = VoyagePipelineMesh.Create(shadowFormat);
        var instance = source.Batch != null ? Batch(sample, source.Batch) : new MeshInstance3D { Mesh = sample };
        Configure(instance, source, materialSeed);
        var entry = source.Skinned ? Skinned((MeshInstance3D)instance) : instance;
        entry.Name = SampleName(key, source.Scope);
        GD.Print($"{entry.Name}: {source.Location}/{source.Geometry.Name} surface {surface}, " +
            $"{key.Material}, layout 0x{(ulong)key.Layout.Format:X}, shadows {key.CastShadow}, batch {key.Batch?.ToString() ?? "none"}.");
        AddEntry(entry);
    }

    private string SampleName(SampleKey key, VoyagePipelineSources.SampleScope scope)
    {
        string label = Path.GetFileNameWithoutExtension(key.Material);
        if (key.Target == VoyagePipelineSources.Attachment.StructureReflection)
            return _catalog.HasResource(VoyageSurfacePreparation.ReflectionSample)
                ? $"{VoyageSurfacePreparation.ReflectionSample}_{_keys.Count:D2}" : VoyageSurfacePreparation.ReflectionSample;
        if (key.Material.StartsWith("Standard/", StringComparison.Ordinal)) label = "Standard";
        string prefix = scope switch
        {
            VoyagePipelineSources.SampleScope.Helm => VoyageSurfacePreparation.HelmSamplePrefix,
            VoyagePipelineSources.SampleScope.Legacy => VoyageSurfacePreparation.LegacySamplePrefix,
            _ => "Surface"
        };
        return $"{prefix}{_keys.Count:D2}_{label}";
    }

    private static SampleKey Describe(VoyagePipelineSources.Source source, Mesh mesh, int surface, Material material)
    {
        var shadow = (mesh as ArrayMesh)?.ShadowMesh;
        var shadowLayout = shadow != null ? VoyagePipelineMesh.ReadLayout(shadow, surface) : (VoyagePipelineMesh.Layout?)null;
        var batch = source.Batch;
        return new(VoyagePipelineMaterials.Signature(material), ReadLayout(mesh, surface), shadowLayout,
            source.Skinned, source.Fade, source.Transparent, batch?.TransformFormat, batch?.UseColors == true,
            batch?.UseCustomData == true, source.CastShadow, source.GI, source.Target);
    }

    private static VoyagePipelineMesh.Layout ReadLayout(Mesh mesh, int surface)
    {
        if (mesh is not PrimitiveMesh primitive) return VoyagePipelineMesh.ReadLayout(mesh, surface);
        // PrimitiveMesh builds its arrays without a RenderingDevice, unlike the headless mesh RID.
        using var arrays = primitive.GetMeshArrays();
        using var actual = new ArrayMesh();
        actual.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        return VoyagePipelineMesh.ReadLayout(actual, surface);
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

    private static GeometryInstance3D Batch(Mesh mesh, MultiMesh source)
    {
        var batch = new MultiMesh
        {
            Mesh = mesh, TransformFormat = source.TransformFormat,
            UseColors = source.UseColors, UseCustomData = source.UseCustomData, InstanceCount = 1
        };
        batch.Buffer = BatchBuffer(source);
        return new MultiMeshInstance3D { Multimesh = batch };
    }

    private static float[] BatchBuffer(MultiMesh source)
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
            else buffer[customStart] = 1f;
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
        // Register the material when this sample is instantiated by the opening batch.
        sample.MaterialOverride = material;
        sample.CastShadow = source.CastShadow;
        sample.GIMode = source.GI;
        if (source.Transparent) sample.Transparency = 0.5f;
        if (source.Fade)
        {
            sample.VisibilityRangeFadeMode = GeometryInstance3D.VisibilityRangeFadeModeEnum.Self;
            sample.VisibilityRangeEnd = 16f;
            sample.VisibilityRangeEndMargin = 2f;
        }
        if (material is ShaderMaterial { Shader.ResourcePath: VoyagePipelineMaterials.HlodDither })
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
        GD.Print($"Voyage pipeline catalog: {_keys.Count} surface samples and one helm fog sample, {bytes} bytes.");
    }

    private void Check(ResourcePreloader contents)
    {
        var names = contents.GetResourceList();
        var reloaded = new HashSet<SampleKey>();
        foreach (var name in names)
        {
            var entry = ((PackedScene)contents.GetResource(name)).Instantiate<Node3D>();
            try { CheckEntry(entry, reloaded); }
            finally { entry.Free(); }
        }
        if (!reloaded.SetEquals(_keys)) throw new InvalidDataException("Reloaded voyage pipeline catalog has different coverage.");
        ReportCoverage("Reloaded", reloaded);
        CheckDependencies();
        foreach (var group in reloaded.GroupBy(key => key.Material).OrderBy(group => group.Key, StringComparer.Ordinal))
            GD.Print($"  {group.Key}: {group.Count()} samples");
    }

    private static void CheckEntry(Node3D entry, HashSet<SampleKey> reloaded)
    {
        if (entry.Name == VoyageSurfacePreparation.SearchlightSample)
        {
            if (entry is not FogVolume { Material: ShaderMaterial { Shader.ResourcePath: VoyagePipelineMaterials.Searchlight } })
                throw new InvalidDataException("The reloaded helm fog sample requires the production searchlight shader.");
            return;
        }
        var sample = CheckSample(entry);
        if (sample.Mesh.SurfaceGetMaterial(0) != null || sample.Mesh.ShadowMesh?.SurfaceGetMaterial(0) != null)
            throw new InvalidDataException($"Voyage pipeline entry {entry.Name} binds material before instance registration.");
        var material = sample.Draw.MaterialOverride;
        if (!VoyagePipelineMaterials.Contains(material))
            throw new InvalidDataException($"Voyage pipeline entry {entry.Name} needs a render material.");
        var key = Describe(CatalogSource(sample.Draw, material), sample.Mesh, 0, material);
        if (material is ShaderMaterial shader) CheckReefFinish(key, shader);
        if (!reloaded.Add(key)) throw new InvalidDataException($"Duplicate reloaded voyage pipeline entry {entry.Name}.");
    }

    private void CheckDependencies()
    {
        var shaders = _keys.Select(key => key.Material).Where(path => path.StartsWith("res://", StringComparison.Ordinal))
            .Append(VoyagePipelineMaterials.Searchlight).Distinct(StringComparer.Ordinal).ToArray();
        var dependencies = ResourceLoader.GetDependencies(Destination);
        if (dependencies.Length != shaders.Length || shaders.Any(shader =>
            !dependencies.Any(dependency => dependency.EndsWith(shader, StringComparison.Ordinal))))
            throw new InvalidDataException($"Expected only the selected shader dependencies, found {string.Join(", ", dependencies)}.");
    }

    private static void CheckReefFinish(SampleKey key, ShaderMaterial material)
    {
        if (key.Material != VoyagePipelineMaterials.Reef) return;
        bool proxy = key.CastShadow == GeometryInstance3D.ShadowCastingSetting.Off;
        int reefType = (int)(VoyageObstacleKind.BreathingReef - VoyageObstacleKind.BasaltArch);
        if (material.GetShaderParameter("simplified").AsBool() != proxy ||
            material.GetShaderParameter("rock_type").AsInt32() != reefType)
            throw new InvalidDataException("The voyage pipeline sample must retain its production reef finish.");
    }

    private void CompareReference(string path)
    {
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
        ReportCoverage("Selected reference", prior);
        GD.Print($"Coverage difference: sources only {_keys.Except(prior).Count()}, reference only {prior.Except(_keys).Count()}.");
        if (prior.Count == 0 || !_keys.IsSupersetOf(prior))
            throw new InvalidDataException("The selected voyage sources do not cover all matching reference samples.");
    }

    private static void ReadReference(Node3D entry, HashSet<SampleKey> prior)
    {
        if (entry is FogVolume) return;
        var sample = CheckSample(entry);
        var legacyMaterial = sample.Draw.MaterialOverride ?? sample.Mesh.SurfaceGetMaterial(0);
        if (!VoyagePipelineMaterials.Contains(legacyMaterial)) return;
        var key = Describe(CatalogSource(sample.Draw, legacyMaterial), sample.Mesh, 0, legacyMaterial);
        if (!prior.Add(key)) throw new InvalidDataException($"Duplicate sample {entry.Name} in reference catalog.");
    }

    private static VoyagePipelineSources.Source CatalogSource(GeometryInstance3D draw, Material material)
    {
        var target = material is ShaderMaterial { Shader.ResourcePath: VoyageStructureReflection.CaptureShaderPath }
            ? VoyagePipelineSources.Attachment.StructureReflection : VoyagePipelineSources.Attachment.Player;
        return new(draw.SceneFilePath, draw, (draw as MultiMeshInstance3D)?.Multimesh, draw.GetParent() is Skeleton3D, target);
    }

    private static void ReportCoverage(string name, HashSet<SampleKey> keys)
    {
        string signatures = string.Join('\n', keys.Select(key => key.ToString()).Order(StringComparer.Ordinal));
        string hash = ShaderProgramBake.Hash(signatures);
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
