using Godot;
using System;
using System.Linq;
using System.Collections.Generic;
using Watcher.Domain.Routes;
using Point = System.Numerics.Vector3;

[Tool]
public partial class RouteProfile : Resource
{
    [Export] public RouteTermination Terminus { get; set; }
    [Export] public ServiceGates Gates { get; set; } = new();
    [Export] public Godot.Collections.Dictionary<int, StringName> JunctionStops { get; set; } = new();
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

    internal RoutePlan Compile() => Compile(Gates?.Compile() ??
        throw new InvalidOperationException($"Route {Station} requires a station junction survey."));

    internal RoutePlan Compile(JunctionSurvey junctions) => new(Station.ToString(),
        Waypoints.Select(ServiceGates.PointAt).ToArray(),
        JunctionStops.ToDictionary(entry => entry.Key, entry => new JunctionId(entry.Value.ToString())),
        RetainedCut.Select(ServiceGates.PointAt).ToArray(), junctions, Terminus, RailingSide, CableCount, MasonrySeed);

    public void Validate() => Compile();
    public Vector3[] SurveyedWaypoints() => LocalLine(Compile().WalkingLine);
    public Vector3[] ExcavationLine => LocalLine(Compile().ExcavationLine);
    internal static Vector3 LocalPoint(Point value) => new(value.X, value.Y, value.Z);
    internal static Vector3[] LocalLine(IReadOnlyList<Point> points) => points.Select(LocalPoint).ToArray();
}
