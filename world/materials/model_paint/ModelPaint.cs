using Godot;
using System.Collections.Generic;

// The resource stays in its authored slot. Rain, animation and gameplay can keep driving its uniforms.
public partial class ModelPaint : Node
{
    // GeometryInstance3D does not signal individual surface-override replacements.
    private const int MaterialChecksPerFrame = 32;
    internal const int InitialBindingsPerFrame = 32;
    private readonly ModelPaintMaterials _materials = new();
    private readonly Dictionary<GeometryInstance3D, int> _locations = new();
    private readonly List<ModelPaintGeometry> _geometry = new();
    private readonly LinkedList<ModelPaintGeometry> _dirty = new();
    private readonly HashSet<GeometryInstance3D> _departed = new();
    private readonly List<ModelPaintGeometry.Use> _scratch = new();
    private int _cursor;
    private bool _enabled, _observing;
    internal int PendingRetirements => _materials.PendingRetirements;
    internal int PendingBindings => _dirty.Count;

    public override void _Ready()
    {
        if (RenderingServer.GetRenderingDevice() == null) { SetProcess(false); return; }
        ProcessMode = ProcessModeEnum.Always;
        GetTree().NodeAdded += OnAdded;
        GetTree().NodeRemoved += OnRemoved;
        _enabled = _observing = true;
        ObserveSubtree(GetTree().Root);
    }

    private void ObserveSubtree(Node node)
    {
        OnAdded(node);
        foreach (var child in node.GetChildren()) ObserveSubtree(child);
    }

    public void SetEnabled(bool enabled)
    {
        if (_enabled == enabled || RenderingServer.GetRenderingDevice() == null) return;
        _enabled = enabled;
        foreach (var shape in _geometry)
        {
            if (enabled) QueueBinding(shape);
            else shape.Clear(_materials);
        }
        if (!enabled)
        {
            _dirty.Clear();
            _materials.RestoreRetirements();
        }
    }

    private void OnAdded(Node node)
    {
        if (node is not (MeshInstance3D or MultiMeshInstance3D)) return;
        var geometry = (GeometryInstance3D)node;
        if (_locations.TryGetValue(geometry, out int index))
        {
            if (_departed.Remove(geometry))
            {
                var shape = _geometry[index];
                shape.InScope = false;
                QueueBinding(shape);
            }
            return;
        }
        _locations.Add(geometry, _geometry.Count);
        var added = new ModelPaintGeometry(geometry);
        _geometry.Add(added);
        QueueBinding(added);
    }

    private void QueueBinding(ModelPaintGeometry shape)
    {
        if (!_enabled || shape.PendingBinding.List != null) return;
        // The rendered opening probes and newly visible models can go ahead of staged terrain.
        if (shape.Geometry.IsVisibleInTree()) _dirty.AddFirst(shape.PendingBinding);
        else _dirty.AddLast(shape.PendingBinding);
    }

    private void OnRemoved(Node node)
    {
        // Moving an item between a hand and a holster emits both tree signals synchronously.
        // Keep its shader bound until the tree has finished moving it.
        if (node is GeometryInstance3D geometry && _locations.ContainsKey(geometry)) _departed.Add(geometry);
    }

    private void ReleaseGeometry(GeometryInstance3D geometry)
    {
        int index = _locations[geometry];
        _locations.Remove(geometry);
        var shape = _geometry[index];
        if (shape.PendingBinding.List != null) _dirty.Remove(shape.PendingBinding);
        shape.Clear(_materials, ModelPaintMaterials.ReleaseMode.Retire);
        int last = _geometry.Count - 1;
        if (index != last)
        {
            _geometry[index] = _geometry[last];
            _locations[_geometry[index].Geometry] = index;
        }
        _geometry.RemoveAt(last);
    }

    public override void _Process(double delta)
    {
        foreach (var geometry in _departed) ReleaseGeometry(geometry);
        _departed.Clear();
        UpdateActiveGeometry();
        // Each native restore can regenerate a shader. A detached island can release many unique materials together.
        _materials.RetireOne();
    }

    private void UpdateActiveGeometry()
    {
        if (!_enabled || _geometry.Count == 0) return;
        var tree = GetTree();
        var current = tree.CurrentScene;
        if (!tree.Paused) InspectBoundGeometry(current);
        for (int i = 0; i < InitialBindingsPerFrame && _dirty.First is { } next; i++)
        {
            _dirty.RemoveFirst();
            Inspect(next.Value, current);
        }
        _materials.RefreshChanged();
    }

    private void InspectBoundGeometry(Node current)
    {
        int count = System.Math.Min(MaterialChecksPerFrame, _geometry.Count);
        for (int i = 0; i < count; i++)
        {
            if (_cursor >= _geometry.Count) _cursor = 0;
            var shape = _geometry[_cursor++];
            if (shape.PendingBinding.List == null) Inspect(shape, current);
        }
    }

    private void Inspect(ModelPaintGeometry shape, Node current)
    {
        if (!shape.InScope)
        {
            for (Node parent = shape.Geometry; parent != null; parent = parent.GetParent())
                if (parent == current || parent is IslandVisit) { shape.InScope = true; break; }
        }
        if (shape.InScope) shape.Refresh(_materials, _scratch);
        else shape.Clear(_materials);
    }

    internal ModelPaintPrograms.Retention CreateProgramRetention() => _materials.CreateProgramRetention();

    internal void RetainBoundPrograms(Node subtree, ModelPaintPrograms.Retention retention)
    {
        if (subtree is GeometryInstance3D geometry && _locations.TryGetValue(geometry, out int index))
            _geometry[index].RetainBoundPrograms(_materials, retention);
        foreach (var child in subtree.GetChildren()) RetainBoundPrograms(child, retention);
    }

    public override void _ExitTree()
    {
        if (!_observing) return;
        _observing = false;
        GetTree().NodeAdded -= OnAdded;
        GetTree().NodeRemoved -= OnRemoved;
        foreach (var shape in _geometry) shape.Clear(_materials);
        _materials.Dispose();
        _geometry.Clear();
        _locations.Clear();
        _dirty.Clear();
        _departed.Clear();
    }
}
