using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Watcher.Domain.Routes;

public readonly record struct ApproachBounds(Vector2 Minimum, Vector2 Maximum, float AboveElevation);

public sealed class RailingClearance
{
    private readonly Vector3[] _junctions;
    private readonly ApproachBounds[] _approaches;
    private readonly float _radius;
    private readonly float _above;
    private readonly float _below;

    public RailingClearance(IEnumerable<Vector3> junctions, IEnumerable<ApproachBounds> approaches,
        float radius, float above, float below)
    {
        if (!float.IsFinite(radius) || radius <= 0) throw new ArgumentOutOfRangeException(nameof(radius));
        if (!float.IsFinite(above) || above < 0) throw new ArgumentOutOfRangeException(nameof(above));
        if (!float.IsFinite(below) || below < 0) throw new ArgumentOutOfRangeException(nameof(below));
        ArgumentNullException.ThrowIfNull(junctions);
        ArgumentNullException.ThrowIfNull(approaches);
        _junctions = junctions.ToArray();
        _approaches = approaches.ToArray();
        foreach (var point in _junctions) JunctionSurvey.ValidatePoint(point);
        foreach (var area in _approaches) ValidateBounds(area);
        _radius = radius;
        _above = above;
        _below = below;
    }

    private static void ValidateBounds(ApproachBounds area)
    {
        JunctionSurvey.ValidatePoint(new(area.Minimum, area.AboveElevation));
        JunctionSurvey.ValidatePoint(new(area.Maximum, area.AboveElevation));
        if (area.Minimum.X > area.Maximum.X || area.Minimum.Y > area.Maximum.Y)
            throw new ArgumentException("Approach minimum must not exceed its maximum.", nameof(area));
    }

    public bool IsOpen(Vector3 from, Vector3 to)
    {
        var start = new Vector2(from.X, from.Z);
        var end = new Vector2(to.X, to.Z);
        var low = MathF.Min(from.Y, to.Y);
        foreach (var area in _approaches)
            if (low > area.AboveElevation && IntersectsApproach(start, end, area)) return true;
        foreach (var fork in _junctions)
            if (IntersectsJunction(from, to, start, end, fork)) return true;
        return false;
    }

    private bool IntersectsJunction(Vector3 from, Vector3 to, Vector2 start, Vector2 end, Vector3 fork)
    {
        double enters = 0, exits = 1;
        if (!ClipAxis(from.Y, to.Y, fork.Y - _below, fork.Y + _above, ref enters, ref exits)) return false;
        var clippedStart = Vector2.Lerp(start, end, (float)enters);
        var clippedEnd = Vector2.Lerp(start, end, (float)exits);
        return DistanceSquared(clippedStart, clippedEnd, new(fork.X, fork.Z)) < _radius * _radius;
    }

    private static bool IntersectsApproach(Vector2 start, Vector2 end, ApproachBounds area)
    {
        double enters = 0, exits = 1;
        return ClipAxis(start.X, end.X, area.Minimum.X, area.Maximum.X, ref enters, ref exits)
            && ClipAxis(start.Y, end.Y, area.Minimum.Y, area.Maximum.Y, ref enters, ref exits);
    }

    private static bool ClipAxis(double start, double end, double minimum, double maximum, ref double enters, ref double exits)
    {
        double run = end - start;
        if (run == 0) return start >= minimum && start <= maximum;
        double lowerCrossing = (minimum - start) / run;
        double upperCrossing = (maximum - start) / run;
        enters = Math.Max(enters, Math.Min(lowerCrossing, upperCrossing));
        exits = Math.Min(exits, Math.Max(lowerCrossing, upperCrossing));
        return enters <= exits;
    }

    private static float DistanceSquared(Vector2 a, Vector2 b, Vector2 p)
    {
        var run = b - a;
        var length = run.LengthSquared();
        if (length == 0) return Vector2.DistanceSquared(a, p);
        float fraction = Math.Clamp(Vector2.Dot(p - a, run) / length, 0, 1);
        return Vector2.DistanceSquared(p, a + fraction * run);
    }
}
