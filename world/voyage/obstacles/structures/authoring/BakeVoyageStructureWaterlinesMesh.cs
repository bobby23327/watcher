using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using static VoyageStructureWaterline;

internal readonly record struct VoyageStructureWaterlineSectionEdge(Vector2 A, Vector2 B, Vector2 Normal);

internal static class BakeVoyageStructureWaterlinesMesh
{
    internal static List<VoyageStructureWaterlineSectionEdge>[] Cut(VoyageObstacle obstacle)
    {
        var cuts = new List<VoyageStructureWaterlineSectionEdge>[LayerCount];
        for (int i = 0; i < LayerCount; i++) cuts[i] = [];
        Node3D model = VoyageStructureKit.CreateVisual(obstacle, proxy: false);
        try { ReadNode(model, Transform3D.Identity, cuts); }
        finally { model.Free(); }
        return cuts;
    }

    private static void ReadNode(Node node, Transform3D parent, List<VoyageStructureWaterlineSectionEdge>[] cuts)
    {
        Transform3D pose = parent;
        if (node is Node3D spatial)
        {
            if (!spatial.Visible) return;
            pose *= spatial.Transform;
        }
        if (node is MeshInstance3D instance)
        {
            Mesh mesh = instance.Mesh ?? throw new InvalidDataException($"Missing mesh on {instance.Name}.");
            Vector3[] vertices = mesh.GetFaces();
            if (vertices.Length % 3 != 0) throw new InvalidDataException($"Incomplete mesh face on {instance.Name}.");
            for (int i = 0; i < vertices.Length; i += 3)
                CutTriangle(pose * vertices[i], pose * vertices[i + 1], pose * vertices[i + 2], cuts);
        }
        foreach (Node child in node.GetChildren()) ReadNode(child, pose, cuts);
    }

    private static void CutTriangle(Vector3 a, Vector3 b, Vector3 c, List<VoyageStructureWaterlineSectionEdge>[] cuts)
    {
        if (!a.IsFinite() || !b.IsFinite() || !c.IsFinite())
            throw new InvalidDataException("Megastructure mesh contains a non-finite triangle.");
        float min = MathF.Min(a.Y, MathF.Min(b.Y, c.Y));
        float max = MathF.Max(a.Y, MathF.Max(b.Y, c.Y));
        int first = Math.Max(0, FirstPlane(min));
        int last = Math.Min(LayerCount - 1, FirstPlane(max) - 1);
        if (first > last) return;
        Vector3 normal = (c - a).Cross(b - a);
        for (int layer = first; layer <= last; layer++)
            AddSection(cuts[layer], a, b, c, normal, MinimumElevation + layer * ElevationStep);
    }

    private static int FirstPlane(float height) => (int)Math.Ceiling(((double)height - MinimumElevation) / ElevationStep);

    private static void AddSection(List<VoyageStructureWaterlineSectionEdge> cut, Vector3 a, Vector3 b, Vector3 c,
        Vector3 normal, float y)
    {
        bool highA = a.Y > y, highB = b.Y > y, highC = c.Y > y;
        if (highA == highB && highB == highC) return;
        Vector3 tip = highA == highB ? c : highB == highC ? a : b;
        Vector3 left = highA == highB ? a : highB == highC ? b : c;
        Vector3 right = highA == highB ? b : highB == highC ? c : a;
        Vector2 start = Intersect(tip, left, y), end = Intersect(tip, right, y);
        if (start != end) cut.Add(new(start, end, new Vector2(normal.X, normal.Z)));
    }

    private static Vector2 Intersect(Vector3 a, Vector3 b, float y)
    {
        if (a.Y > b.Y) (a, b) = (b, a);
        Vector3 crossing = a.Lerp(b, (y - a.Y) / (b.Y - a.Y));
        return new(crossing.X, crossing.Z);
    }
}
