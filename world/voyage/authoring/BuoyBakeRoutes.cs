#if TOOLS
using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

internal sealed record BuoyBakeSignal(string Prefix, string Rgb, int FlashCount, float FlashPeriod)
{
    internal Color Color => Color.FromHtml(Rgb);

    internal void Validate(string id)
    {
        if (string.IsNullOrWhiteSpace(Prefix) || Rgb?.Length != 6 || !Color.HtmlIsValid(Rgb)
            || FlashCount is < 1 or > 2 || !float.IsFinite(FlashPeriod) || FlashPeriod <= 2f)
            throw new InvalidDataException($"Invalid buoy signal for '{id}'.");
    }
}

internal sealed record BuoyBakeOffset(float X, float Z)
{
    internal Vector2 Position => new(X, Z);
}

internal sealed record BuoyBakePort(string Id, string Coast, BuoyBakeOffset Offset, bool RelativeToBerth)
{
    internal BuoyPort Resolve(IReadOnlyDictionary<string, VoyageCoastDefinition> coasts)
    {
        if (!VoyageBuoyLayout.IsToken(Id) || Coast == null || !coasts.TryGetValue(Coast, out var coast)
            || Offset == null || !Offset.Position.IsFinite())
            throw new InvalidDataException($"Invalid buoy route port '{Id}' on coast '{Coast}'.");
        Vector2 berth = new(coast.Mooring.X, coast.Mooring.Z);
        Vector2 origin = RelativeToBerth ? berth : coast.Center;
        return new(Id, coast.Id, origin + Offset.Position, berth);
    }
}

internal sealed record BuoyPort(string Id, string Coast, Vector2 Gate, Vector2 Berth);
internal sealed record BuoyRouteSpec(string Id, string From, string To, BuoyBakeSignal Signal);

internal sealed record BuoyBakeRoutes(BuoyBakePort[] Ports, BuoyBakeSignal Shared, BuoyRouteSpec[] Routes)
{
    internal const string Source = "res://world/voyage/authoring/north_reach_buoy_routes.json";

    internal static BuoyBakeRoutes Read()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        };
        var plan = JsonSerializer.Deserialize<BuoyBakeRoutes>(
            File.ReadAllText(ProjectSettings.GlobalizePath(Source), Encoding.UTF8), options);
        if (plan?.Ports is not { Length: > 1 } || plan.Routes is not { Length: > 0 } || plan.Shared == null)
            throw new InvalidDataException("The buoy plan requires ports, explicit home routes and a shared signal.");
        plan.Shared.Validate(VoyageBuoyLayout.SharedRouteId);
        return plan;
    }

    internal BuoyRoute[] Trace(VoyageChart chart, BuoyBakeWater water)
    {
        var coasts = chart.Coasts.ToDictionary(coast => coast.Id, StringComparer.Ordinal);
        var ports = Ports.Select(port => port.Resolve(coasts)).ToDictionary(port => port.Id, StringComparer.Ordinal);
        var destinations = new HashSet<string>(StringComparer.Ordinal);
        var ids = new HashSet<string>(StringComparer.Ordinal) { VoyageBuoyLayout.SharedRouteId };
        var pathfinder = new BuoyBakePathfinder(chart.Bounds, water.CanCarryLaunch);
        var routes = new List<BuoyRoute>();
        foreach (var route in Routes.OrderBy(route => route.Id, StringComparer.Ordinal))
        {
            if (!VoyageBuoyLayout.IsToken(route.Id) || !ids.Add(route.Id) || route.From == null || route.To == null
                || !ports.TryGetValue(route.From, out BuoyPort from) || !ports.TryGetValue(route.To, out BuoyPort to)
                || from.Coast != chart.HomeBerth.Id || to.Coast == from.Coast || !destinations.Add(to.Coast)
                || route.Signal == null)
                throw new InvalidDataException($"'{route.Id}' must register one distinct route from the home port to another coast.");
            route.Signal.Validate(route.Id);
            routes.Add(new(route.Id, route.Signal, from, to, pathfinder.Find(from.Gate, to.Gate)));
        }
        return routes.ToArray();
    }
}

internal sealed class BuoyRoute
{
    private readonly float[] _distances;
    internal string Id { get; }
    internal BuoyBakeSignal Signal { get; }
    internal BuoyPort From { get; }
    internal BuoyPort To { get; }
    internal Vector2[] Track { get; }
    internal float Length => _distances[^1];

    internal BuoyRoute(string id, BuoyBakeSignal signal, BuoyPort from, BuoyPort to, Vector2[] track)
    {
        Id = id;
        Signal = signal;
        From = from;
        To = to;
        Track = track;
        _distances = new float[track.Length];
        for (int i = 1; i < track.Length; i++) _distances[i] = _distances[i - 1] + track[i - 1].DistanceTo(track[i]);
    }

    internal BuoyStation Station(float distance)
    {
        int edge = 1;
        while (edge < Track.Length - 1 && _distances[edge] < distance) edge++;
        float fraction = (distance - _distances[edge - 1]) / (_distances[edge] - _distances[edge - 1]);
        var direction = (Track[edge] - Track[edge - 1]).Normalized();
        Vector2 position = Track[edge - 1].Lerp(Track[edge], fraction);
        return new(this, distance, position, new(-direction.Y, direction.X));
    }

    internal float DistanceTo(Vector2 point)
    {
        float nearest = float.PositiveInfinity;
        for (int i = 1; i < Track.Length; i++)
            nearest = Mathf.Min(nearest, BuoyBakeWater.DistanceSquared(point, Track[i - 1], Track[i]));
        return Mathf.Sqrt(nearest);
    }

    internal float MinimumDepth(BuoyBakeWater water)
    {
        float depth = float.PositiveInfinity;
        for (int i = 1; i < Track.Length; i++)
            depth = Mathf.Min(depth, water.MinimumLowDepth(Track[i - 1], Track[i], BuoyBakeWater.ChannelHalfWidth));
        return depth;
    }
}

internal sealed record BuoyStation(BuoyRoute Route, float Distance, Vector2 Position, Vector2 Right, int Ordinal = 0);
#endif
