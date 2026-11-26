using Godot;
using System;
using System.Collections.Generic;

internal sealed class VoyageSceneCache
{
    private readonly int _capacity;
    private readonly LinkedList<Entry> _recency = new();
    private readonly Dictionary<VoyageSceneSlot, LinkedListNode<Entry>> _entries = new();

    public int Count => _entries.Count;
    public int Hits { get; private set; }
    public int Evictions { get; private set; }

    public VoyageSceneCache(int capacity)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(capacity);
        _capacity = capacity;
    }

    public bool TryTake(VoyageSceneSlot slot, out PackedScene scene)
    {
        scene = null;
        if (!_entries.Remove(slot, out var node)) return false;
        _recency.Remove(node);
        scene = node.Value.Scene;
        Hits++;
        return true;
    }

    public void Keep(VoyageSceneSlot slot, PackedScene scene)
    {
        ArgumentNullException.ThrowIfNull(slot);
        ArgumentNullException.ThrowIfNull(scene);
        if (slot.Detail != VoyageSceneSlot.Layer.Near || slot.WantsRead || slot.State != VoyageSceneSlot.Phase.Unloaded)
            throw new InvalidOperationException("A cached voyage scene must be inactive and have no pending load.");
        if (_entries.ContainsKey(slot)) throw new InvalidOperationException("The voyage scene is already cached.");
        _entries.Add(slot, _recency.AddLast(new Entry(slot, scene)));
        if (_entries.Count <= _capacity) return;
        _entries.Remove(_recency.First.Value.Slot);
        _recency.RemoveFirst();
        Evictions++;
    }

    private readonly record struct Entry(VoyageSceneSlot Slot, PackedScene Scene);
}
