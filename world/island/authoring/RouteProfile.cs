using Godot;
using System;

[Tool]
public partial class RouteProfile : Resource
{
    [Export]
    public StringName Station { get; set; } = new();
    [Export]
    public Vector3[] Waypoints { get; set; } = [];
    [Export(PropertyHint.Enum, "Left:-1,Right:1")]
    public int RailingSide { get; set; } = 1;
    [Export(PropertyHint.Range, "1,8,1")]
    public int CableCount { get; set; } = 3;
    [Export]
    public int MasonrySeed { get; set; } = 400;

    public void Validate()
    {
        if (Station.IsEmpty)
            throw new InvalidOperationException("A route needs a stable station identifier.");
        if (!(Waypoints.Length >= 2))
            throw new InvalidOperationException("A route needs two or more surveyed waypoints.");
        if (!(Mathf.Abs(RailingSide) == 1 && CableCount > 0))
            throw new InvalidOperationException("Select the left or right railing and at least one cable.");
        for (int i = 0; i < Waypoints.Length - 1; i++)
        {
            if (!(Waypoints[i].DistanceSquaredTo(Waypoints[i + 1]) > 0.0025f))
                throw new InvalidOperationException("Consecutive landings must be distinct.");
        }
    }
}
