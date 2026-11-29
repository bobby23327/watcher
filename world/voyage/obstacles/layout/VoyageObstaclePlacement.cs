using Godot;
using System;
using System.IO;

[GlobalClass]
public partial class VoyageObstaclePlacement : Resource
{
    [Export] public string Id { get; set; } = "";
    [Export] public VoyageObstacleKind Kind { get; set; }
    [Export] public int Variant { get; set; }
    [Export] public Vector2 Center { get; set; }
    [Export] public float Yaw { get; set; }
    [Export] public int Seed { get; set; }

    internal VoyageObstacle Resolve(Rect2 chartBounds)
    {
        if (!VoyageBuoyLayout.IsToken(Id) || !Enum.IsDefined(Kind) || Variant < 0 || Seed < 0
            || !Center.IsFinite() || !float.IsFinite(Yaw) || Mathf.Abs(Yaw) > Mathf.Pi)
            throw new InvalidDataException($"Invalid obstacle placement '{Id}'.");
        var obstacle = new VoyageObstacle(Id, Kind, Variant, Center, Yaw, Seed);
        if (!chartBounds.Encloses(obstacle.Bounds))
            throw new InvalidDataException($"Obstacle '{Id}' extends outside the chart.");
        return obstacle;
    }
}
