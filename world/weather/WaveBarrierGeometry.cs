using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

internal sealed class WaveBarrierGeometry
{
    internal const string BarrierGroup = "wave_barrier";
    private readonly Node3D _station, _ocean;
    private readonly CoastalBathymetry _bed;
    private readonly SceneTree _tree;
    private readonly HashSet<ulong> _rootIds = [];
    private readonly HashSet<ulong> _polledRootIds = [];
    private readonly Dictionary<ulong, TrackedMesh> _meshes = [];
    private bool _membershipDirty = true;
    private bool _disposed;
    private WaveBarrierSlice[] _slices = [];

    private sealed class TrackedMesh(MeshInstance3D node)
    {
        private Mesh _resource;
        private Vector3[] _triangles = [];
        private Transform3D _pose;
        private bool _meshDirty;
        public WaveBarrierSlice Slice { get; private set; }

        public bool Refresh(Transform3D toSea, CoastalBathymetry bed)
        {
            BindResource(node.Mesh);
            if (_resource == null || !node.IsVisibleInTree())
                return RetireSlice();
            bool changed = ReadChangedFaces();
            if (_triangles.Length == 0) return RetireSlice();
            Transform3D pose = toSea * node.GlobalTransform;
            if (Slice != null && !changed && pose == _pose) return false;
            if (!pose.IsFinite() || pose.Basis.Determinant() == 0)
                throw new InvalidOperationException($"Invalid wave barrier transform at {node.GetPath()}.");
            _pose = pose;
            Slice = new WaveBarrierSlice(_triangles, pose, bed);
            return true;
        }

        private bool ReadChangedFaces()
        {
            if (!_meshDirty) return false;
            _meshDirty = false;
            var faces = _resource.GetFaces();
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

        public void BindResource(Mesh resource)
        {
            if (_resource == resource) return;
            if (_resource != null) _resource.Changed -= InvalidateFaces;
            _resource = resource;
            if (_resource != null) _resource.Changed += InvalidateFaces;
            InvalidateFaces();
        }

        private void InvalidateFaces() => _meshDirty = true;
    }

    public WaveBarrierGeometry(Node3D station, Node3D ocean, CoastalBathymetry bed)
    {
        ArgumentNullException.ThrowIfNull(station);
        ArgumentNullException.ThrowIfNull(ocean);
        ArgumentNullException.ThrowIfNull(bed);
        if (!station.IsInsideTree() || !station.IsAncestorOf(ocean))
            throw new ArgumentException("Wave barriers require an ocean in the station's active subtree.", nameof(ocean));
        (_station, _ocean, _bed, _tree) = (station, ocean, bed, station.GetTree());
        Refresh();
        _tree.NodeAdded += OnNodeAdded;
        _tree.NodeRemoved += OnNodeRemoved;
        _ocean.TreeExiting += Shutdown;
    }

    public bool Refresh()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var roots = _tree.GetNodesInGroup(BarrierGroup);
        // The typed view shares this native collection. Release it on the scene thread after the survey.
        using var rootStorage = (Godot.Collections.Array)roots;
        CollectRootIds(roots);
        bool changed = false;
        if (_membershipDirty || !_rootIds.SetEquals(_polledRootIds))
            changed = RefreshMembership(roots);
        var toSea = _ocean.GlobalTransform.AffineInverse();
        foreach (var mesh in _meshes.Values) changed |= mesh.Refresh(toSea, _bed);
        if (changed)
            _slices = _meshes.Values.Select(mesh => mesh.Slice).Where(slice => slice != null).ToArray();
        return changed;
    }

    private void CollectRootIds(Godot.Collections.Array<Node> roots)
    {
        _polledRootIds.Clear();
        foreach (var host in roots)
        {
            if (host != _station && !_station.IsAncestorOf(host)) continue;
            if (host is not Node3D)
                throw new InvalidOperationException($"Wave barrier {host.GetPath()} needs a spatial model.");
            _polledRootIds.Add(host.GetInstanceId());
        }
    }

    private bool RefreshMembership(Godot.Collections.Array<Node> roots)
    {
        _rootIds.Clear();
        _rootIds.UnionWith(_polledRootIds);
        _membershipDirty = false;
        var active = new HashSet<ulong>();
        foreach (var host in roots)
        {
            if (!_rootIds.Contains(host.GetInstanceId())) continue;
            if (host is MeshInstance3D model) Track(model, active);
            var children = host.FindChildren("*", "MeshInstance3D", recursive: true, owned: false);
            using var childStorage = (Godot.Collections.Array)children;
            foreach (MeshInstance3D child in children) Track(child, active);
        }
        bool retired = false;
        foreach (var id in _meshes.Keys.Where(id => !active.Contains(id)).ToArray())
        {
            retired |= _meshes[id].Slice != null;
            _meshes[id].BindResource(null);
            _meshes.Remove(id);
        }
        return retired;
    }

    private void Track(MeshInstance3D mesh, HashSet<ulong> active)
    {
        ulong id = mesh.GetInstanceId();
        if (active.Add(id) && !_meshes.ContainsKey(id))
            _meshes.Add(id, new TrackedMesh(mesh));
    }

    private void OnNodeAdded(Node node)
    {
        if (_membershipDirty || node is not MeshInstance3D) return;
        for (Node parent = node; parent != null; parent = parent.GetParent())
            if (_rootIds.Contains(parent.GetInstanceId()))
            {
                _membershipDirty = true;
                return;
            }
    }

    private void OnNodeRemoved(Node node)
    {
        if (node is MeshInstance3D && _meshes.ContainsKey(node.GetInstanceId()))
            _membershipDirty = true;
    }

    public Func<float, IReadOnlyList<(Vector2 A, Vector2 B)>> CaptureWaterlineSampler()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var snapshot = _slices;
        return rise => WaveBarrierSlice.WaterlineAt(snapshot, rise);
    }

    public IReadOnlyList<(Vector2 A, Vector2 B)> WaterlineAt(float offshoreRiseMeters)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        return WaveBarrierSlice.WaterlineAt(_slices, offshoreRiseMeters);
    }

    internal RogueBarrier RogueBarrierAt(Vector2 focus, Vector2 heading, float rise, float tide)
    {
        const float FocusReach = 100;
        float nearest = FocusReach * FocusReach;
        RogueBarrier best = default;
        foreach (var mesh in _slices)
        {
            if (!mesh.TryRogueBarrier(rise, tide, focus, heading, out var barrier, out float distance) || distance >= nearest)
                continue;
            nearest = distance;
            best = barrier;
        }
        return best;
    }

    public void Shutdown()
    {
        if (_disposed) return;
        _disposed = true;
        _tree.NodeAdded -= OnNodeAdded;
        _tree.NodeRemoved -= OnNodeRemoved;
        _ocean.TreeExiting -= Shutdown;
        foreach (var mesh in _meshes.Values) mesh.BindResource(null);
        _meshes.Clear();
        _slices = [];
    }
}
