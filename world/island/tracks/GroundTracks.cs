using Godot;
using System;
using System.Collections.Generic;
using System.Linq;

internal partial class GroundTracks : Node, IEnvironmentPlayback
{
    private const float WashInterval = 0.2f;
    private FootprintField _field;
    private readonly record struct Receiver(FootprintSurface Surface, ShaderMaterial Material);
    private readonly Dictionary<Node, Receiver> _surfaces = new();
    private Node3D _terrain;
    private Func<Vector2, float> _seaHeight;
    private float _washClock;
    private bool _blending;
    public float EnvironmentRate { private get; set; } = 1;

    internal void Bind(Node3D terrain, Func<Vector2, float> seaHeight)
    {
        ArgumentNullException.ThrowIfNull(terrain);
        ArgumentNullException.ThrowIfNull(seaHeight);
        if (_terrain != null) throw new InvalidOperationException("Ground tracks already have a terrain.");
        if (!terrain.IsInsideTree() || !IsInsideTree() || terrain.GetTree() != GetTree())
            throw new InvalidOperationException("Ground tracks and terrain must share an active tree.");
        _field = new FootprintField();
        _terrain = terrain;
        _seaHeight = seaHeight;
        _field.SetTerrainFrame(_terrain.GlobalTransform);
        foreach (var receiver in terrain.FindChildren("*", "", true, false).OfType<FootprintSurface>())
            Register(receiver);
        GetTree().NodeRemoved += Forget;
    }

    private void Register(FootprintSurface receiver)
    {
        var material = receiver.Material;
        if (!_surfaces.TryAdd(receiver.Support, new(receiver, material)))
            throw new InvalidOperationException($"Multiple footprint receivers on {receiver.Support.GetPath()}.");
        _field.Bind(material);
    }

    private void Forget(Node node)
    {
        var body = node is FootprintSurface surface ? surface.GetParent() : node;
        if (body != null && _surfaces.Remove(body, out var removed)) _field.Unbind(removed.Material);
        if (node == _terrain) DisconnectTerrain();
    }

    internal void Plant(Footfall foot)
    {
        if (_terrain == null || !_terrain.IsAncestorOf(foot.Collider)) return;
        if (!_surfaces.TryGetValue(foot.Collider, out var receiver))
        {
            var surface = foot.Collider.GetChildren().OfType<FootprintSurface>().SingleOrDefault();
            if (surface == null) return;
            Register(surface);
            receiver = _surfaces[foot.Collider];
        }
        if (receiver.Surface.TryProject(foot.Position, out var mark))
        {
            _field.SetTerrainFrame(_terrain.GlobalTransform);
            _field.Stamp(mark, foot, receiver.Surface.Tidal);
        }
    }

    public override void _Process(double delta)
    {
        if (_terrain == null) return;
        _field.SetTerrainFrame(_terrain.GlobalTransform);
        if (EnvironmentRate == 0) return;
        _washClock += (float)delta * EnvironmentRate;
        if (_washClock >= WashInterval)
        {
            _blending = _field.Wash(_washClock, _seaHeight);
            _washClock = 0;
        }
        if (_blending)
            foreach (var surface in _surfaces.Values)
                if (surface.Surface.Tidal) surface.Material.SetShaderParameter("sole_wash_fraction", _washClock / WashInterval);
    }

    private void DisconnectTerrain()
    {
        if (_terrain == null) return;
        GetTree().NodeRemoved -= Forget;
        _field.Dispose();
        _field = null;
        _surfaces.Clear();
        _washClock = 0;
        _blending = false;
        _terrain = null;
        _seaHeight = null;
    }

    public override void _ExitTree() => DisconnectTerrain();
}
