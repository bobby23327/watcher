using Godot;
using System;

internal sealed class LeviathanPlacement
{
    private const int SearchAttempts = 32;
    private const float InauguralHalfArcRad = 70f * Mathf.Pi / 180f;
    private const float InauguralDistanceVariation = 0.15f;
    private const float TravelProbeSpacingMeters = 24f;
    private const int TravelProbeCount = 3;

    private readonly VoyageChart _chart;
    private readonly Func<Vector2, float> _depthAtChart;
    private readonly Rect2[] _shorelineBounds;
    private readonly Rect2[] _obstacleBounds;

    internal LeviathanPlacement(VoyageChart chart, Func<Vector2, float> depthAtChart)
    {
        _chart = chart ?? throw new ArgumentNullException(nameof(chart));
        _depthAtChart = depthAtChart ?? throw new ArgumentNullException(nameof(depthAtChart));
        _shorelineBounds = new Rect2[chart.Shorelines.Length];
        _obstacleBounds = new Rect2[chart.Obstacles.Length];
        for (int i = 0; i < _shorelineBounds.Length; i++)
            _shorelineBounds[i] = ContourBounds(chart.Shorelines[i]);
        for (int i = 0; i < _obstacleBounds.Length; i++)
            _obstacleBounds[i] = chart.Obstacles[i].Bounds;
    }

    internal bool IsWaterSafe(Vector2 chartPos, float minDepthMeters, LeviathanConfig config, out string reason)
    {
        ValidatePosition(chartPos, nameof(chartPos));
        ValidateMinimumDepth(minDepthMeters);
        ArgumentNullException.ThrowIfNull(config);
        config.Validate();
        return IsSafeSite(chartPos, minDepthMeters, config, out reason);
    }

    internal bool TryFindDeepSite(Vector2 anchorChart, float minDistance, float maxDistance, float minDepthMeters,
        float preferredBearingRad, float halfArcRad, LeviathanConfig config, Random random, out Vector2 site)
    {
        ValidatePosition(anchorChart, nameof(anchorChart));
        ValidateMinimumDepth(minDepthMeters);
        ValidateSearchSector(minDistance, maxDistance, preferredBearingRad, halfArcRad);
        ArgumentNullException.ThrowIfNull(random);
        ArgumentNullException.ThrowIfNull(config);
        config.Validate();

        for (int i = 0; i < SearchAttempts; i++)
        {
            float bearing = preferredBearingRad + Range(random, -halfArcRad, halfArcRad);
            float distance = Range(random, minDistance, maxDistance);
            var candidate = anchorChart + Vector2.FromAngle(bearing) * distance;
            if (!IsSafeSite(candidate, minDepthMeters, config, out _)) continue;
            site = candidate;
            return true;
        }
        site = default;
        return false;
    }

    internal bool TryFindInauguralWatchHorizonSite(Vector2 watchChart, Vector2 playerChart, Vector2 playerForward,
        LeviathanConfig config, Random random, out Vector2 site, out Vector2 travelDir)
    {
        ValidatePosition(watchChart, nameof(watchChart));
        ValidatePosition(playerChart, nameof(playerChart));
        ValidatePosition(playerForward, nameof(playerForward));
        ArgumentNullException.ThrowIfNull(random);
        ArgumentNullException.ThrowIfNull(config);
        config.Validate();

        Vector2 forward = InauguralHeading(watchChart, playerChart, playerForward);
        for (int i = 0; i < SearchAttempts; i++)
        {
            float offset = i == 0 ? 0f : Range(random, -InauguralHalfArcRad, InauguralHalfArcRad);
            float distanceScale = i == 0 ? 1f : 1f + Range(random, -InauguralDistanceVariation, InauguralDistanceVariation);
            Vector2 radial = forward.Rotated(offset);
            Vector2 candidate = watchChart + radial * (distanceScale * config.InauguralSightingDistanceMeters);
            if (!WithinInauguralView(candidate - playerChart, forward, config)) continue;
            if (!IsSafeSite(candidate, config.MinWaterDepthMeters, config, out _)) continue;
            if (!TryTravelDirection(candidate, radial, config, random, out travelDir)) continue;
            site = candidate;
            return true;
        }
        site = travelDir = default;
        return false;
    }

    private bool IsSafeSite(Vector2 point, float minDepthMeters, LeviathanConfig config, out string reason)
    {
        if (!_chart.Bounds.HasPoint(point)) reason = "超出海图边界";
        else if (TouchesBerth(point, config.BerthClearanceMeters)) reason = "靠近码头泊位";
        else if (TouchesShoreline(point, config.ShorelineClearanceMeters)) reason = "靠近岛屿岸线";
        else if (TouchesObstacle(point, config.ObstacleClearanceMeters)) reason = "靠近巨构或礁石";
        else
        {
            float depth = _depthAtChart(point);
            if (!float.IsFinite(depth)) reason = "缺少有效水深";
            else if (depth < minDepthMeters) reason = "水深不足";
            else
            {
                reason = string.Empty;
                return true;
            }
        }
        return false;
    }

    private Vector2 InauguralHeading(Vector2 watch, Vector2 player, Vector2 forward)
    {
        if (!forward.IsZeroApprox()) return forward.Normalized();
        Vector2 offshore = player - watch;
        if (!offshore.IsZeroApprox()) return offshore.Normalized();
        return BoatDrive.Forward(_chart.HomeBerth.Yaw);
    }

