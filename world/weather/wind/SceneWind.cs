using Godot;
using System;
using System.Collections.Generic;

public partial class SceneWind : Node
{
    [Export] public Weather Source { get; set; }
    private sealed class Binding(IWindReceiver receiver, Node3D location)
    {
        public readonly Node3D Location = location;
        private HorizontalWind? _last;

        public void Apply(HorizontalWind wind)
        {
            if (_last == wind) return;
            _last = wind;
            receiver.SetWind(wind);
        }
    }

    private readonly Dictionary<IWindReceiver, Binding> _receivers = new();
    private bool _sampledLocally;
    private HorizontalWind _current;

    public override void _Ready()
    {
        ArgumentNullException.ThrowIfNull(Source);
        _current = Source.Conditions.Wind;
        Source.ConditionsChanged += OnConditions;
        GetTree().NodeAdded += OnAdded;
        GetTree().NodeRemoved += OnRemoved;
        foreach (var node in GetParent().FindChildren("*", "", true, false))
            if (node is IWindReceiver receiver)
            {
                if (node.IsNodeReady()) Register(receiver);
                else OnAdded(node);
            }
    }

    private void OnAdded(Node node)
    {
        if (node is not IWindReceiver receiver || !GetParent().IsAncestorOf(node)) return;
        // NodeAdded precedes the receiver's _Ready, where procedural meshes can be built.
        Callable.From(() =>
        {
            if (IsInstanceValid(this) && IsInsideTree() && IsInstanceValid(node) && GetParent().IsAncestorOf(node))
                Register(receiver);
        }).CallDeferred();
    }

    private void Register(IWindReceiver receiver)
    {
        if (_receivers.ContainsKey(receiver)) return;
        var binding = new Binding(receiver, receiver as Node3D ?? Source);
        _receivers.Add(receiver, binding);
        binding.Apply(Source.SampleAt(binding.Location.GlobalPosition).Wind);
    }

    private void OnRemoved(Node node)
    {
        if (node is IWindReceiver receiver) _receivers.Remove(receiver);
    }

    private void OnConditions(AirConditions air)
    {
        if (Source.HasWindInfluences || _sampledLocally || _current == air.Wind) return;
        _current = air.Wind;
        foreach (var binding in _receivers.Values) binding.Apply(_current);
    }

    public override void _Process(double delta)
    {
        if (Source.HasWindInfluences)
        {
            foreach (var binding in _receivers.Values)
                binding.Apply(Source.SampleAt(binding.Location.GlobalPosition).Wind);
            _sampledLocally = true;
        }
        else if (_sampledLocally)
        {
            _sampledLocally = false;
            _current = Source.Conditions.Wind;
            foreach (var binding in _receivers.Values) binding.Apply(_current);
        }
    }

    public override void _ExitTree()
    {
        Source.ConditionsChanged -= OnConditions;
        GetTree().NodeAdded -= OnAdded;
        GetTree().NodeRemoved -= OnRemoved;
        _receivers.Clear();
        RequestReady();
    }
}
