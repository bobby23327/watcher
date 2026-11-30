using Godot;
using System;

internal sealed class VoyageStructureReflectionSource
{
    private readonly Sector[] _sectors;
    private readonly Aabb _localBounds;
    private Transform3D _pose;
    internal ulong SeenAt { get; set; }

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
        _pose = pose;
        var worldBounds = pose * _localBounds;
        weight = frame.DistanceWeight(worldBounds);
        reach = worldBounds.GetCenter().DistanceTo(frame.MirrorPose.Origin);
        region = default;
        return weight > 0f && frame.TryProject(worldBounds, out region);
    }

    internal void Present(Rid world, Rid material, VoyageStructureReflectionFrame frame)
    {
        foreach (var sector in _sectors)
        {
            if (frame.TryProject(_pose * sector.Bounds, out _)) sector.Place(world, material, _pose);
            else sector.Release();
        }
    }

    internal void Release()
    {
        foreach (var sector in _sectors) sector.Release();
    }

    private sealed class Sector
    {
        private readonly Mesh _mesh;
        private readonly Transform3D _localPose;
        private Transform3D _publishedPose;
        private Rid _capture;
        internal Aabb Bounds { get; }

        internal Sector(MeshInstance3D source)
        {
            if (!IsRenderable(source)) throw new InvalidOperationException("Megastructure reflection needs a baked mesh sector.");
            _mesh = source.Mesh;
            _localPose = source.Transform;
            Bounds = _localPose * _mesh.GetAabb();
            if (!Bounds.IsFinite() || !Bounds.HasSurface())
                throw new InvalidOperationException($"Megastructure sector {source.Name} has invalid reflection bounds.");
        }

        internal void Place(Rid world, Rid material, Transform3D rootPose)
        {
            var pose = rootPose * _localPose;
            if (_capture.IsValid && pose == _publishedPose) return;
            if (!_capture.IsValid) Allocate(world, material);
            RenderingServer.InstanceSetTransform(_capture, pose);
            _publishedPose = pose;
        }

        internal void Release()
        {
            if (!_capture.IsValid) return;
            RenderingServer.FreeRid(_capture);
            _capture = default;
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
