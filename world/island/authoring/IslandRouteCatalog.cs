using Godot;
using System;
using System.Collections.Generic;
using Watcher.Domain.Routes;

[Tool, GlobalClass]
public partial class IslandRouteCatalog : Resource
{
    [Export] public Godot.Collections.Array<RouteProfile> Routes { get; set; } = new();
    [Export] public Godot.Collections.Array<Aabb> StationPads { get; set; } = new();
    [Export] public ServiceGates Gates { get; set; }

    internal (JunctionSurvey Junctions, IReadOnlyList<RoutePlan> Routes) Compile()
    {
        ArgumentNullException.ThrowIfNull(Gates);
        var junctions = Gates.Compile();
        var plans = new List<RoutePlan>();
        var identifiers = new HashSet<string>(StringComparer.Ordinal);
        foreach (var route in Routes)
        {
            ArgumentNullException.ThrowIfNull(route);
            if (route.Gates != Gates)
                throw new InvalidOperationException($"Route {route.Station} references another station survey.");
            if (!identifiers.Add(route.Station.ToString()))
                throw new InvalidOperationException($"Duplicate route {route.Station} in {ResourcePath}.");
            plans.Add(route.Compile(junctions));
        }
        return (junctions, plans.AsReadOnly());
    }
}
