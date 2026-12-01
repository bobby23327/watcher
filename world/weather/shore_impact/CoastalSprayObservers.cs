using Godot;
using System;
using System.Collections.Generic;

internal sealed class CoastalSprayObservers : IDisposable
{
    private const int FrustumPlaneCount = 6;
    private const float FrustumMarginM = 0.25f;
    private readonly Surf _owner;
    private readonly SceneTree _tree;
    private readonly HashSet<Camera3D> _cameras = [];
    private readonly List<View> _views = [];
    private readonly record struct View(Vector3 Eye, Plane[] Planes);

    internal CoastalSprayObservers(Surf owner)
    {
        _owner = owner;
        _tree = owner.GetTree();
        using var cameras = (Godot.Collections.Array)_tree.Root.FindChildren("*", "Camera3D", true, false);
        foreach (var camera in cameras) Add((Node)camera);
        _tree.NodeAdded += Add;
        _tree.NodeRemoved += Remove;
    }

    private void Add(Node node) { if (node is Camera3D camera) _cameras.Add(camera); }
    private void Remove(Node node) { if (node is Camera3D camera) _cameras.Remove(camera); }

    internal void Prepare()
    {
        _views.Clear();
        var world = _owner.GetWorld3D();
        var coast = _owner.GlobalTransform;
        foreach (var camera in _cameras)
        {
            if (!camera.IsInsideTree() || !camera.Current || (camera.CullMask & _owner.Layers) == 0) continue;
            var viewport = camera.GetViewport();
            if (viewport.Disable3D || camera.GetWorld3D() != world ||
                viewport is SubViewport { RenderTargetUpdateMode: SubViewport.UpdateMode.Disabled }) continue;
            _views.Add(new(coast.AffineInverse() * camera.GetCameraTransform().Origin, LocalFrustum(camera, coast)));
        }
    }

    private static Plane[] LocalFrustum(Camera3D camera, Transform3D coast)
    {
        using var worldPlanes = (Godot.Collections.Array)camera.GetFrustum();
        if (worldPlanes.Count != FrustumPlaneCount) throw new InvalidOperationException("Expected six coastal view frustum planes.");
        var planes = new Plane[FrustumPlaneCount];
        var transposed = coast.Basis.Transposed();
        for (int i = 0; i < planes.Length; i++)
        {
            var world = worldPlanes[i].AsPlane();
            planes[i] = new Plane(transposed * world.Normal, world.D - world.Normal.Dot(coast.Origin));
        }
        return planes;
    }

    internal bool Sees(Vector2 cell, CoastalSprayFootprint footprint, CoastalSprayEnvelope envelope)
    {
        var bounds = footprint.Bounds(cell, envelope);
        var center = bounds.GetCenter();
        var extent = bounds.Size * 0.5f;
        foreach (var view in _views)
        {
            var horizontal = new Vector2(view.Eye.X, view.Eye.Z);
            if (footprint.Range > 0 && horizontal.DistanceSquaredTo(cell) >= footprint.Range * footprint.Range) continue;
            if (Intersects(view.Planes, center, extent)) return true;
        }
        return false;
    }

    private static bool Intersects(Plane[] planes, Vector3 center, Vector3 extent)
    {
        foreach (var plane in planes)
            if (plane.DistanceTo(center) > extent.Dot(plane.Normal.Abs()) + FrustumMarginM) return false;
        return true;
    }

    public void Dispose()
    {
        _tree.NodeAdded -= Add;
        _tree.NodeRemoved -= Remove;
    }
}
