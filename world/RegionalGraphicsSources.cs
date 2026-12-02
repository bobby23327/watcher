using Godot;
using System.Collections.Generic;

internal sealed class RegionalGraphicsSources
{
    internal readonly record struct MeshSource(GeometryInstance3D Instance, Transform3D Pose, Aabb Bounds, int SurfaceCount)
    {
        internal GeometryInstance3D CreateProbe()
        {
            var copy = Instance is MeshInstance3D mesh ? CopyMesh(mesh) : new MultiMeshInstance3D
                { Multimesh = ((MultiMeshInstance3D)Instance).Multimesh };
            copy.Transform = Pose;
            copy.Layers = Instance.Layers;
            copy.MaterialOverride = Instance.MaterialOverride;
            copy.MaterialOverlay = Instance.MaterialOverlay;
            copy.CastShadow = Instance.CastShadow;
            copy.GIMode = Instance.GIMode;
            copy.Transparency = Instance.Transparency;
            copy.CustomAabb = Instance.CustomAabb;
            return copy;
        }

        private static GeometryInstance3D CopyMesh(MeshInstance3D source)
        {
            var copy = new MeshInstance3D { Mesh = source.Mesh };
            for (int i = 0; i < source.GetSurfaceOverrideMaterialCount(); i++)
                if (source.GetSurfaceOverrideMaterial(i) is { } material)
                    copy.SetSurfaceOverrideMaterial(i, material);
            return copy;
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
        result.ReadNode(source, pose);
        return result;
    }

    private void ReadNode(Node node, Transform3D pose)
    {
        switch (node)
        {
            case MeshInstance3D { Mesh: { } mesh } visual: AddMesh(visual, mesh, pose); break;
            case MultiMeshInstance3D { Multimesh: { Mesh: { } mesh } } batch: AddMesh(batch, mesh, pose); break;
            case VoxelGI { Data: { } data } volume when data.GetBounds().HasVolume():
                Volumes.Add(new(data, pose, volume.Layers));
                break;
            case OmniLight3D { ShadowEnabled: true } omni: OmniShadows.Add(omni.OmniShadowMode); break;
            case SpotLight3D { ShadowEnabled: true }: SpotShadows = true; break;
        }

        foreach (var child in node.GetChildren())
        {
            if (child is Viewport or Node3D { Visible: false }) continue;
            ReadNode(child, ChildPose(node, child, pose));
        }
    }

    private static Transform3D ChildPose(Node parent, Node node, Transform3D pose)
    {
        if (node is not Node3D spatial) return Transform3D.Identity;
        return parent is Node3D && !spatial.TopLevel ? pose * spatial.Transform : spatial.Transform;
    }

    private void AddMesh(GeometryInstance3D instance, Mesh mesh, Transform3D pose)
    {
        int surfaces = mesh.GetSurfaceCount();
        if (surfaces == 0 || instance.Layers == 0) return;
        var bounds = instance.CustomAabb != default ? instance.CustomAabb : instance.GetAabb();
        if (instance.MaterialOverlay != null) surfaces *= 2;
        Meshes.Add(new(instance, pose, pose * bounds, surfaces));
    }
}
