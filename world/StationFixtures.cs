using Godot;
using System;
using System.Collections.Generic;

internal sealed class StationFixtures
{
    private Dictionary<StringName, Node3D> _byId = new();

    public Error Rebuild(WatchStation station)
    {
        var next = new Dictionary<StringName, Node3D>();
        foreach (Node3D part in station.FindChildren("*", "Node3D", true, false))
        {
            if (!part.HasMeta(WatchStation.FixtureKey))
                continue;
            var value = part.GetMeta(WatchStation.FixtureKey);
            if (value.VariantType is not (Variant.Type.String or Variant.Type.StringName))
                return Invalid(part, "expected a string identifier");
            var id = value.AsStringName();
            if (id.IsEmpty)
                return Invalid(part, "empty identifier");
            if (!next.TryAdd(id, part))
                return Invalid(part, $"'{id}' already belongs to {next[id].GetPath()}");
        }
        _byId = next;
        return Error.Ok;
    }

    public T Require<T>(StringName id) where T : Node3D
    {
        if (!_byId.TryGetValue(id, out var part) || !GodotObject.IsInstanceValid(part))
            throw new InvalidOperationException($"Station has no live fixture with id '{id}'.");
        return part as T ?? throw new InvalidOperationException(
            $"Fixture '{id}' at {part.GetPath()} must be {typeof(T).Name}, found {part.GetType().Name}.");
    }

    private static Error Invalid(Node3D part, string reason)
    {
        GD.PushError($"Invalid {WatchStation.FixtureKey} at {part.GetPath()}: {reason}.");
        return Error.InvalidData;
    }
}
