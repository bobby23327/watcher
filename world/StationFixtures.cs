using Godot;
using System;
using System.Collections.Generic;
using Watcher.Domain.Stations;

internal sealed class StationFixtures
{
    private WatchStation _owner;
    private Dictionary<FixtureId, Node3D> _byId = new();

    public Error Rebuild(WatchStation station)
    {
        var next = new Dictionary<FixtureId, Node3D>();
        foreach (Node3D part in station.FindChildren("*", "Node3D", true, false))
        {
            if (!part.HasMeta(WatchStation.FixtureKey) || !ScopedSceneNodes.Contains(station, part))
                continue;
            var value = part.GetMeta(WatchStation.FixtureKey);
            if (value.VariantType is not (Variant.Type.String or Variant.Type.StringName))
                return Invalid(part, "expected a string identifier");
            var key = value.AsString();
            if (string.IsNullOrWhiteSpace(key))
                return Invalid(part, "empty identifier");
            var id = new FixtureId(key);
            if (!next.TryAdd(id, part))
                return Invalid(part, $"'{id.Value}' already belongs to {next[id].GetPath()}");
        }
        _owner = station;
        _byId = next;
        return Error.Ok;
    }

    public T Require<T>(FixtureId id) where T : Node3D
    {
        if (!_byId.TryGetValue(id, out var part) || !GodotObject.IsInstanceValid(part) ||
            part.IsQueuedForDeletion() || !ScopedSceneNodes.Contains(_owner, part))
            throw new InvalidOperationException($"Station has no live fixture with id '{id.Value}'.");
        return part as T ?? throw new InvalidOperationException(
            $"Fixture '{id.Value}' at {part.GetPath()} must be {typeof(T).Name}, found {part.GetType().Name}.");
    }

    private static Error Invalid(Node3D part, string reason)
    {
        GD.PushError($"Invalid {WatchStation.FixtureKey} at {part.GetPath()}: {reason}.");
        return Error.InvalidData;
    }
}
