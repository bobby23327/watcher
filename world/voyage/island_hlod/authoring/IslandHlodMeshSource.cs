#if TOOLS
using Godot;
using Array = Godot.Collections.Array;
using System;
using System.Collections.Generic;
using System.IO;

internal readonly record struct IslandHlodSurface(
    string Name, IslandHlodPart Part, Transform3D Transform, Array Arrays, Material Material);

internal static class IslandHlodMeshSource
{
    private const uint HiddenRenderLayers = 0;
    private static readonly HashSet<StringName> NonExterior = ["CompassBearings", "Glazing", "OpticalGlass", "Reservoir",
        "LampFilament", "Corona", "CrownCorona", "Fog", "DeckUnderside", "HandropesAndHangers"];

    internal static IEnumerable<IslandHlodSurface> Read(IslandHlodSelection selection)
    {
        var source = selection.Node;
        int count = 0;
        foreach (var surface in ReadBranch(source, ParentTransform(source), selection.Part))
        {
            count++;
            yield return surface;
        }
        if (count == 0)
            throw new InvalidDataException($"{selection.Scene.SceneFilePath}:{selection.Path} has no visible source mesh.");
    }

    internal static Transform3D IslandTransform(Node3D node) => ParentTransform(node) * node.Transform;

    private static IEnumerable<IslandHlodSurface> ReadBranch(Node node, Transform3D transform, IslandHlodPart part)
    {
        if (NonExterior.Contains(node.Name)) yield break;
        if (node is Node3D spatial)
        {
            if (!spatial.Visible) yield break;
            transform *= spatial.Transform;
        }
        if (node is MeshInstance3D { Mesh: { } mesh } item)
        {
            // Bake the complete surveyed rock before spatial batching so simplification never splits its shell.
            if (WindowRockSections.IsRenderSection(item)) yield break;
            if (Renders(item) || WindowRockSections.For(item) != null)
                foreach (var surface in ReadMesh(mesh, item, transform, part)) yield return surface;
        }
        if (node is MultiMeshInstance3D { Multimesh: { Mesh: { } } many } copies && Renders(copies))
            foreach (var surface in ReadMultiMesh(many, copies, transform, part)) yield return surface;
        foreach (var child in node.GetChildren())
            foreach (var surface in ReadBranch(child, transform, part)) yield return surface;
    }

    private static bool Renders(GeometryInstance3D node) =>
        node.Layers != HiddenRenderLayers && node.CastShadow != GeometryInstance3D.ShadowCastingSetting.ShadowsOnly;

    private static IEnumerable<IslandHlodSurface> ReadMultiMesh(MultiMesh copies, MultiMeshInstance3D node,
        Transform3D transform, IslandHlodPart part)
    {
        int count = copies.VisibleInstanceCount < 0 ? copies.InstanceCount : copies.VisibleInstanceCount;
        for (int index = 0; index < count; index++)
        {
            var pose = transform * copies.GetInstanceTransform(index);
            foreach (var surface in ReadMesh(copies.Mesh, node, pose, part)) yield return surface;
        }
    }

    private static IEnumerable<IslandHlodSurface> ReadMesh(Mesh mesh, GeometryInstance3D node, Transform3D transform,
        IslandHlodPart part)
    {
        if (!transform.IsFinite() || Mathf.IsZeroApprox(transform.Basis.Determinant()))
            throw new InvalidDataException($"Invalid exterior transform on {node.Name}.");
        for (int index = 0; index < mesh.GetSurfaceCount(); index++)
        {
            var material = node is MeshInstance3D instance ? instance.GetActiveMaterial(index)
                : node.MaterialOverride ?? mesh.SurfaceGetMaterial(index);
            var arrays = mesh.SurfaceGetArrays(index);
            yield return new IslandHlodSurface($"{node.Name}/{index}", part, transform, arrays, material);
        }
    }

    private static Transform3D ParentTransform(Node node) =>
        node.GetParent() is Node3D parent ? ParentTransform(parent) * parent.Transform : Transform3D.Identity;
}
#endif
