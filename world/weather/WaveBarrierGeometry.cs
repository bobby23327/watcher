using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

[Flags]
internal enum WaveBarrierEffects { None = 0, Waves = 1, CoastalImpact = 2 }

internal readonly record struct WaveBarrierWaterlines(
    IReadOnlyList<(Vector2 A, Vector2 B)> Waves, IReadOnlyList<(Vector2 A, Vector2 B)> Impacts);

internal sealed class WaveBarrierGeometry
{
    internal const string WaterlineGroup = "coastal_waterline";
    internal const string BarrierGroup = "wave_barrier";
    internal const string ImpactGroup = "coastal_impact";
    private readonly Node3D _station, _ocean;
    private readonly CoastalBathymetry _bed;
    private readonly SceneTree _tree;
    private readonly Func<MeshInstance3D, bool> _meshVisible;
    private readonly Dictionary<ulong, Source> _roots = [];
    private readonly Dictionary<ulong, Source> _polledRoots = [];
    private readonly Dictionary<ulong, WaveBarrierSource> _sources = [];
    private bool _membershipDirty = true;
    private bool _disposed;
    private Surface[] _surfaces = [];

    private readonly record struct Source(Node3D Node, WaveBarrierEffects Effects);
    private readonly record struct Surface(WaveBarrierSlice Slice, WaveBarrierEffects Effects);

    public WaveBarrierGeometry(Node3D station, Node3D ocean, CoastalBathymetry bed)
    {
        ArgumentNullException.ThrowIfNull(station);
        ArgumentNullException.ThrowIfNull(ocean);
        ArgumentNullException.ThrowIfNull(bed);
        if (!station.IsInsideTree() || !station.IsAncestorOf(ocean))
            throw new ArgumentException("Wave barriers require an ocean in the station's active subtree.", nameof(ocean));
        (_station, _ocean, _bed, _tree) = (station, ocean, bed, station.GetTree());
        _meshVisible = station is WatchStation watch ? watch.IsWaveBarrierVisible : static mesh => mesh.IsVisibleInTree();
        Refresh();
        _tree.NodeAdded += OnNodeAdded;
        _tree.NodeRemoved += OnNodeRemoved;
        _ocean.TreeExiting += Shutdown;
    }

