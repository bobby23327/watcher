using Godot;
using System;

internal sealed class VoyageStructureReflectionSource
{
    private readonly Sector[] _sectors;
    private readonly Aabb _localBounds;
    private Transform3D _pose;
    private Aabb _worldBounds;
    private VoyageStructureReflectionFrame? _fittedFrame;
    private VoyageStructureReflectionFrame? _presentedFrame;
    private (Rect2 Region, float Weight, float Reach, bool Fits) _fit;
    internal ulong SeenAt { get; set; }
    internal ulong LastSeenMillis { get; set; }

    internal VoyageStructureReflectionSource(Node3D visual)
    {
        int count = visual.GetChildCount();
        if (count == 0) throw new InvalidOperationException($"Megastructure {visual.Name} has no reflective mesh sectors.");
        _sectors = new Sector[count];
        for (int i = 0; i < count; i++) _sectors[i] = new Sector(visual.GetChild<MeshInstance3D>(i));
        _localBounds = _sectors[0].Bounds;
        for (int i = 1; i < count; i++) _localBounds = _localBounds.Merge(_sectors[i].Bounds);
    }

    internal bool TryFit(Transform3D pose, VoyageStructureReflectionFrame frame, out Rect2 region, out float weight, out float reach)
    {
        if (_fittedFrame == null || _pose != pose)
        {
            _pose = pose;
            _worldBounds = pose * _localBounds;
            _fittedFrame = null;
            _presentedFrame = null;
        }
        if (_fittedFrame != frame)
        {
            _fittedFrame = frame;
            float amount = frame.DistanceWeight(_worldBounds);
            var projected = default(Rect2);
            bool fits = amount > 0f && frame.TryProject(_worldBounds, out projected);
            _fit = (projected, amount, _worldBounds.GetCenter().DistanceTo(frame.MirrorPose.Origin), fits);
        }
        (region, weight, reach) = (_fit.Region, _fit.Weight, _fit.Reach);
        return _fit.Fits;
    }

    internal bool Present(Rid world, Rid material, VoyageStructureReflectionFrame frame, ulong now)
    {
        bool changed = false, reproject = _presentedFrame != frame;
        foreach (var sector in _sectors)
        {
            if (reproject) sector.Fits = frame.TryProject(_pose * sector.Bounds, out _);
            changed |= sector.Fits ? sector.Place(world, material, _pose, now) : sector.Suspend(now);
        }
        _presentedFrame = frame;
        return changed;
    }

    internal bool Suspend(ulong now)
    {
        bool changed = false;
        foreach (var sector in _sectors) changed |= sector.Suspend(now);
        return changed;
    }

    internal bool Release()
    {
        bool changed = false;
        foreach (var sector in _sectors) changed |= sector.Release();
        return changed;
    }

    private sealed class Sector
    {
        private readonly Mesh _mesh;
        private readonly Transform3D _localPose;
        private Transform3D _publishedPose;
        private Rid _capture;
        private ulong _lastVisible;
        private bool _visible;
        internal Aabb Bounds { get; }
        internal bool Fits { get; set; }

        internal Sector(MeshInstance3D source)
        {
            if (!IsRenderable(source)) throw new InvalidOperationException("Megastructure reflection needs a baked mesh sector.");
            _mesh = source.Mesh;
            _localPose = source.Transform;
            Bounds = _localPose * _mesh.GetAabb();
            if (!Bounds.IsFinite() || !Bounds.HasSurface())
                throw new InvalidOperationException($"Megastructure sector {source.Name} has invalid reflection bounds.");
        }

        internal bool Place(Rid world, Rid material, Transform3D rootPose, ulong now)
        {
            _lastVisible = now;
            var pose = rootPose * _localPose;
            bool created = !_capture.IsValid;
            if (created) Allocate(world, material);
            bool moved = created || _publishedPose != pose;
            if (moved)
            {
                RenderingServer.InstanceSetTransform(_capture, pose);
                _publishedPose = pose;
            }
            if (_visible) return moved;
            if (!created) RenderingServer.InstanceSetVisible(_capture, true);
            _visible = true;
            return true;
        }

        internal bool Suspend(ulong now)
        {
            if (!_capture.IsValid) return false;
            if (now - _lastVisible >= VoyageStructureReflection.OffscreenRetentionMillis) return Release();
            if (!_visible) return false;
            RenderingServer.InstanceSetVisible(_capture, false);
            _visible = false;
            return true;
        }

        internal bool Release()
        {
            if (!_capture.IsValid) return false;
            RenderingServer.FreeRid(_capture);
            _capture = default;
            bool wasVisible = _visible;
            _visible = false;
            return wasVisible;
        }

        private void Allocate(Rid world, Rid material)
        {
            // Sharing the mesh RID avoids uploading the streamed geometry again for the private world.
            _capture = RenderingServer.InstanceCreate();
            RenderingServer.InstanceSetBase(_capture, _mesh.GetRid());
            RenderingServer.InstanceGeometrySetMaterialOverride(_capture, material);
            RenderingServer.InstanceGeometrySetCastShadowsSetting(_capture, RenderingServer.ShadowCastingSetting.Off);
            RenderingServer.InstanceSetScenario(_capture, world);
        }

        private static bool IsRenderable(MeshInstance3D source) => source is { Mesh: { } } && !source.IsQueuedForDeletion();
    }
}
