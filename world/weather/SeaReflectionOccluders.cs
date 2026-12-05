using Godot;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

internal sealed class SeaReflectionOccluders : IDisposable
{
    internal static readonly StringName Group = "sea_reflection_occluder";
    private static readonly StringName IgnoreBaseCap = "sea_reflection_ignore_base_cap";
    private const double CaptureBudgetMilliseconds = 0.75;
    private const int MaximumCapturesPerSlice = 4;

    private sealed class Source(MeshInstance3D node) : IDisposable
    {
        public MeshInstance3D Node { get; } = node;
        private Mesh _mesh;
        private Transform3D _pose;
        private bool _dirty;
        public Lazy<SeaReflectionRaster> Raster { get; private set; }

        public bool Observe(Transform3D coastFromWorld)
        {
            var mesh = Node.IsVisibleInTree() ? Node.Mesh : null;
            bool changed = _dirty && Raster != null;
            if (_mesh != mesh)
            {
                Dispose();
                _mesh = mesh;
                if (_mesh != null) _mesh.Changed += Invalidate;
                _dirty = true;
                changed = true;
            }
            if (_mesh != null)
            {
                var pose = coastFromWorld * Node.GlobalTransform;
                if (!_pose.IsEqualApprox(pose))
                {
                    _pose = pose;
                    _dirty = true;
                    changed = true;
                }
            }
            if (_dirty) Raster = null;
            return changed;
        }

        public bool NeedsCapture => _dirty && _mesh != null;

        public Lazy<SeaReflectionRaster> Capture(CancellationToken cancellation)
        {
            Raster = Capture(_mesh, _pose, CaptureCutoff(), cancellation);
            _dirty = false;
            return Raster;
        }

        private void Invalidate() => _dirty = true;

        private float CaptureCutoff()
        {
            for (Node branch = Node; branch != null; branch = branch.GetParent())
            {
                if (branch.GetMeta(IgnoreBaseCap, false).AsBool())
                    return _mesh.GetAabb().Position.Y;
            }
            return float.NegativeInfinity;
        }

        private static Lazy<SeaReflectionRaster> Capture(Mesh mesh, Transform3D pose, float cutoff, CancellationToken cancellation)
        {
            if (!pose.IsFinite()) throw new InvalidOperationException("A sea reflection caster needs a finite pose.");
            var triangles = mesh.GetFaces();
            return new Lazy<SeaReflectionRaster>(() =>
            {
                var raster = new SeaReflectionRaster();
                raster.Add(triangles, pose, cutoff, cancellation);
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
    private Task _rasterizing;
    private Task<SeaReflectionRaster.Atlas> _building;
    private readonly CancellationTokenSource _lifetime = new();
    private readonly SeaReflectionRaster.AtlasBinding _bindings = new();
    private SeaReflectionRaster.Atlas _atlas;
    private long _revision, _buildingRevision;
    // The materials may still hold a previous world's atlas when the new world has no visible sources.
    private long? _publishedRevision;
    internal int AtlasBuilds { get; private set; }
    internal bool AtlasPending => _publishedRevision != _revision;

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
        bool changed = _membershipChanged && CollectSources();
        var coastFromWorld = _sea.GlobalTransform.AffineInverse();
        foreach (var source in _sources.Values) changed |= source.Observe(coastFromWorld);
        if (changed) _revision++;
        PublishReady();
        if (_building != null || !AtlasPending) return;
        if (!FinishRasterSlice() || BeginRasterSlice()) return;
        BeginAtlas();
    }

    private bool FinishRasterSlice()
    {
        if (_rasterizing == null) return true;
        if (!_rasterizing.IsCompleted) return false;
        _rasterizing.GetAwaiter().GetResult();
        _rasterizing = null;
        return true;
    }

    private bool BeginRasterSlice()
    {
        long start = Stopwatch.GetTimestamp();
        var cancellation = _lifetime.Token;
        List<Lazy<SeaReflectionRaster>> slice = null;
        foreach (var source in _sources.Values)
        {
            if (!source.NeedsCapture) continue;
            slice ??= new(MaximumCapturesPerSlice);
            slice.Add(source.Capture(cancellation));
            if (slice.Count >= MaximumCapturesPerSlice ||
                Stopwatch.GetElapsedTime(start).TotalMilliseconds >= CaptureBudgetMilliseconds) break;
        }
        if (slice == null) return false;
        // Rasterize each slice before taking the next one so large face arrays can be reclaimed early.
        _rasterizing = Task.Run(() =>
        {
            foreach (var snapshot in slice)
            {
                cancellation.ThrowIfCancellationRequested();
                _ = snapshot.Value;
            }
        }, cancellation);
        return true;
    }

    private void BeginAtlas()
    {
        var snapshots = new List<Lazy<SeaReflectionRaster>>(_sources.Count);
        foreach (var source in _sources.Values)
            if (source.Raster is { } raster) snapshots.Add(raster);
        _buildingRevision = _revision;
        var previous = _atlas;
        var cancellation = _lifetime.Token;
        _building = Task.Run(() => SeaReflectionRaster.Atlas.Build(snapshots, previous, cancellation), cancellation);
    }

    private void PublishReady()
    {
        if (_building?.IsCompleted != true) return;
        var completed = _building;
        _building = null;
        var atlas = completed.GetAwaiter().GetResult();
        // Streaming can change the static set during a build. Keep the last complete atlas until the current set is ready.
        if (_buildingRevision != _revision) return;
        _bindings.Bind(atlas.Regions, _materials);
        _atlas = atlas;
        _publishedRevision = _buildingRevision;
        AtlasBuilds++;
    }

    private bool CollectSources()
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
        bool removedRaster = false;
        foreach (var removed in _previousSources.Values)
        {
            removedRaster |= removed.Raster != null;
            removed.Dispose();
        }
        _previousSources.Clear();
        _membershipChanged = false;
        return removedRaster;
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
        // Pending jobs only hold captured triangles or rasters and cannot publish after departure.
        _lifetime.Cancel();
        _lifetime.Dispose();
        _rasterizing = null;
        _building = null;
        _atlas = null;
    }
}
