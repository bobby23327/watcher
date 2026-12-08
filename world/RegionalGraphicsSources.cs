using Godot;
using System;
using System.Collections.Generic;

internal sealed class RegionalGraphicsSources
{
    internal readonly record struct MeshSource(GeometryInstance3D Instance, Transform3D Pose, Aabb Bounds, int SurfaceCount,
        Skeleton3D Rig, Transform3D RigPose)
    {
        internal int PassesPerSurface => Instance.MaterialOverlay == null ? 1 : 2;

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
            return new MultiMeshInstance3D { Multimesh = mesh };
        }
    }

    internal readonly record struct Volume(VoxelGIData Data, Transform3D Pose, uint Layers)
    {
        internal Aabb Bounds => Pose * Data.GetBounds();
    }

    internal List<MeshSource> Meshes { get; } = [];
    internal List<Volume> Volumes { get; } = [];
    internal HashSet<OmniLight3D.ShadowMode> OmniShadows { get; } = [];
    internal bool SpotShadows { get; private set; }
    internal bool IsEmpty => Meshes.Count == 0 && Volumes.Count == 0;

    internal static RegionalGraphicsSources Read(Node3D source)
    {
        var result = new RegionalGraphicsSources();
        var pose = source.IsInsideTree() ? source.GlobalTransform : source.Transform;
        result.ReadNode(source, pose, source);
        return result;
    }

    private void ReadNode(Node node, Transform3D pose, Node3D root)
    {
        switch (node)
        {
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
            if (child is Viewport or Node3D { Visible: false }) continue;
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
