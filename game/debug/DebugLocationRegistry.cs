using Godot;
using System;
using System.Collections.Generic;

internal sealed record DebugLocation(string Id, string Title, Func<Transform3D> ResolveView);

internal sealed class DebugLocationRegistry
{
    private readonly Dictionary<string, DebugLocation> _locations = new(StringComparer.Ordinal);

    internal int Revision { get; private set; }
    internal IReadOnlyCollection<DebugLocation> Locations => _locations.Values;

    internal void Register(DebugLocation location)
    {
        ArgumentNullException.ThrowIfNull(location);
        ArgumentException.ThrowIfNullOrWhiteSpace(location.Id);
        ArgumentException.ThrowIfNullOrWhiteSpace(location.Title);
        ArgumentNullException.ThrowIfNull(location.ResolveView);
        if (!_locations.TryAdd(location.Id, location))
            throw new InvalidOperationException($"Duplicate debug location ID '{location.Id}'.");
        Revision++;
    }

    internal bool TryGet(string id, out DebugLocation location) => _locations.TryGetValue(id, out location);

    internal void Unregister(string id)
    {
        if (!_locations.Remove(id))
            throw new InvalidOperationException($"Debug location '{id}' was not registered.");
        Revision++;
    }
}
