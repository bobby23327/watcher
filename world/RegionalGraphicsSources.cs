using Godot;
using System;
using System.Collections.Generic;
using System.IO;

internal sealed class RegionalGraphicsSources
{
    internal const string RunoffShader = "res://world/weather/rain_surfaces/runoff_curtain.gdshader";
    private static readonly StringName SectorMesh = MeshInstance3D.PropertyName.Mesh;
    private static readonly StringName SectorShadows = GeometryInstance3D.PropertyName.CastShadow;
    private const Mesh.ArrayFormat RunoffLayout = Mesh.ArrayFormat.FormatVertex | Mesh.ArrayFormat.FormatNormal |
        Mesh.ArrayFormat.FormatTangent | Mesh.ArrayFormat.FormatColor | Mesh.ArrayFormat.FormatTexUV |
        Mesh.ArrayFormat.FormatTexUV2 | Mesh.ArrayFormat.FormatIndex;

    internal readonly record struct SurfaceSample(VoyagePipelineMesh.Layout Layout, VoyagePipelineMesh.Layout? Shadow,
        Material Material, GeometryInstance3D.ShadowCastingSetting CastShadow,
        GeometryInstance3D.GIModeEnum GI = GeometryInstance3D.GIModeEnum.Static, bool Reflection = false)
    {
        internal MeshInstance3D CreateProbe()
        {
            var mesh = VoyagePipelineMesh.Create(Layout);
            if (Shadow is { } shadow) mesh.ShadowMesh = VoyagePipelineMesh.Create(shadow);
            return new MeshInstance3D { MaterialOverride = Material, Mesh = mesh, CastShadow = CastShadow, GIMode = GI };
        }
    }

    internal readonly record struct MeshSource(GeometryInstance3D Instance, Transform3D Pose, Aabb Bounds, int SurfaceCount,
        Skeleton3D Rig, Transform3D RigPose)
    {
        internal int CountPasses(int surface)
        {
            var active = Instance is MeshInstance3D mesh ? mesh.GetActiveMaterial(surface) :
                Instance.MaterialOverride ?? ((MultiMeshInstance3D)Instance).Multimesh.Mesh.SurfaceGetMaterial(surface);
            return Math.Max(1, CountPasses(active)) + CountPasses(Instance.MaterialOverlay);
        }

        private static int CountPasses(Material material)
        {
            int count = 0;
            for (var pass = material; pass != null; pass = pass.NextPass) count++;
            return count;
        }

        internal Node3D CreateProbe(int start, int count)
        {
            bool full = start == 0 && count == SurfaceCount;
            var copy = Instance is MeshInstance3D mesh ? CopyMesh(mesh, start, count, full) :
                CopyMultiMesh((MultiMeshInstance3D)Instance, start, count, full);
            copy.Transform = Pose;
            copy.Layers = Instance.Layers;
            copy.MaterialOverride = Instance.MaterialOverride;
            copy.MaterialOverlay = Instance.MaterialOverlay;
            copy.CastShadow = Instance.CastShadow;
            copy.GIMode = Instance.GIMode;
            copy.Transparency = Instance.Transparency;
            copy.CustomAabb = Instance.CustomAabb;
            return Rig != null ? BindSkin((MeshInstance3D)copy) : copy;
        }

        private Skeleton3D BindSkin(MeshInstance3D copy)
        {
            var source = (MeshInstance3D)Instance;
            var skeleton = new Skeleton3D { Transform = RigPose };
            int count = Rig.GetBoneCount();
            for (int i = 0; i < count; i++) skeleton.AddBone(Rig.GetBoneName(i));
            for (int i = 0; i < count; i++)
            {
                skeleton.SetBoneParent(i, Rig.GetBoneParent(i));
                skeleton.SetBoneRest(i, Rig.GetBoneRest(i));
                skeleton.SetBonePose(i, Rig.GetBonePose(i));
                skeleton.SetBoneEnabled(i, Rig.IsBoneEnabled(i));
            }
            copy.Transform = RigPose.AffineInverse() * Pose;
            copy.Skeleton = "..";
            copy.Skin = source.Skin;
            CopyInstanceUniforms(source, copy);
            skeleton.AddChild(copy);
            return skeleton;
        }

        private static void CopyInstanceUniforms(MeshInstance3D source, MeshInstance3D copy)
        {
            const string prefix = "instance_shader_parameters/";
            using var properties = (Godot.Collections.Array)source.GetPropertyList();
            foreach (var property in properties)
            {
                using var info = property.AsGodotDictionary();
                var name = info["name"].AsStringName();
                if (name.ToString().StartsWith(prefix, StringComparison.Ordinal))
                    copy.Set(name, source.Get(name));
            }
        }

        private static GeometryInstance3D CopyMesh(MeshInstance3D source, int start, int count, bool full)
        {
            var mesh = full ? source.Mesh : VoyagePipelineMesh.CreateProbeSlice(source.Mesh, start, count);
            var copy = new MeshInstance3D { Mesh = mesh };
            int overrides = source.GetSurfaceOverrideMaterialCount();
            for (int i = 0; i < count && start + i < overrides; i++)
                if (source.GetSurfaceOverrideMaterial(start + i) is { } material)
                    copy.SetSurfaceOverrideMaterial(i, material);
            return copy;
        }

        private static GeometryInstance3D CopyMultiMesh(MultiMeshInstance3D source, int start, int count, bool full)
        {
            var original = source.Multimesh;
            if (full) return new MultiMeshInstance3D { Multimesh = original };
            var mesh = new MultiMesh
            {
                TransformFormat = original.TransformFormat, UseColors = original.UseColors, UseCustomData = original.UseCustomData,
                Mesh = VoyagePipelineMesh.CreateProbeSlice(original.Mesh, start, count), InstanceCount = 1
            };
            var center = source.GetAabb().GetCenter();
            if (mesh.TransformFormat == MultiMesh.TransformFormatEnum.Transform3D)
                mesh.SetInstanceTransform(0, new(Basis.Identity, center));
            else mesh.SetInstanceTransform2D(0, new(0f, new Vector2(center.X, center.Y)));
            if (mesh.UseColors) mesh.SetInstanceColor(0, Colors.White);
            if (mesh.UseCustomData && original.InstanceCount > 0)
                mesh.SetInstanceCustomData(0, original.GetInstanceCustomData(0));
            return new MultiMeshInstance3D { Multimesh = mesh };
        }
    }

