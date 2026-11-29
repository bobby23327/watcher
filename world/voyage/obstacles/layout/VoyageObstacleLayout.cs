using Godot;
using System;
using System.Collections.Generic;
using System.IO;

[GlobalClass]
public partial class VoyageObstacleLayout : Resource
{
    [Export] public string Revision { get; set; } = "";
    [Export] public VoyageObstaclePlacement[] Placements { get; set; } = [];

    internal VoyageObstacle[] Resolve(Rect2 chartBounds)
    {
        if (!VoyageBuoyLayout.IsToken(Revision) || Placements is not { Length: > 0 })
            throw new InvalidDataException("An obstacle layout requires a revision and placements.");
        var obstacles = new VoyageObstacle[Placements.Length];
        var ids = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < Placements.Length; i++)
        {
            var placement = Placements[i] ?? throw new InvalidDataException($"Missing obstacle placement at index {i}.");
            var obstacle = placement.Resolve(chartBounds);
            if (!ids.Add(obstacle.Id)) throw new InvalidDataException($"Duplicate obstacle '{obstacle.Id}'.");
            obstacles[i] = obstacle;
        }
        return obstacles;
    }
}
