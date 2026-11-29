using Godot;
using System;
using System.Collections.Generic;
using System.IO;

[GlobalClass]
public partial class VoyageBuoyLayout : Resource
{
    internal const string SharedRouteId = "watch-shared";
    [Export] public string Revision { get; set; } = "";
    [Export] public VoyageBuoyPlacement[] Placements { get; set; } = [];
    [Export] public VoyageBuoyRoute[] Routes { get; set; } = [];

    internal void Validate(Rect2 bounds)
    {
        if (!IsToken(Revision) || Placements is not { Length: > 0 })
            throw new InvalidDataException("The baked buoy layout requires a revision and placements.");
        var ids = new HashSet<string>(StringComparer.Ordinal);
        var labels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < Placements.Length; i++)
        {
            var mark = Placements[i] ?? throw new InvalidDataException($"Missing buoy placement at index {i}.");
            mark.Validate(bounds);
            if (!ids.Add(mark.Id) || !labels.Add(mark.Label))
                throw new InvalidDataException($"Duplicate buoy ID or label '{mark.Id}' / '{mark.Label}'.");
            for (int j = 0; j < i; j++)
            {
                var other = Placements[j];
                if (mark.Anchor.DistanceTo(other.Anchor) < mark.DriftRadius + other.DriftRadius)
                    throw new InvalidDataException($"Buoys '{mark.Id}' and '{other.Id}' have overlapping drift envelopes.");
            }
        }
        ValidateRoutes(bounds);
    }

    private void ValidateRoutes(Rect2 bounds)
    {
        if (Routes == null) throw new InvalidDataException("The voyage buoy routes array must be initialized.");
        if (Routes.Length == 0) return;
        var ids = new HashSet<string>(StringComparer.Ordinal) { SharedRouteId };
        var destinations = new HashSet<string>(StringComparer.Ordinal);
        foreach (var route in Routes)
        {
            if (route == null) throw new InvalidDataException("Missing baked voyage route.");
            route.Validate(bounds);
            if (!ids.Add(route.Id) || !destinations.Add(route.DestinationId))
                throw new InvalidDataException($"Duplicate route ID or destination on '{route.Id}'.");
        }
        foreach (var placement in Placements)
            if (!ids.Contains(placement.RouteId))
                throw new InvalidDataException($"Buoy '{placement.Id}' refers to unregistered route '{placement.RouteId}'.");
    }

    internal static bool IsToken(string value)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 64) return false;
        foreach (char c in value)
            if (c is not (>= 'a' and <= 'z' or >= '0' and <= '9' or '-')) return false;
        return value[0] != '-' && value[^1] != '-';
    }
}