    internal readonly record struct Volume(VoxelGIData Data, Transform3D Pose, uint Layers)
    {
        internal Aabb Bounds => Pose * Data.GetBounds();
    }

    internal List<MeshSource> Meshes { get; } = [];
    internal List<Volume> Volumes { get; } = [];
    internal List<SurfaceSample> Samples { get; } = [];
    internal HashSet<OmniLight3D.ShadowMode> OmniShadows { get; } = [];
    internal bool SpotShadows { get; private set; }
    internal bool IsEmpty => Meshes.Count == 0 && Volumes.Count == 0 && Samples.Count == 0;

    internal static RegionalGraphicsSources Read(Node3D source)
    {
        var result = new RegionalGraphicsSources();
        var pose = source.IsInsideTree() ? source.GlobalTransform : source.Transform;
        result.ReadNode(source, pose, source);
        return result;
    }

    internal static RegionalGraphicsSources ReadStructure(PackedScene scene)
    {
        var result = new RegionalGraphicsSources();
        using var state = scene.GetState();
        var capture = VoyageStructureReflection.CreateCaptureMaterial();
        var seen = new HashSet<SurfaceSample>();
        for (int node = 1; node < state.GetNodeCount(); node++)
            result.AddSector(state, node, capture, seen);
        if (result.Samples.Count == 0) throw new InvalidDataException($"No renderable sectors in {scene.ResourcePath}.");
        return result;
    }

