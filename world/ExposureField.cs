using Godot;
using System;
using System.Collections.Generic;

[GlobalClass]
public partial class ExposureField : Node
{
    public readonly record struct Exposure(bool Sheltered, float ColdBreathFactor);
    internal const int MaxShelters = 16;
    private const uint TerrainCollisionMask = 1;
    private const float CoverReachMeters = 8f;
    private const float FullCoverDistanceMeters = 0.4f;
    private static readonly Godot.Collections.Array<Rid> NoExclusions = new();
    [ThreadStatic] private static PhysicsRayQueryParameters3D _terrainProbe;
    private readonly List<TowerShelter> _zones = new();
    private Func<Vector3, AirConditions, float> _offshoreRainAccess;
    internal IReadOnlyList<TowerShelter> Zones => _zones;

    internal void SetOffshoreRainAccess(Func<Vector3, AirConditions, float> sample) => _offshoreRainAccess = sample;

    internal float OffshoreRainAccess(Vector3 position, AirConditions air) =>
        _offshoreRainAccess?.Invoke(position, air) ?? 1f;

    internal static Vector3 Rainward(AirConditions air)
    {
        Vector2 wind = air.Velocity;
        return new(-wind.X, Weather.RainFallSpeed, -wind.Y);
    }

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

    internal static (float Wind, float Rain) SampleTerrainAccess(PhysicsDirectSpaceState3D space,
        Vector3 worldPosition, AirConditions air, uint collisionMask = TerrainCollisionMask,
        Godot.Collections.Array<Rid> exclude = null)
    {
        var heading = air.Heading;
        var upwind = new Vector3(-heading.X, 0f, -heading.Y);
        var towardRainSource = Rainward(air).Normalized();
        var query = _terrainProbe ??= new();
        query.From = worldPosition;
        query.CollisionMask = collisionMask;
        query.Exclude = exclude ?? NoExclusions;
        return (Clearance(space, query, worldPosition, upwind), Clearance(space, query, worldPosition, towardRainSource));
    }

    private static float Clearance(PhysicsDirectSpaceState3D space, PhysicsRayQueryParameters3D query,
        Vector3 origin, Vector3 direction)
    {
        query.To = origin + direction * CoverReachMeters;
        using var hit = space.IntersectRay(query);
        return hit.Count == 0 ? 1f :
            Mathf.SmoothStep(FullCoverDistanceMeters, CoverReachMeters, origin.DistanceTo(hit["position"].AsVector3()));
    }

    public override void _ExitTree()
    {
        GetTree().NodeAdded -= Register;
        GetTree().NodeRemoved -= Remove;
        _zones.Clear();
        RequestReady();
    }
}
