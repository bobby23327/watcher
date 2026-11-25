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
        var high = MathF.Max(from.Y, to.Y);
        foreach (var area in _approaches)
            if (low > area.AboveElevation && Overlaps(start, end, area)) return true;
        foreach (var fork in _junctions)
            if (low <= fork.Y + _above && high >= fork.Y - _below &&
                DistanceSquared(start, end, new Vector2(fork.X, fork.Z)) < _radius * _radius) return true;
        return false;
    }

    private static bool Overlaps(Vector2 a, Vector2 b, ApproachBounds area)
    {
        var low = Vector2.Min(a, b);
        var high = Vector2.Max(a, b);
        return low.X <= area.Maximum.X && low.Y <= area.Maximum.Y &&
            high.X >= area.Minimum.X && high.Y >= area.Minimum.Y;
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
