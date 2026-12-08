using Godot;
using System;

internal sealed class WaveBarrierSource(Node3D node, WaveBarrierEffects effects, Func<MeshInstance3D, bool> meshVisible) : IDisposable
{
    private Resource _resource;
    private CoastalMeshGeometry _meshFaces;
    private CoastalMeshGeometry.Revision _meshRevision;
    private Vector3[] _triangles = [];
    private Transform3D _pose;
    private bool _geometryDirty;
    internal WaveBarrierEffects Effects { get; set; } = effects;
    internal WaveBarrierSlice Slice { get; private set; }

    internal bool Refresh(Transform3D toSea, CoastalBathymetry bed)
    {
        BindResource(Geometry());
        if (_resource == null || node is MeshInstance3D mesh && !meshVisible(mesh) ||
            node is CollisionShape3D { Disabled: true }) return RetireSlice();
        bool changed = ReadChangedFaces();
        if (_triangles.Length == 0) return RetireSlice();
        Transform3D pose = toSea * node.GlobalTransform;
        if (Slice != null && !changed && pose == _pose) return false;
        if (!pose.IsFinite() || pose.Basis.Determinant() == 0)
            throw new InvalidOperationException($"Invalid waterline transform at {node.GetPath()}.");
        _pose = pose;
        Slice = new WaveBarrierSlice(_triangles, pose, bed);
        return true;
    }

    private Resource Geometry() => node switch
    {
        MeshInstance3D mesh => mesh.Mesh,
        CollisionShape3D { Disabled: true } shape => shape.Shape,
        CollisionShape3D shape => shape.Shape ??
            throw new InvalidOperationException($"Missing waterline collision shape at {node.GetPath()}."),
        _ => throw new InvalidOperationException($"Invalid waterline source at {node.GetPath()}.")
    };

    private bool ReadChangedFaces()
    {
        var revision = _meshFaces?.Current;
        if (!_geometryDirty && revision == _meshRevision) return false;
        var faces = _resource is Mesh mesh ? revision.Read(mesh) : CollisionShapeSurface.Faces((Shape3D)_resource);
        if (_resource is Shape3D && faces.Length == 0)
            throw new InvalidOperationException($"Empty waterline collision shape at {node.GetPath()}.");
        _meshRevision = revision;
        _geometryDirty = false;
        if (ReferenceEquals(_triangles, faces)) return false;
        if (_triangles.AsSpan().SequenceEqual(faces)) return false;
        _triangles = faces;
        return true;
    }

    private bool RetireSlice()
    {
        bool retired = Slice != null;
        Slice = null;
        return retired;
    }

    private void BindResource(Resource resource)
    {
        if (_resource == resource) return;
        if (_resource is Shape3D oldShape) oldShape.Changed -= InvalidateFaces;
        _resource = resource;
        _meshFaces = resource is Mesh mesh ? CoastalMeshGeometry.For(mesh) : null;
        _meshRevision = null;
        if (_resource is Shape3D shape) shape.Changed += InvalidateFaces;
        InvalidateFaces();
    }

    private void InvalidateFaces() => _geometryDirty = true;

    public void Dispose() => BindResource(null);
}
