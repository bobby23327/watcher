using Godot;
using System;
using System.Collections.Generic;
using System.Threading.Tasks;

internal sealed class SeaReflectionOccluders : IDisposable
{
    internal static readonly StringName Group = "sea_reflection_occluder";

    private sealed class Source(MeshInstance3D node) : IDisposable
    {
        public MeshInstance3D Node { get; } = node;
        private Mesh _mesh;
        private Transform3D _pose;
        private bool _dirty;
        public Lazy<SeaReflectionRaster> Raster { get; private set; }

        public bool Refresh(Transform3D coastFromWorld)
        {
            var mesh = Node.IsVisibleInTree() ? Node.Mesh : null;
            if (_mesh != mesh)
            {
                Dispose();
                _mesh = mesh;
                if (_mesh != null) _mesh.Changed += Invalidate;
                _dirty = true;
            }
            if (_mesh != null)
            {
                var pose = coastFromWorld * Node.GlobalTransform;
                if (!_pose.IsEqualApprox(pose))
                {
                    _pose = pose;
                    _dirty = true;
                }
            }
            if (!_dirty) return false;
            Raster = _mesh == null ? null : Capture(_mesh, _pose);
            _dirty = false;
            return true;
        }

        private void Invalidate() => _dirty = true;

        private static Lazy<SeaReflectionRaster> Capture(Mesh mesh, Transform3D pose)
        {
            if (!pose.IsFinite()) throw new InvalidOperationException("A sea reflection caster needs a finite pose.");
            var triangles = mesh.GetFaces();
            return new Lazy<SeaReflectionRaster>(() =>
            {
                var raster = new SeaReflectionRaster();
                raster.Add(triangles, pose);
                return raster;
            });
        }

        public void Dispose()
        {
            if (_mesh != null) _mesh.Changed -= Invalidate;
            _mesh = null;
            Raster = null;
        }
    }

    private readonly Node3D _sea;
    private readonly SceneTree _tree;
    private readonly ShaderMaterial[] _materials;
    private Dictionary<MeshInstance3D, Source> _sources = new();
    private Dictionary<MeshInstance3D, Source> _previousSources = new();
    private bool _membershipChanged = true;
    private Task<SeaReflectionRaster.Region[]> _building;
    private long _revision, _buildingRevision, _publishedRevision;
    internal int AtlasBuilds { get; private set; }

    public SeaReflectionOccluders(Node3D sea, params ShaderMaterial[] materials)
    {
        ArgumentNullException.ThrowIfNull(sea);
        ArgumentNullException.ThrowIfNull(materials);
        if (!sea.IsInsideTree()) throw new InvalidOperationException("The sea must be in a scene before collecting reflection geometry.");
        if (materials.Length == 0 || Array.Exists(materials, material => material?.Shader == null))
            throw new ArgumentException("Reflection occlusion requires the sea's shader materials.", nameof(materials));
        (_sea, _tree, _materials) = (sea, sea.GetTree(), materials);
        _tree.NodeAdded += OnSceneNodeChanged;
        _tree.NodeRemoved += OnSceneNodeChanged;
    }

    public void Update()
    {
        bool changed = _membershipChanged;
        if (changed) CollectSources();
        var coastFromWorld = _sea.GlobalTransform.AffineInverse();
        foreach (var source in _sources.Values) changed |= source.Refresh(coastFromWorld);
        if (changed) _revision++;
        PublishReady();
        if (_building != null || _publishedRevision == _revision) return;
        var snapshots = new List<Lazy<SeaReflectionRaster>>(_sources.Count);
        foreach (var source in _sources.Values)
            if (source.Raster is { } raster) snapshots.Add(raster);
        _buildingRevision = _revision;
        _building = Task.Run(() => Prepare(snapshots));
    }

    private void PublishReady()
    {
        if (_building?.IsCompleted != true) return;
        var completed = _building;
        _building = null;
        var atlas = completed.GetAwaiter().GetResult();
        // Streaming can change the static set during a build. Keep the last complete atlas until the current set is ready.
        if (_buildingRevision != _revision) return;
        SeaReflectionRaster.Bind(atlas, _materials);
        _publishedRevision = _buildingRevision;
        AtlasBuilds++;
    }

    private static SeaReflectionRaster.Region[] Prepare(List<Lazy<SeaReflectionRaster>> snapshots)
    {
        var raster = new SeaReflectionRaster();
        foreach (var source in snapshots) raster.Merge(source.Value);
        return raster.PrepareRegions();
    }

    private void CollectSources()
    {
        (_sources, _previousSources) = (_previousSources, _sources);
        var world = _sea.GetWorld3D();
        foreach (var node in _tree.GetNodesInGroup(Group))
        {
            if (node is MeshInstance3D mesh) AddSource(mesh, world);
            else if (node is Node3D branch)
                foreach (var child in branch.FindChildren("*", "MeshInstance3D", true, false))
                    AddSource((MeshInstance3D)child, world);
            else throw new InvalidOperationException($"{node.GetPath()} must be a 3D node to cast sea reflection occlusion.");
        }
        foreach (var removed in _previousSources.Values) removed.Dispose();
        _previousSources.Clear();
        _membershipChanged = false;
    }

    private void AddSource(MeshInstance3D mesh, World3D world)
    {
        if (mesh.GetWorld3D() != world || _sources.ContainsKey(mesh)) return;
        _sources.Add(mesh, _previousSources.Remove(mesh, out var source) ? source : new Source(mesh));
    }

    private void OnSceneNodeChanged(Node node)
    {
        if (_membershipChanged) return;
        if (node is MeshInstance3D mesh && _sources.ContainsKey(mesh)) _membershipChanged = true;
        for (var current = node; current != null && !_membershipChanged; current = current.GetParent())
            if (current.IsInGroup(Group)) _membershipChanged = true;
    }

    public void Dispose()
    {
        _tree.NodeAdded -= OnSceneNodeChanged;
        _tree.NodeRemoved -= OnSceneNodeChanged;
        foreach (var source in _sources.Values) source.Dispose();
        _sources.Clear();
        _building?.GetAwaiter().GetResult();
        _building = null;
    }
}
