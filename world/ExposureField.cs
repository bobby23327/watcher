using Godot;
using System;
using System.Collections.Generic;

[GlobalClass]
public partial class ExposureField : Node
{
    public readonly record struct Exposure(bool Sheltered, float ColdBreathFactor);
    internal const int MaxShelters = 16;
    private readonly List<TowerShelter> _zones = new();
    internal IReadOnlyList<TowerShelter> Zones => _zones;

    public override void _Ready()
    {
        foreach (var node in GetParent().FindChildren("*", "", true, false)) Register(node);
        GetTree().NodeAdded += Register;
        GetTree().NodeRemoved += Remove;
    }

    private void Register(Node node)
    {
        if (node is not TowerShelter zone || _zones.Contains(zone)) return;
        for (Node parent = zone.GetParent(); parent != GetParent(); parent = parent.GetParent())
            if (parent == null || parent is WatchStation) return;
        zone.Envelope();
        if (_zones.Count >= MaxShelters)
            throw new InvalidOperationException($"Rain rendering supports {MaxShelters} shelter volumes per station.");
        foreach (var existing in _zones)
            if (existing.ThermalPriority == zone.ThermalPriority && existing.ColdBreathFactor != zone.ColdBreathFactor && existing.Overlaps(zone))
                throw new InvalidOperationException($"Conflicting thermal priorities at {existing.GetPath()} and {zone.GetPath()}.");
        _zones.Add(zone);
    }

    private void Remove(Node node)
    {
        if (node is TowerShelter zone) _zones.Remove(zone);
    }

    public Exposure Sample(Vector3 position)
    {
        TowerShelter selected = null;
        foreach (var zone in _zones)
            if ((selected == null || zone.ThermalPriority > selected.ThermalPriority) && zone.Encloses(position))
                selected = zone;
        return selected == null ? new(false, 1) : new(true, selected.ColdBreathFactor);
    }

    public override void _ExitTree()
    {
        GetTree().NodeAdded -= Register;
        GetTree().NodeRemoved -= Remove;
        _zones.Clear();
        RequestReady();
    }
}
