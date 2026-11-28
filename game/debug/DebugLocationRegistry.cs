using Godot;
using System;
using System.Collections.Generic;

internal sealed record DebugLocation(string Id, string Title, Func<Transform3D> ResolveView);

internal sealed class DebugLocationRegistry
{
    private sealed class Entry
    {
        internal DebugLocation Live;
        internal DebugLocation Indexed;
        internal DebugLocation Current => Live ?? Indexed;
    }

    private readonly Dictionary<string, Entry> _locations = new(StringComparer.Ordinal);

    internal int Revision { get; private set; }
    internal int Count => _locations.Count;
    internal IEnumerable<DebugLocation> Locations
    {
        get
        {
            foreach (var entry in _locations.Values) yield return entry.Current;
        }
    }

    internal void Register(DebugLocation location)
    {
        Validate(location);
        var entry = EntryFor(location.Id);
        if (entry.Live != null) throw new InvalidOperationException($"Duplicate live debug location ID '{location.Id}'.");
        if (entry.Current?.Title != location.Title) Revision++;
        entry.Live = location;
    }

    internal void RegisterIndexed(IEnumerable<DebugLocation> locations)
    {
        var pending = new Dictionary<string, DebugLocation>(StringComparer.Ordinal);
        foreach (var location in locations)
        {
            Validate(location);
            if (_locations.GetValueOrDefault(location.Id)?.Indexed != null || !pending.TryAdd(location.Id, location))
                throw new InvalidOperationException($"Duplicate indexed debug location ID '{location.Id}'.");
        }
        foreach (var location in pending.Values)
        {
            var entry = EntryFor(location.Id);
            if (entry.Live == null) Revision++;
            entry.Indexed = location;
        }
    }

    private Entry EntryFor(string id)
    {
        if (!_locations.TryGetValue(id, out var entry))
            _locations.Add(id, entry = new());
        return entry;
    }

    private static void Validate(DebugLocation location)
    {
        ArgumentNullException.ThrowIfNull(location);
        ArgumentException.ThrowIfNullOrWhiteSpace(location.Id);
        ArgumentException.ThrowIfNullOrWhiteSpace(location.Title);
        ArgumentNullException.ThrowIfNull(location.ResolveView);
    }

    internal bool TryGet(string id, out DebugLocation location)
    {
        location = _locations.GetValueOrDefault(id)?.Current;
        return location != null;
    }

    internal void Unregister(string id)
    {
        if (!_locations.TryGetValue(id, out var entry) || entry.Live == null)
            throw new InvalidOperationException($"Live debug location '{id}' was not registered.");
        if (entry.Indexed?.Title != entry.Live.Title) Revision++;
        entry.Live = null;
        if (entry.Indexed == null) _locations.Remove(id);
    }
}
