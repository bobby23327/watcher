#if TOOLS
using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

internal enum ObstacleRejection
{
    None,
    ChartEdge,
    MacroCellOccupied,
    Coast,
    Channel,
    Berth,
    BuoyActivity,
    Neighbor,
    OffshoreSeparation,
    LandmarkSightline,
    OffRidge,
}

internal sealed record ObstacleBakeSite(VoyageObstacle Obstacle)
{
    // Covers the displaced 100 m magnetic source and the displaced 105 m blowhole warning.
    private const float HazardExclusion = 120f;

    internal Vector2[] Outline { get; } = ObstacleBakeGeometry.Outline(Obstacle);
    internal float Protection { get; } = Obstacle.Kind switch
    {
        VoyageObstacleKind.Platform or VoyageObstacleKind.Fortress => 280f,
        VoyageObstacleKind.Bridge => 350f,
        VoyageObstacleKind.Dam => 400f,
        VoyageObstacleKind.Wreck => 250f,
        _ => 0f,
    };
    internal float Influence { get; } = Obstacle.Kind switch
    {
        VoyageObstacleKind.Magnetite or VoyageObstacleKind.Blowhole => HazardExclusion,
        _ => 0f,
    };

    internal Rect2 Envelope
    {
        get
        {
            Rect2 area = Obstacle.Bounds.Grow(Protection);
            if (Influence == 0f) return area;
            var half = Vector2.One * Influence;
            return area.Merge(new(Obstacle.Center - half, half * 2f));
        }
    }
}

internal readonly record struct ObstacleObservation(Vector2 Station, float Range, float Bearing);

internal sealed class ObstacleBakeNavigation
{
    internal const float OffshoreSeparation = 1300f;
    internal const float LandmarkApproach = 600f;
    private const float LandmarkRange = 1300f;
    private const float LandmarkBearing = 65f;
    private const int ObservationIntervals = 32;

    private readonly Vector2[][] _coastalAreas;
    private readonly Channel[] _channels;
    internal VoyageChart Chart { get; }
    internal BuoyBakeWater Water { get; }
    internal BuoyRoute[] Routes { get; }
    internal BakedBuoy[] Buoys { get; }

    internal ObstacleBakeNavigation(VoyageChart chart, BuoyBakeWater water, BuoyRoute[] routes, BakedBuoy[] buoys)
    {
        Chart = chart;
        Water = water;
        Routes = routes;
        Buoys = buoys;
        _coastalAreas = chart.Coasts.Select(coast => ObstacleBakeGeometry.Outline(coast.CoastalBounds)).ToArray();
        _channels = Channels(routes, buoys).ToArray();
        foreach (var route in routes)
            if (route.MinimumDepth(water) < BuoyBakeWater.LaunchWaterDepth)
                throw new InvalidDataException($"'{route.Id}' has insufficient low-water clearance.");
    }

    private static IEnumerable<Channel> Channels(BuoyRoute[] routes, BakedBuoy[] buoys)
    {
        foreach (var route in routes)
        {
            for (int i = 1; i < route.Track.Length; i++)
                yield return new(route.Track[i - 1], route.Track[i], BuoyBakeWater.ChannelHalfWidth, ObstacleRejection.Channel);
            yield return new(route.From.Berth, route.From.Gate, BuoyBakeWater.ChannelHalfWidth, ObstacleRejection.Berth);
            yield return new(route.To.Gate, route.To.Berth, BuoyBakeWater.ChannelHalfWidth, ObstacleRejection.Berth);
        }
        foreach (var item in buoys)
        {
            var anchor = item.Mark.Anchor;
            yield return new(anchor, anchor, item.Radius, ObstacleRejection.BuoyActivity);
            if (item.Mark.Kind == VoyageBuoyKind.MooringDrum && item.Hazard is Vector2 access)
                yield return new(anchor, access, item.Radius, ObstacleRejection.BuoyActivity);
        }
    }

