using Godot;
using System;

[Tool]
public partial class RouteProfile : Resource
{
    [Export]
    public StringName Station { get; set; } = new();
    [Export]
    public Vector3[] Waypoints { get; set; } = [];
    [Export]
    public Vector3[] RetainedCut { get; set; } = [];
    [Export(PropertyHint.Enum, "Left:-1,Right:1")]
    public int RailingSide { get; set; } = 1;
    [Export(PropertyHint.Range, "1,8,1")]
    public int CableCount { get; set; } = 3;
    [Export]
    public int MasonrySeed { get; set; } = 400;

    // A rebuilt station apron may change direction on an already excavated rock bench.
    public Vector3[] ExcavationLine => RetainedCut.Length == 0 ? Waypoints : RetainedCut;

    public void Validate()
    {
        if (Station.IsEmpty)
            throw new InvalidOperationException("A route needs a stable station identifier.");
        if (Mathf.Abs(RailingSide) != 1 || CableCount <= 0)
            throw new InvalidOperationException("Select the left or right railing and at least one cable.");
        ValidateLine(Waypoints);
        if (RetainedCut.Length > 0) ValidateLine(RetainedCut);
    }

    private static void ValidateLine(Vector3[] points)
    {
        if (points.Length < 2)
            throw new InvalidOperationException("A survey line needs at least two points.");
        for (int i = 1; i < points.Length; i++)
            if (SiteLayout.Horizontal(points[i - 1]).DistanceSquaredTo(SiteLayout.Horizontal(points[i])) <= 0.0025f)
                throw new InvalidOperationException("Consecutive surveyed landings need distinct horizontal positions.");
    }
}