    private void AddSector(SceneState state, int node, Material capture, HashSet<SurfaceSample> seen)
    {
        Mesh mesh = null;
        var shadows = GeometryInstance3D.ShadowCastingSetting.On;
        for (int property = 0; property < state.GetNodePropertyCount(node); property++)
        {
            var name = state.GetNodePropertyName(node, property);
            if (name == SectorMesh) mesh = state.GetNodePropertyValue(node, property).AsGodotObject() as Mesh;
            else if (name == SectorShadows) shadows = (GeometryInstance3D.ShadowCastingSetting)
                state.GetNodePropertyValue(node, property).AsInt32();
        }
        if (mesh == null) throw new InvalidDataException($"Sector {state.GetNodeName(node)} needs a baked mesh.");
        for (int surface = 0; surface < mesh.GetSurfaceCount(); surface++)
        {
            var layout = VoyagePipelineMesh.ReadLayout(mesh, surface);
            var shadow = (mesh as ArrayMesh)?.ShadowMesh;
            var shadowLayout = shadow == null ? (VoyagePipelineMesh.Layout?)null : VoyagePipelineMesh.ReadLayout(shadow, surface);
            var material = mesh.SurfaceGetMaterial(surface) ??
                throw new InvalidDataException($"Sector {state.GetNodeName(node)} needs a surface material.");
            AddSample(new(layout, shadowLayout, material, shadows), seen);
            AddSample(new(layout, shadowLayout, capture, GeometryInstance3D.ShadowCastingSetting.Off,
                GeometryInstance3D.GIModeEnum.Disabled, Reflection: true), seen);
        }
    }

    private void AddSample(SurfaceSample sample, HashSet<SurfaceSample> seen)
    {
        if (seen.Add(sample)) Samples.Add(sample);
    }

    internal static SurfaceSample RunoffSample()
    {
        // The actual stream mesh is generated when RunoffCurtain receives its weather owner.
        var shader = GD.Load<Shader>(RunoffShader) ?? throw new FileNotFoundException($"Missing {RunoffShader}.", RunoffShader);
        var material = new ShaderMaterial { Shader = shader };
        material.SetShaderParameter("runoff_volume", 1f);
        return new(new(Mesh.PrimitiveType.Triangles, RunoffLayout), null, material,
            GeometryInstance3D.ShadowCastingSetting.Off, GeometryInstance3D.GIModeEnum.Disabled);
    }

    private void ReadNode(Node node, Transform3D pose, Node3D root)
    {
        switch (node)
        {
            case RunoffCurtain:
                if (Samples.Count == 0) Samples.Add(RunoffSample());
                break;
            case MeshInstance3D { Mesh: { } mesh } visual: AddMesh(visual, mesh, pose, root); break;
            case MultiMeshInstance3D { Multimesh: { Mesh: { } mesh } } batch: AddMesh(batch, mesh, pose, root); break;
            case VoxelGI { Data: { } data } volume when data.GetBounds().HasVolume():
                Volumes.Add(new(data, pose, volume.Layers));
                break;
            case OmniLight3D { ShadowEnabled: true } omni: OmniShadows.Add(omni.OmniShadowMode); break;
            case SpotLight3D { ShadowEnabled: true }: SpotShadows = true; break;
        }

        int count = node.GetChildCount();
        for (int i = 0; i < count; i++)
        {
            var child = node.GetChild(i);
            if (child is Viewport || child is Node3D { Visible: false } and not RunoffCurtain) continue;
            ReadNode(child, ChildPose(node, child, pose), root);
        }
    }

    private static Transform3D ChildPose(Node parent, Node node, Transform3D pose)
    {
        if (node is not Node3D spatial) return Transform3D.Identity;
        return parent is Node3D && !spatial.TopLevel ? pose * spatial.Transform : spatial.Transform;
    }

    private void AddMesh(GeometryInstance3D instance, Mesh mesh, Transform3D pose, Node3D root)
    {
        int surfaces = mesh.GetSurfaceCount();
        if (surfaces == 0 || instance.Layers == 0) return;
        var bounds = instance.CustomAabb != default ? instance.CustomAabb : instance.GetAabb();
        Skeleton3D rig = null;
        if (instance is MeshInstance3D { Skin: { } } skinned)
            rig = skinned.GetNodeOrNull<Skeleton3D>(skinned.Skeleton)
                ?? throw new InvalidOperationException($"Skinned warmup mesh {skinned.Name} has no skeleton at {skinned.Skeleton}.");
        var rigPose = rig == null ? Transform3D.Identity : SourcePose(rig, root);
        Meshes.Add(new(instance, pose, pose * bounds, surfaces, rig, rigPose));
    }

    private static Transform3D SourcePose(Node3D node, Node3D root)
    {
        if (node.IsInsideTree()) return node.GlobalTransform;
        var pose = node.Transform;
        while (node != root && !node.TopLevel && node.GetParent() is Node3D parent)
        {
            pose = parent.Transform * pose;
            node = parent;
        }
        return pose;
    }
}
