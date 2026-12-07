using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

internal enum HabitatHost { Rock, Shore, Concrete, Contact, Walkway }

internal sealed class HabitatGeometry
{
    public readonly List<(HabitatHost Host, DetailFace Face)> Faces = [];
    public readonly List<DetailFace> Barriers = [];
    internal readonly bool StationRegions;

    public HabitatGeometry(HabitatBakePlan plan, Node3D root)
    {
        StationRegions = root is WatchStation;
        ReadHosts(root, plan.Rock, HabitatHost.Rock);
        ReadHosts(root, plan.Shore, HabitatHost.Shore);
        ReadHosts(root, plan.Concrete, HabitatHost.Concrete);
        ReadHosts(root, plan.Contact, HabitatHost.Contact);
        ReadHosts(root, plan.Walkways, HabitatHost.Walkway);
        foreach (Node3D mesh in root.FindChildren("*", "MeshInstance3D", true, false))
            if (UnderBarrier(mesh, root)) Barriers.AddRange(Triangles((MeshInstance3D)mesh, root));
    }

    private static bool UnderBarrier(Node node, Node root)
    {
        for (; node != root; node = node.GetParent())
            if (node.IsInGroup(WaveBarrierGeometry.BarrierGroup)) return true;
        return false;
    }

    private void ReadHosts(Node3D root, NodePath[] paths, HabitatHost host)
    {
        foreach (var path in paths)
        {
            var branch = root.GetNodeOrNull<Node3D>(path)
                ?? throw new InvalidOperationException($"Missing habitat host {path} in {root.SceneFilePath}.");
            var meshes = branch is MeshInstance3D single ? new[] { single } :
                branch.FindChildren("*", "MeshInstance3D", true, false).Cast<MeshInstance3D>().ToArray();
            if (meshes.Length == 0) throw new InvalidOperationException($"No habitat surface at {path}.");
            foreach (var mesh in meshes)
            {
                if (WindowRockSections.IsRenderSection(mesh)) continue;
                foreach (var face in Triangles(mesh, root)) Faces.Add((host, face));
            }
        }
    }

    private static IEnumerable<DetailFace> Triangles(MeshInstance3D node, Node3D root)
    {
        var mesh = WindowShelf.SurveyGeometry(node);
        var pose = Transform3D.Identity;
        for (Node p = node; p != root; p = p.GetParent())
            if (p is Node3D spatial) pose = spatial.Transform * pose;
        var vertices = mesh.GetFaces();
        for (int i = 0; i < vertices.Length; i += 3)
            yield return new(pose * vertices[i], pose * vertices[i + 1], pose * vertices[i + 2]);
    }
}
