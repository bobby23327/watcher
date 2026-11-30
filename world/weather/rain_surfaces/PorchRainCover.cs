using Godot;
using System;
using System.Collections.Generic;

internal sealed class PorchRainCover : IDisposable
{
    private const float UpstreamMarginMeters = 0.1f;
    private readonly TriangleMesh _stationary;
    private readonly TriangleMesh _leaf;
    private readonly MeshInstance3D _leafModel;
    private readonly float _upstreamHeight;

    internal readonly record struct Query(TriangleMesh Stationary, TriangleMesh Leaf, float UpstreamHeight,
        bool LeafActive, Transform3D LeafFromPatch)
    {
        internal bool Blocks(Vector3 site, Vector3 upstream)
        {
            var end = site + upstream * ((UpstreamHeight - site.Y) / upstream.Y);
            if (Hits(Stationary, site, end)) return true;
            return LeafActive && Hits(Leaf, LeafFromPatch * site, LeafFromPatch * end);
        }

        private static bool Hits(TriangleMesh mesh, Vector3 from, Vector3 to)
        {
            using var hit = mesh.IntersectSegment(from, to);
            return hit.Count > 0;
        }
    }

    internal PorchRainCover(WindowTowerSite site, Transform3D patchFromWorld)
    {
        ArgumentNullException.ThrowIfNull(site.PorchDoor);
        var faces = new List<Vector3>();
        foreach (var shape in site.PorchRainCover)
            AppendFaces(faces, shape, patchFromWorld);
        _stationary = MakeMesh(faces.ToArray());
        foreach (var vertex in faces) _upstreamHeight = Mathf.Max(_upstreamHeight, vertex.Y);
        _upstreamHeight += UpstreamMarginMeters;
        _leafModel = PorchRainMaterials.RequireOnlyMesh(site.PorchDoor.GetNode("Plate"));
        _leaf = MakeMesh(_leafModel.Mesh.GetFaces());
    }

    private static void AppendFaces(List<Vector3> result, CollisionShape3D shape, Transform3D patchFromWorld)
    {
        if (shape is not { Shape: ConcavePolygonShape3D triangles, Disabled: false })
            throw new InvalidOperationException("WATCH porch cover requires active concave collision geometry.");
        var patchFromShape = patchFromWorld * shape.GlobalTransform;
        foreach (var vertex in triangles.GetFaces()) result.Add(patchFromShape * vertex);
    }

    private static TriangleMesh MakeMesh(Vector3[] faces)
    {
        var mesh = new TriangleMesh();
        if (mesh.CreateFromFaces(faces)) return mesh;
        mesh.Dispose();
        throw new InvalidOperationException("WATCH porch cover has no usable triangles.");
    }

    internal Query Capture(Transform3D worldFromPatch)
    {
        bool leafActive = GodotObject.IsInstanceValid(_leafModel) && _leafModel.IsInsideTree() &&
            _leafModel.IsVisibleInTree() && !_leafModel.IsQueuedForDeletion();
        var leafFromPatch = leafActive ? _leafModel.GlobalTransform.AffineInverse() * worldFromPatch : Transform3D.Identity;
        return new(_stationary, _leaf, _upstreamHeight, leafActive, leafFromPatch);
    }

    public void Dispose()
    {
        _leaf.Dispose();
        _stationary.Dispose();
    }
}