    public bool Refresh()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _polledRoots.Clear();
        PollGroup(BarrierGroup, WaveBarrierEffects.Waves);
        PollGroup(ImpactGroup, WaveBarrierEffects.CoastalImpact);
        PollGroup(WaterlineGroup, WaveBarrierEffects.None);
        bool changed = (_membershipDirty || RootsChanged()) && RefreshMembership();
        var toSea = _ocean.GlobalTransform.AffineInverse();
        foreach (var source in _sources.Values) changed |= source.Refresh(toSea, _bed);
        if (changed)
            _surfaces = _sources.Values.Where(source => source.Slice != null)
                .Select(source => new Surface(source.Slice, source.Effects)).ToArray();
        return changed;
    }

    private void PollGroup(string group, WaveBarrierEffects effect)
    {
        var roots = _tree.GetNodesInGroup(group);
        using var rootStorage = (Godot.Collections.Array)roots;
        foreach (var host in roots)
        {
            if (host != _station && !_station.IsAncestorOf(host)) continue;
            if (host is not Node3D spatial)
                throw new InvalidOperationException($"Coastal waterline source {host.GetPath()} must be spatial.");
            Include(_polledRoots, spatial, effect);
        }
    }

    private bool RootsChanged()
    {
        if (_roots.Count != _polledRoots.Count) return true;
        foreach (var (id, root) in _polledRoots)
            if (!_roots.TryGetValue(id, out var previous) || previous.Effects != root.Effects) return true;
        return false;
    }

    private bool RefreshMembership()
    {
        var active = new Dictionary<ulong, Source>();
        foreach (var root in _polledRoots.Values) CollectSources(root, active);
        _roots.Clear();
        foreach (var pair in _polledRoots) _roots.Add(pair.Key, pair.Value);
        _membershipDirty = false;
        bool changed = false;
        foreach (var id in _sources.Keys.Where(id => !active.ContainsKey(id)).ToArray())
        {
            changed |= _sources[id].Slice != null;
            _sources[id].Dispose();
            _sources.Remove(id);
        }
        foreach (var (id, (node, effects)) in active)
        {
            if (!_sources.TryGetValue(id, out var source))
                _sources.Add(id, new WaveBarrierSource(node, effects, _meshVisible));
            else
            {
                changed |= source.Slice != null && source.Effects != effects;
                source.Effects = effects;
            }
        }
        return changed;
    }

    private static void CollectSources(Source root, Dictionary<ulong, Source> active)
    {
        var (host, effects) = root;
        if (MovesWithBody(host) || host is Area3D or CollisionShape3D)
            throw new InvalidOperationException($"Coastal waterline source {host.GetPath()} requires fixed geometry.");
        if (host is StaticBody3D body)
        {
            for (int i = 0; i < body.GetChildCount(); i++)
                if (body.GetChild(i) is CollisionShape3D shape) Include(active, shape, effects);
            return;
        }
        if (host is MeshInstance3D model) Include(active, model, effects);
        var meshes = host.FindChildren("*", "MeshInstance3D", recursive: true, owned: false);
        using var meshStorage = (Godot.Collections.Array)meshes;
        foreach (MeshInstance3D mesh in meshes)
            if (!MovesWithBody(mesh)) Include(active, mesh, effects);
    }

    private static bool MovesWithBody(Node node)
    {
        for (var current = node; current != null; current = current.GetParent())
            if (current is RigidBody3D or CharacterBody3D or AnimatableBody3D) return true;
        return false;
    }

    private static void Include(Dictionary<ulong, Source> sources, Node3D node, WaveBarrierEffects effects)
    {
        ulong id = node.GetInstanceId();
        sources[id] = new(node, sources.GetValueOrDefault(id).Effects | effects);
    }

    private void OnNodeAdded(Node node)
    {
        if (_membershipDirty || node is not (MeshInstance3D or CollisionShape3D)) return;
        for (Node parent = node.GetParent(); parent != null; parent = parent.GetParent())
            if (_roots.ContainsKey(parent.GetInstanceId()))
            {
                _membershipDirty = true;
                return;
            }
    }

    private void OnNodeRemoved(Node node)
    {
        if (node is MeshInstance3D or CollisionShape3D && _sources.ContainsKey(node.GetInstanceId()))
            _membershipDirty = true;
    }

    public Func<float, WaveBarrierWaterlines> CaptureWaterlineSampler()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var snapshot = _surfaces;
        return rise => WaterlinesAt(snapshot, rise);
    }

    private static WaveBarrierWaterlines WaterlinesAt(Surface[] snapshot, float rise)
    {
        WaveBarrierSlice.RequireWaterLevel(rise);
        var waves = new List<(Vector2 A, Vector2 B)>();
        var impacts = new List<(Vector2 A, Vector2 B)>();
        var section = new List<(Vector2 A, Vector2 B)>();
        foreach (var (slice, effects) in snapshot)
        {
            if (effects == WaveBarrierEffects.None) continue;
            section.Clear();
            slice.AppendWaterline(rise, section);
            if ((effects & WaveBarrierEffects.Waves) != 0) waves.AddRange(section);
            if ((effects & WaveBarrierEffects.CoastalImpact) != 0) impacts.AddRange(section);
        }
        return new(waves, impacts);
    }

    public IReadOnlyList<(Vector2 A, Vector2 B)> WaterlineAt(float rise, WaveBarrierEffects effects = WaveBarrierEffects.Waves)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        WaveBarrierSlice.RequireWaterLevel(rise);
        var segments = new List<(Vector2 A, Vector2 B)>();
        foreach (var surface in _surfaces)
            if ((surface.Effects & effects) == effects) surface.Slice.AppendWaterline(rise, segments);
        return segments;
    }

    internal RogueBarrier RogueBarrierAt(Vector2 focus, Vector2 heading, float rise, float tide)
    {
        const float FocusReach = 100;
        float nearest = FocusReach * FocusReach;
        RogueBarrier best = default;
        foreach (var (slice, effects) in _surfaces)
        {
            if ((effects & WaveBarrierEffects.Waves) == 0) continue;
            if (!slice.TryRogueBarrier(rise, tide, focus, heading, out var barrier, out float distance) || distance >= nearest)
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
        foreach (var source in _sources.Values) source.Dispose();
        _sources.Clear();
        _roots.Clear();
        _polledRoots.Clear();
        _surfaces = [];
    }
}
