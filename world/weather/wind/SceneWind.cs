using Godot;
using System;
using System.Collections.Generic;

public partial class SceneWind : Node
{
    [Export] public Weather Source { get; set; }
    private sealed class Binding(IWindReceiver receiver, Node3D location)
    {
        public readonly Node3D Location = location;
        public Vector3 Position;
        private HorizontalWind? _last;

        public bool RefreshPosition()
        {
            var position = Location.GlobalPosition;
            if (Position == position) return false;
            Position = position;
            return true;
        }

        public void Apply(HorizontalWind wind, bool naturalSpatialWind = false)
        {
            if (_last == wind) return;
            if (naturalSpatialWind && receiver is IVisualWindReceiver &&
                _last is HorizontalWind shown && BelowMaterialResolution(shown, wind)) return;
            _last = wind;
            receiver.SetWind(wind);
        }

        private static bool BelowMaterialResolution(HorizontalWind shown, HorizontalWind wind)
        {
            // At the default 23 cm gale travel this is 1.3 mm at full bend. The shader still animates every frame.
            const float SpeedStep = 0.1f, BearingStepDegrees = 0.1f;
            float angle = Mathf.Abs(shown.FromDegrees - wind.FromDegrees);
            return shown.Speed > 0 && wind.Speed > 0 && Mathf.Abs(wind.Speed - shown.Speed) < SpeedStep &&
                Mathf.Min(angle, 360f - angle) < BearingStepDegrees;
        }
    }

    private readonly Dictionary<IWindReceiver, Binding> _receivers = new();
    private readonly Dictionary<Node, (ScopedSceneNodes Nodes, Action Unbind)> _additionalRoots = new();
    private ScopedSceneNodes _nodes;
    private bool _sampledLocally;
    private bool _boundsDirty = true;
    private (Vector2 Center, float Radius) _bounds;
    private Weather.WindInputs? _sampleInputs;
    private HorizontalWind _current;

    public override void _Ready()
    {
        ArgumentNullException.ThrowIfNull(Source);
        _current = Source.Conditions.Wind;
        Source.ConditionsChanged += OnConditions;
        _nodes = ObserveRoot(GetParent());
    }

    internal void BindAdditionalRoot(Node root)
    {
        ArgumentNullException.ThrowIfNull(root);
        if (_nodes == null || !root.IsInsideTree() || root.GetTree() != GetTree())
            throw new InvalidOperationException("Bind wind after the scene wind and streamed root enter the same tree.");
        if (ScopedSceneNodes.Contains(GetParent(), root) || _additionalRoots.ContainsKey(root)) return;
        var nodes = ObserveRoot(root);
        Action unbind = null;
        unbind = () =>
        {
            if (!_additionalRoots.Remove(root)) return;
            if (GodotObject.IsInstanceValid(root)) root.TreeExiting -= unbind;
            nodes.Dispose();
        };
        _additionalRoots.Add(root, (nodes, unbind));
        root.TreeExiting += unbind;
    }

    internal void UnbindAdditionalRoot(Node root)
    {
        if (root == null || !_additionalRoots.TryGetValue(root, out var binding)) return;
        binding.Unbind();
    }

    private ScopedSceneNodes ObserveRoot(Node root) => new(root, node => node is IWindReceiver,
        node => Register((IWindReceiver)node), OnRemoved);

    private void Register(IWindReceiver receiver)
    {
        if (_receivers.ContainsKey(receiver)) return;
        var binding = new Binding(receiver, receiver as Node3D ?? Source);
        _receivers.Add(receiver, binding);
        binding.RefreshPosition();
        _boundsDirty = true;
        var wind = Source.WindAt(binding.Position);
        binding.Apply(wind);
        _sampledLocally |= wind != _current;
    }

    private void OnRemoved(Node node)
    {
        if (node is IWindReceiver receiver && _receivers.Remove(receiver)) _boundsDirty = true;
    }

    private void OnConditions(AirConditions air)
    {
        if (Source.HasSpatialWind) return;
        _sampleInputs = null;
        ApplyUniform(air.Wind);
    }

    private void ApplyUniform(HorizontalWind wind)
    {
        if (!_sampledLocally && _current == wind) return;
        _sampledLocally = false;
        _current = wind;
        foreach (var binding in _receivers.Values) binding.Apply(wind);
    }

    private void RefreshBounds()
    {
        Vector2 low = new(float.PositiveInfinity, float.PositiveInfinity);
        Vector2 high = -low;
        foreach (var binding in _receivers.Values)
        {
            Vector2 point = CoastalLayout.Horizontal(binding.Position);
            low = low.Min(point);
            high = high.Max(point);
        }
        Vector2 half = (high - low) * 0.5f;
        _bounds = (low + half, half.Length());
        _boundsDirty = false;
    }

    public override void _Process(double delta)
    {
        _nodes.Flush();
        foreach (var scope in _additionalRoots.Values) scope.Nodes.Flush();
        if (_receivers.Count == 0) return;
        if (!Source.HasSpatialWind) { OnConditions(Source.Conditions); return; }
        foreach (var binding in _receivers.Values) _boundsDirty |= binding.RefreshPosition();
        var inputs = Source.CurrentWindInputs;
        if (!_boundsDirty && _sampleInputs == inputs) return;
        if (_boundsDirty) RefreshBounds();
        ApplySpatialWind();
        _sampleInputs = inputs;
    }

    private void ApplySpatialWind()
    {
        if (!Source.WindVariesWithin(_bounds.Center, _bounds.Radius))
        {
            ApplyUniform(Source.WindAt(new(_bounds.Center.X, 0f, _bounds.Center.Y)));
            return;
        }
        bool naturalSpatialWind = Source.NaturalSpatialWindOnly;
        foreach (var binding in _receivers.Values) binding.Apply(Source.WindAt(binding.Position), naturalSpatialWind);
        _sampledLocally = true;
    }

    public override void _ExitTree()
    {
        Source.ConditionsChanged -= OnConditions;
        _nodes?.Dispose();
        _nodes = null;
        foreach (var (root, scope) in _additionalRoots)
        {
            if (GodotObject.IsInstanceValid(root)) root.TreeExiting -= scope.Unbind;
            scope.Nodes.Dispose();
        }
        _additionalRoots.Clear();
        _sampledLocally = false;
        _sampleInputs = null;
        _boundsDirty = true;
        _receivers.Clear();
        RequestReady();
    }
}
