using Godot;
using System;
using System.Collections.Generic;

internal readonly record struct AcousticSpace(AcousticRoom Room, AcousticPortal Portal, float Opening);

internal sealed class AcousticSpaces : IDisposable
{
    private readonly List<AcousticZone> _zones = new();
    private readonly List<AcousticPortal> _portals = new();
    private readonly List<ScopedSceneNodes> _scopes = new();

    internal void Track(Node root) => _scopes.Add(new ScopedSceneNodes(root,
        node => node is AcousticZone or AcousticPortal, Register, Remove));

    private void Register(Node node)
    {
        if (node is AcousticZone zone) _zones.Add(zone);
        else if (node is AcousticPortal portal) _portals.Add(portal);
    }

    private void Remove(Node node)
    {
        if (node is AcousticZone zone) _zones.Remove(zone);
        else if (node is AcousticPortal portal) _portals.Remove(portal);
    }

    internal AcousticSpace Sample(Vector3 position)
    {
        foreach (var scope in _scopes) scope.Flush();
        var room = RoomAt(position);
        AcousticPortal strongest = null;
        float opening = 0;
        foreach (var portal in _portals)
        {
            float transmission = portal.Transmission(position, room);
            if (transmission <= opening) continue;
            strongest = portal;
            opening = transmission;
        }
        return new(room, strongest, opening);
    }

    private AcousticRoom RoomAt(Vector3 position)
    {
        var room = AcousticRoom.OpenAir;
        int priority = int.MinValue;
        foreach (var zone in _zones)
        {
            if (zone.Priority <= priority || !zone.MayEnclose(position) || !zone.Encloses(position)) continue;
            room = zone.Room;
            priority = zone.Priority;
        }
        return room;
    }

    public void Dispose()
    {
        foreach (var scope in _scopes) scope.Dispose();
        _scopes.Clear();
        _zones.Clear();
        _portals.Clear();
    }
}