    internal ObstacleRejection Check(ObstacleBakeSite site, IReadOnlyList<ObstacleBakeSite> placed)
    {
        if (!Chart.Bounds.Encloses(site.Envelope)) return ObstacleRejection.ChartEdge;
        foreach (var area in _coastalAreas)
            if (TouchesArea(site, area)) return ObstacleRejection.Coast;
        foreach (var channel in _channels)
            if (channel.Touches(site)) return channel.Reason;
        foreach (var other in placed)
            if (Touches(site, other)) return ObstacleRejection.Neighbor;
        return ObstacleRejection.None;
    }

    internal static bool Touches(ObstacleBakeSite first, ObstacleBakeSite second)
    {
        // A wide footprint can cross its owning cell's boundary. Test every intersecting envelope.
        if (!first.Envelope.Intersects(second.Envelope, includeBorders: true)) return false;
        float margin = first.Protection + second.Protection;
        if (ObstacleBakeGeometry.DistanceSquared(first.Outline, second.Outline) <= margin * margin) return true;
        if (first.Influence > 0f && second.Obstacle.DistanceTo(first.Obstacle.Center) <= first.Influence + second.Protection)
            return true;
        if (second.Influence > 0f && first.Obstacle.DistanceTo(second.Obstacle.Center) <= second.Influence + first.Protection)
            return true;
        float combinedInfluence = first.Influence + second.Influence;
        return first.Influence > 0f && second.Influence > 0f
            && first.Obstacle.Center.DistanceSquaredTo(second.Obstacle.Center) <= combinedInfluence * combinedInfluence;
    }

    private static bool TouchesArea(ObstacleBakeSite site, Vector2[] area)
    {
        if (ObstacleBakeGeometry.DistanceSquared(site.Outline, area) <= site.Protection * site.Protection) return true;
        return site.Influence > 0f
            && ObstacleBakeGeometry.DistanceSquared(area, site.Obstacle.Center, site.Obstacle.Center) <= site.Influence * site.Influence;
    }

    internal static float DistanceToTrack(ObstacleBakeSite site, BuoyRoute route)
    {
        float distance = float.PositiveInfinity;
        for (int i = 1; i < route.Track.Length; i++)
            distance = Mathf.Min(distance, ObstacleBakeGeometry.DistanceSquared(site.Outline, route.Track[i - 1], route.Track[i]));
        return Mathf.Sqrt(distance);
    }

    internal ObstacleObservation? Observe(ObstacleBakeSite site, BuoyRoute route)
    {
        if (DistanceToTrack(site, route) > LandmarkApproach) return null;
        ObstacleObservation? observation = null;
        for (int i = 0; i <= ObservationIntervals; i++)
        {
            var station = route.Station(route.Length * i / ObservationIntervals);
            var heading = new Vector2(station.Right.Y, -station.Right.X);
            Vector2 sightline = site.Obstacle.Center - station.Position;
            float range = sightline.Length();
            float bearing = Mathf.RadToDeg(heading.AngleTo(sightline));
            if (range > LandmarkRange || Mathf.Abs(bearing) > LandmarkBearing || range >= observation?.Range) continue;
            if (!Chart.Shorelines.Any(shore => ObstacleBakeGeometry.DistanceSquared(shore, station.Position, site.Obstacle.Center) == 0f))
                observation = new(station.Position, range, bearing);
        }
        return observation;
    }

    internal readonly record struct Channel(Vector2 Start, Vector2 End, float Radius, ObstacleRejection Reason)
    {
        internal bool Touches(ObstacleBakeSite site)
        {
            float margin = Radius + site.Protection;
            if (ObstacleBakeGeometry.DistanceSquared(site.Outline, Start, End) <= margin * margin) return true;
            float influence = Radius + site.Influence;
            return site.Influence > 0f && BuoyBakeWater.DistanceSquared(site.Obstacle.Center, Start, End) <= influence * influence;
        }
    }
}
#endif
