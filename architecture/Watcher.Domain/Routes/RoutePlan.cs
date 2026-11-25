using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Watcher.Domain.Routes;

public enum RouteTermination { Open, StationSill }

public readonly record struct SillApproach(Vector3 Previous, Vector3 Landing);

public sealed class RoutePlan
{
    private const float MinimumHorizontalSpacing = 0.05f;
    public string Station { get; }
    public IReadOnlyList<Vector3> WalkingLine { get; }
    public IReadOnlyList<Vector3> ExcavationLine { get; }
    public SillApproach? Sill { get; }
    public int RailingSide { get; }
    public int CableCount { get; }
    public int MasonrySeed { get; }
    public RailingClearance Clearance { get; }

    public RoutePlan(string station, IReadOnlyList<Vector3> localPoints, IReadOnlyDictionary<int, JunctionId> stops,
        IReadOnlyList<Vector3> retainedCut, JunctionSurvey junctions, RouteTermination terminus,
        int railingSide, int cableCount, int masonrySeed)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(station);
        ArgumentNullException.ThrowIfNull(retainedCut);
        ArgumentNullException.ThrowIfNull(junctions);
        if (!Enum.IsDefined(terminus)) throw new ArgumentOutOfRangeException(nameof(terminus));
        if (railingSide is not (-1 or 1)) throw new ArgumentOutOfRangeException(nameof(railingSide));
        if (cableCount <= 0) throw new ArgumentOutOfRangeException(nameof(cableCount));
        var line = ResolveLine(localPoints, stops, junctions);
        WalkingLine = ValidateLine(line);
        ExcavationLine = retainedCut.Count == 0 ? WalkingLine : ValidateLine(retainedCut.ToArray());
        Sill = terminus == RouteTermination.StationSill ? new(line[^2], line[^1]) : null;
        Clearance = junctions.Clearance;
        Station = station;
        RailingSide = railingSide;
        CableCount = cableCount;
        MasonrySeed = masonrySeed;
    }

    private static Vector3[] ResolveLine(IReadOnlyList<Vector3> localPoints,
        IReadOnlyDictionary<int, JunctionId> stops, JunctionSurvey junctions)
    {
        ArgumentNullException.ThrowIfNull(localPoints);
        ArgumentNullException.ThrowIfNull(stops);
        var result = new Vector3[checked(localPoints.Count + stops.Count)];
        foreach (int index in stops.Keys)
            if ((uint)index >= result.Length)
                throw new ArgumentOutOfRangeException(nameof(stops), index, "Junction index exceeds the route survey.");
        int local = 0;
        for (int i = 0; i < result.Length; i++)
            result[i] = stops.TryGetValue(i, out var id) ? junctions.Locate(id) : localPoints[local++];
        return result;
    }

    private static IReadOnlyList<Vector3> ValidateLine(Vector3[] points)
    {
        if (points.Length < 2) throw new ArgumentException("A route needs at least two positions.", nameof(points));
        foreach (var point in points) JunctionSurvey.ValidatePoint(point);
        for (int i = 1; i < points.Length; i++)
        {
            var step = points[i] - points[i - 1];
            if (new Vector2(step.X, step.Z).LengthSquared() <= MinimumHorizontalSpacing * MinimumHorizontalSpacing)
                throw new ArgumentException("Consecutive landings need distinct horizontal positions.", nameof(points));
        }
        return Array.AsReadOnly(points);
    }
}