    private static bool WithinInauguralView(Vector2 fromPlayer, Vector2 forward, LeviathanConfig config)
    {
        float distance = fromPlayer.Length();
        return distance >= config.MaxEncounterDistanceMeters && distance < config.DespawnDistanceMeters &&
            fromPlayer.Dot(forward) >= distance * Mathf.Cos(InauguralHalfArcRad);
    }

    private bool TryTravelDirection(Vector2 site, Vector2 radial, LeviathanConfig config, Random random, out Vector2 direction)
    {
        // A tangential pass presents the beast broadside and carries it away from WATCH.
        Vector2 tangent = new(-radial.Y, radial.X);
        if (random.Next(2) == 0) tangent = -tangent;
        if (HasClearRun(site, tangent, config))
        {
            direction = tangent;
            return true;
        }
        if (HasClearRun(site, -tangent, config))
        {
            direction = -tangent;
            return true;
        }
        direction = default;
        return false;
    }

    private bool HasClearRun(Vector2 site, Vector2 direction, LeviathanConfig config)
    {
        for (int i = 1; i <= TravelProbeCount; i++)
        {
            Vector2 probe = site + direction * (i * TravelProbeSpacingMeters);
            if (!IsSafeSite(probe, config.MinWaterDepthMeters, config, out _)) return false;
        }
        return true;
    }

    private bool TouchesBerth(Vector2 point, float clearance)
    {
        float clearanceSquared = clearance * clearance;
        for (int i = 0; i < _chart.Berths.Count; i++)
        {
            var berth = _chart.Berths[i];
            if (point.DistanceSquaredTo(Xz(berth.Boat)) <= clearanceSquared ||
                point.DistanceSquaredTo(Xz(berth.Land)) <= clearanceSquared) return true;
        }
        return false;
    }

    private bool TouchesShoreline(Vector2 point, float clearance)
    {
        float clearanceSquared = clearance * clearance;
        for (int i = 0; i < _shorelineBounds.Length; i++)
        {
            if (DistanceSquaredToBounds(point, _shorelineBounds[i]) > clearanceSquared) continue;
            if (TouchesContour(point, _chart.Shorelines[i], clearanceSquared)) return true;
        }
        return false;
    }

    private bool TouchesObstacle(Vector2 point, float clearance)
    {
        float clearanceSquared = clearance * clearance;
        for (int i = 0; i < _obstacleBounds.Length; i++)
        {
            if (DistanceSquaredToBounds(point, _obstacleBounds[i]) > clearanceSquared) continue;
            if (_chart.Obstacles[i].DistanceTo(point) <= clearance) return true;
        }
        return false;
    }

    private static bool TouchesContour(Vector2 point, Vector2[] contour, float clearanceSquared)
    {
        // The crossing test reads the chart's managed vertices without copying the polygon to Godot.
        bool inside = false;
        Vector2 from = contour[^1];
        foreach (Vector2 to in contour)
        {
            if (SegmentDistanceSquared(point, from, to) <= clearanceSquared) return true;
            if ((from.Y > point.Y) != (to.Y > point.Y) &&
                point.X < from.X + (to.X - from.X) * (point.Y - from.Y) / (to.Y - from.Y)) inside = !inside;
            from = to;
        }
        return inside;
    }

    private static Rect2 ContourBounds(Vector2[] contour)
    {
        Vector2 min = contour[0], max = min;
        foreach (Vector2 point in contour)
        {
            min = min.Min(point);
            max = max.Max(point);
        }
        return new(min, max - min);
    }

    private static float DistanceSquaredToBounds(Vector2 point, Rect2 bounds) =>
        point.DistanceSquaredTo(point.Clamp(bounds.Position, bounds.End));

    private static float SegmentDistanceSquared(Vector2 point, Vector2 from, Vector2 to)
    {
        Vector2 segment = to - from;
        float lengthSquared = segment.LengthSquared();
        if (lengthSquared == 0f) return point.DistanceSquaredTo(from);
        float t = Mathf.Clamp((point - from).Dot(segment) / lengthSquared, 0f, 1f);
        return point.DistanceSquaredTo(from + segment * t);
    }

    private static void ValidateSearchSector(float minDistance, float maxDistance, float preferredBearingRad, float halfArcRad)
    {
        if (!float.IsFinite(minDistance) || minDistance < 0f) throw new ArgumentOutOfRangeException(nameof(minDistance));
        if (!float.IsFinite(maxDistance) || maxDistance < minDistance) throw new ArgumentOutOfRangeException(nameof(maxDistance));
        if (!float.IsFinite(preferredBearingRad)) throw new ArgumentOutOfRangeException(nameof(preferredBearingRad));
        if (!float.IsFinite(halfArcRad) || halfArcRad is < 0f or > Mathf.Pi) throw new ArgumentOutOfRangeException(nameof(halfArcRad));
    }

    private static void ValidateMinimumDepth(float minDepthMeters)
    {
        if (!float.IsFinite(minDepthMeters) || minDepthMeters < 0f)
            throw new ArgumentOutOfRangeException(nameof(minDepthMeters));
    }

    private static void ValidatePosition(Vector2 point, string parameter)
    {
        if (!point.IsFinite()) throw new ArgumentOutOfRangeException(parameter);
    }

    private static float Range(Random random, float min, float max) => Mathf.Lerp(min, max, random.NextSingle());

    private static Vector2 Xz(Vector3 position) => new(position.X, position.Z);
}
