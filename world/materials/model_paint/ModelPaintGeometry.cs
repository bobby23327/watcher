using Godot;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

internal sealed class ModelPaintGeometry
{
    internal readonly record struct Use(Material Source, bool SkinUv, Mesh EmptyMesh = null, int Slot = -1);
    private readonly List<Use> _bound = new();
    internal GeometryInstance3D Geometry { get; }
    internal LinkedListNode<ModelPaintGeometry> PendingBinding { get; }
    internal bool InScope { get; set; }

    internal ModelPaintGeometry(GeometryInstance3D geometry)
    {
        Geometry = geometry;
        PendingBinding = new(this);
    }

    internal void Refresh(ModelPaintMaterials materials, List<Use> next)
    {
        try
        {
            Mesh mesh = Geometry is MeshInstance3D single ? single.Mesh : ((MultiMeshInstance3D)Geometry).Multimesh?.Mesh;
            if (mesh != null) ReadSurfaces(mesh, next, materials.Default);
            if (CollectionsMarshal.AsSpan(next).SequenceEqual(CollectionsMarshal.AsSpan(_bound))) return;
            // Acquire before releasing: a slot reorder must not restore and rebuild the shared shader.
            foreach (var usage in next) materials.Retain(usage);
            Clear(materials);
            _bound.AddRange(next);
        }
        finally
        {
            next.Clear();
        }
    }

    private void ReadSurfaces(Mesh mesh, List<Use> result, Material fallback)
    {
        var instance = Geometry as MeshInstance3D;
        var materialOverride = Geometry.MaterialOverride;
        int count = mesh.GetSurfaceCount();
        for (int i = 0; i < count; i++)
        {
            var source = materialOverride ?? instance?.GetSurfaceOverrideMaterial(i) ?? mesh.SurfaceGetMaterial(i);
            bool skinUv = HasSkinUv(mesh, i, instance);
            if (source == null) result.Add(new(fallback, skinUv, mesh, i));
            else AddPasses(source, skinUv, result);
        }
        if (Geometry.MaterialOverlay is { } overlay)
            AddPasses(overlay, count > 0 && HasSkinUv(mesh, 0, instance), result);
    }

    private static void AddPasses(Material material, bool skinUv, List<Use> result)
    {
        for (; material != null; material = material.NextPass)
            if (material is BaseMaterial3D or ShaderMaterial) result.Add(new(material, skinUv));
    }

    private static bool HasSkinUv(Mesh mesh, int slot, MeshInstance3D instance)
    {
        const Mesh.ArrayFormat mask = Mesh.ArrayFormat.FormatBones | Mesh.ArrayFormat.FormatTexUV;
        return instance != null && mesh is ArrayMesh arrays && (arrays.SurfaceGetFormat(slot) & mask) == mask;
    }

    internal void RetainBoundPrograms(ModelPaintMaterials materials, ModelPaintPrograms.Retention retention)
    {
        foreach (var usage in _bound) materials.RetainBoundProgram(usage.Source, retention);
    }

    internal void Clear(ModelPaintMaterials materials, ModelPaintMaterials.ReleaseMode mode = ModelPaintMaterials.ReleaseMode.Restore)
    {
        foreach (var usage in _bound) materials.Release(usage, mode);
        _bound.Clear();
    }
}
