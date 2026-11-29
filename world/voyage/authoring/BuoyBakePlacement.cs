#if TOOLS
using Godot;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

internal sealed record BakedBuoy(VoyageBuoyPlacement Mark, BuoyStation[] Stations, float Radius, float MinimumLowDepth,
    string Role, Vector2? Hazard = null);

internal sealed class BuoyBakePlacement(BuoyBakeWater water, BuoyRoute[] routes, BuoyBakeSignal shared)
{
    internal const float MinimumInterval = 250f;
    internal const float MaximumInterval = 400f;
    internal const float MinimumOffset = 40f;
    internal const float MaximumOffset = 100f;
    internal const float LongRoute = 1000f;
    internal const float SwingRadius = 17f;
    private const float TargetInterval = 320f;
    private const float MaximumStaggeredInterval = 365f;
    private const float SharedStationReach = 80f;
    private const float SharedReachAlignment = 0.95f;
    private const float MinimumSparDepth = 4.6f * VoyageBuoyPlacement.ModelScale;
    private const float ShoalWarningDepth = 8f;
    private const float TurnDegrees = 40f;
    private const float ProtectedHarborHalfWidth = 5f;
    private const float MooringTurnRadius = 8f;
    private const float MinimumBellDepth = 1.6f * VoyageBuoyPlacement.ModelScale;
    private const float MinimumMooringDepth = 1.25f * VoyageBuoyPlacement.ModelScale;
    private static readonly float[] Stagger = [54f, 72f, 58f, 80f, 64f];
    private static readonly float[] LampOffsets = [60f, 72f, 52f, 82f, 46f, 94f, MinimumOffset, MaximumOffset];
    private static readonly float[] MooringOffsets = [86f, 96f, 76f, 64f, 54f];
    private static readonly float[] ApproachSparOffsets = [14f, 18f, 22f, 26f, 30f, 36f, 42f];
    private readonly List<BakedBuoy> _marks = [];

    internal BakedBuoy[] Build()
    {
        var stations = routes.SelectMany(Stations).ToList();
        foreach (var route in routes) PlaceApproachSpar(route, stations);
        foreach (var route in routes) PlaceBendSpars(route);
        foreach (var route in routes)
            if (route.Length > LongRoute) PlaceMooring(route);
        int sharedOrdinal = 0;
        foreach (var group in GroupStations(stations))
            PlaceLamp(group, group.Length == 1 ? group[0].Ordinal : ++sharedOrdinal);
        foreach (var route in routes) VerifyChain(route);
        return _marks.OrderBy(snapshot => snapshot.Mark.Id, StringComparer.Ordinal).ToArray();
    }

    internal static BuoyStation[] Stations(BuoyRoute route)
    {
        if (route.Length < MinimumInterval) return [route.Station(route.Length * 0.5f) with { Ordinal = 1 }];
        int intervals = Mathf.Clamp(Mathf.RoundToInt(route.Length / TargetInterval), 1,
            Mathf.FloorToInt(route.Length / MinimumInterval));
        float span = Mathf.Min(route.Length, intervals * MaximumStaggeredInterval);
        float margin = (route.Length - span) * 0.5f;
        return Enumerable.Range(0, intervals + 1)
            .Select(i => route.Station(margin + span * i / intervals) with { Ordinal = i + 1 }).ToArray();
    }

    internal static IEnumerable<BuoyStation[]> GroupStations(List<BuoyStation> stations)
    {
        var groups = new List<List<BuoyStation>>();
        foreach (var station in stations)
        {
            var group = groups.Find(group => group.All(other => SharesWater(station, other)));
            if (group == null) groups.Add([station]);
            else group.Add(station);
        }
        return groups.Select(group => group.ToArray());
    }

    private static bool SharesWater(BuoyStation station, BuoyStation other)
    {
        if (station.Route == other.Route) return false;
        float distance = station.Position.DistanceTo(other.Position);
        if (distance <= BuoyBakeWater.ChannelHalfWidth) return true;
        return distance <= SharedStationReach && station.Right.Dot(other.Right) >= SharedReachAlignment
            && station.Route.DistanceTo(other.Position) <= BuoyBakeWater.ChannelHalfWidth
            && other.Route.DistanceTo(station.Position) <= BuoyBakeWater.ChannelHalfWidth;
    }

    private void PlaceLamp(BuoyStation[] group, int ordinal)
    {
        var station = group[0];
        bool common = group.Length > 1;
        string routeId = common ? VoyageBuoyLayout.SharedRouteId : station.Route.Id;
        var signal = common ? shared : station.Route.Signal;
        string serial = Serial(ordinal);
        var direction = station.Right * (station.Ordinal % 2 == 1 ? 1f : -1f);
        float preferred = Stagger[(station.Ordinal - 1) % Stagger.Length];
        var candidates = FromStation(station.Position, direction, [preferred, ..LampOffsets]);
        var selected = SelectAnchor(candidates.Where(point => group.All(member => Staggered(member, point))),
            VoyageBuoyKind.BellLight, MinimumBellDepth, $"{routeId}-{serial}");
        Add(selected, VoyageBuoyKind.BellLight, $"{routeId}-{serial}", $"{signal.Prefix} {serial}", routeId, signal,
            station.Position, group, common ? "Common approach" : "Channel reference");
    }

    private static bool Staggered(BuoyStation station, Vector2 point) =>
        station.Route.DistanceTo(point) >= MinimumOffset - 0.01f
        && station.Position.DistanceTo(point) <= MaximumOffset + 0.01f;

    private void PlaceMooring(BuoyRoute route)
    {
        string id = $"{route.Id}-mooring";
        foreach (float fraction in (float[])[0.55f, 0.45f, 0.6f, 0.4f, 0.5f])
        {
            var station = route.Station(route.Length * fraction);
            Vector2 outward = AwayFromOtherRoutes(station);
            foreach (var point in FromStation(station.Position, outward, MooringOffsets))
            {
                if (!Staggered(station, point)) continue;
                float depth = Clearance(point, VoyageBuoyKind.MooringDrum);
                if (depth < Mathf.Max(MinimumMooringDepth, BuoyBakeWater.LaunchWaterDepth)
                    || water.MinimumLowDepth(station.Position, point, MooringTurnRadius) < BuoyBakeWater.LaunchWaterDepth
                    || CrossesMark(station.Position, point, MooringTurnRadius)) continue;
                Add((point, depth), VoyageBuoyKind.MooringDrum, id, $"{route.Signal.Prefix} MOOR", route.Id, route.Signal,
                    station.Position, [], "Temporary mooring", station.Position);
                return;
            }
        }
        throw new InvalidDataException($"No mid-route mooring with access and {SwingRadius} m swing room for '{route.Id}'.");
    }

    private Vector2 AwayFromOtherRoutes(BuoyStation station)
    {
        var right = station.Position + station.Right * MaximumOffset;
        var left = station.Position - station.Right * MaximumOffset;
        var others = routes.Where(route => route != station.Route).ToArray();
        return others.Length == 0 || others.Min(route => route.DistanceTo(right)) >= others.Min(route => route.DistanceTo(left))
            ? station.Right : -station.Right;
    }

    private void PlaceApproachSpar(BuoyRoute route, List<BuoyStation> stations)
    {
        var inbound = route.To.Berth - route.To.Gate;
        if (inbound.IsZeroApprox()) return;
        float turn = OpeningAngle(route.Track[^1] - route.Track[^2], inbound);
        if (turn >= TurnDegrees)
        {
            var gateStation = stations.Find(station => station.Route == route && station.Position.IsEqualApprox(route.To.Gate));
            bool replace = gateStation != null && route.Length / (gateStation.Ordinal - 1) + inbound.Length() <= MaximumInterval;
            PlaceSpar(route, route.To.Gate, inbound, "turn", $"Approach turn ({turn:0} degrees)", replace ? [gateStation] : []);
            if (replace) stations.Remove(gateStation);
            return;
        }
        Vector2? shoal = FindApproachShoal(route.To);
        if (shoal is Vector2 site)
            PlaceSpar(route, site, inbound, "shoal", "Shallow approach threshold", []);
    }

    private Vector2? FindApproachShoal(BuoyPort port)
    {
        Vector2 approach = port.Berth - port.Gate;
        int samples = Mathf.CeilToInt(approach.Length());
        for (int i = 0; i < samples; i++)
        {
            Vector2 point = port.Gate + approach * ((float)i / samples);
            float depth = water.MinimumLowDepth(point, point, 0.5f);
            if (depth <= ShoalWarningDepth) return point;
        }
        return null;
    }

    private void PlaceBendSpars(BuoyRoute route)
    {
        for (int i = 1; i < route.Track.Length - 1; i++)
        {
            var outbound = route.Track[i + 1] - route.Track[i];
            float turn = OpeningAngle(route.Track[i] - route.Track[i - 1], outbound);
            if (turn >= TurnDegrees)
                PlaceSpar(route, route.Track[i], outbound, $"bend-{Serial(i)}", $"Open-water bend ({turn:0} degrees)", []);
        }
    }

    private void PlaceSpar(BuoyRoute route, Vector2 hazard, Vector2 track, string suffix, string role, BuoyStation[] replaces)
    {
        string id = $"{route.Id}-{suffix}";
        var normal = new Vector2(-track.Y, track.X).Normalized();
        var candidates = FromStation(hazard, normal, ApproachSparOffsets);
        var selected = SelectAnchor(candidates.OrderBy(water.MeanDepth), VoyageBuoyKind.WhistleSpar, MinimumSparDepth, id);
        Add(selected, VoyageBuoyKind.WhistleSpar, id, $"{route.Signal.Prefix} {suffix.ToUpperInvariant()}", route.Id, route.Signal,
            hazard, replaces, role, hazard);
    }

    private static float OpeningAngle(Vector2 first, Vector2 second) =>
        Mathf.Abs(Mathf.RadToDeg(first.AngleTo(second)));

    private static IEnumerable<Vector2> FromStation(Vector2 center, Vector2 direction, float[] offsets)
    {
        foreach (float offset in offsets)
        {
            yield return center + direction * offset;
            yield return center - direction * offset;
        }
        const int Directions = 16;
        for (int i = 1; i < Directions / 2; i++)
            foreach (float offset in offsets)
            {
                yield return center + direction.Rotated(i * Mathf.Tau / Directions) * offset;
                yield return center + direction.Rotated(-i * Mathf.Tau / Directions) * offset;
            }
    }

    private (Vector2 Anchor, float Depth) SelectAnchor(IEnumerable<Vector2> candidates, VoyageBuoyKind kind,
        float requiredDepth, string id)
    {
        foreach (var point in candidates)
        {
            float depth = Clearance(point, kind);
            if (depth >= requiredDepth) return (point, depth);
        }
        throw new InvalidDataException($"No {kind} anchor with {requiredDepth:G9} m low-water clearance for '{id}'.");
    }

    private float Clearance(Vector2 point, VoyageBuoyKind kind)
    {
        float radius = Envelope(kind);
        foreach (var route in routes)
        {
            if (route.DistanceTo(point) <= BuoyBakeWater.ChannelHalfWidth + radius)
                return float.NegativeInfinity;
            float harbor = ProtectedHarborHalfWidth + radius;
            if (BuoyBakeWater.DistanceSquared(point, route.To.Gate, route.To.Berth) <= harbor * harbor
                || BuoyBakeWater.DistanceSquared(point, route.From.Gate, route.From.Berth) <= harbor * harbor)
                return float.NegativeInfinity;
        }
        if (CrossesMark(point, point, radius)) return float.NegativeInfinity;
        return water.MinimumLowDepth(point, point, radius);
    }

    private bool CrossesMark(Vector2 start, Vector2 end, float radius) =>
        _marks.Any(mark => BuoyBakeWater.DistanceSquared(mark.Mark.Anchor, start, end)
            <= (mark.Radius + radius) * (mark.Radius + radius)
            || (mark.Mark.Kind == VoyageBuoyKind.MooringDrum && mark.Hazard is Vector2 access
                && BuoyBakeWater.DistanceSquared(end, access, mark.Mark.Anchor)
                <= (radius + MooringTurnRadius) * (radius + MooringTurnRadius)));

    private void Add((Vector2 Anchor, float Depth) site, VoyageBuoyKind kind, string id, string label,
        string routeId, BuoyBakeSignal signal, Vector2 reference, BuoyStation[] stations, string role, Vector2? hazard = null)
    {
        Vector2 forward = reference - site.Anchor;
        var mark = new VoyageBuoyPlacement
        {
            Id = id, RouteId = routeId, Kind = kind, Anchor = site.Anchor,
            Heading = Mathf.Atan2(-forward.X, -forward.Y), DriftRadius = Drift(kind), Depth = water.MeanDepth(site.Anchor),
            VariantSeed = BinaryPrimitives.ReadInt32LittleEndian(SHA256.HashData(Encoding.UTF8.GetBytes(id))) & int.MaxValue,
            Label = label, SignalColor = signal.Color, FlashCount = kind == VoyageBuoyKind.BellLight ? signal.FlashCount : 0,
            FlashPeriod = kind == VoyageBuoyKind.BellLight ? signal.FlashPeriod : 0f,
        };
        _marks.Add(new(mark, stations, Envelope(kind), site.Depth, role, hazard));
    }

    private void VerifyChain(BuoyRoute route)
    {
        var stations = _marks.SelectMany(mark => mark.Stations.Select(station => (mark.Mark, Station: station)))
            .Where(item => item.Station.Route == route).OrderBy(item => item.Station.Distance).ToArray();
        for (int i = 1; i < stations.Length; i++)
        {
            float gap = stations[i].Station.Distance - stations[i - 1].Station.Distance;
            if (gap < MinimumInterval - 0.01f || gap > MaximumInterval + 0.01f)
                throw new InvalidDataException($"Invalid {gap:G9} m buoy chain interval on '{route.Id}'.");
        }
        float nightGap = LongestNightGap(route, _marks);
        if (nightGap > MaximumInterval + 0.01f)
            throw new InvalidDataException($"'{route.Id}' has a {nightGap:G9} m gap between night references.");
    }

    internal static float LongestNightGap(BuoyRoute route, IEnumerable<BakedBuoy> marks)
    {
        var lights = marks.Where(item => item.Mark.Kind == VoyageBuoyKind.BellLight)
            .SelectMany(item => item.Stations.Select(station => (item.Mark, Station: station)))
            .Where(item => item.Station.Route == route).OrderBy(item => item.Station.Distance).ToArray();
        if (lights.Length == 0) throw new InvalidDataException($"'{route.Id}' has no night reference.");
        float nightGap = Mathf.Max(route.From.Berth.DistanceTo(lights[0].Mark.Anchor), route.To.Berth.DistanceTo(lights[^1].Mark.Anchor));
        nightGap = Mathf.Max(nightGap, route.From.Berth.DistanceTo(route.From.Gate) + lights[0].Station.Distance);
        nightGap = Mathf.Max(nightGap, route.Length - lights[^1].Station.Distance + route.To.Gate.DistanceTo(route.To.Berth));
        for (int i = 1; i < lights.Length; i++)
            nightGap = Mathf.Max(nightGap, Mathf.Max(lights[i].Station.Distance - lights[i - 1].Station.Distance,
                lights[i].Mark.Anchor.DistanceTo(lights[i - 1].Mark.Anchor)));
        return nightGap;
    }

    private static float Envelope(VoyageBuoyKind kind) => kind switch
    {
        VoyageBuoyKind.BellLight => Drift(kind) + 1.4f * VoyageBuoyPlacement.ModelScale,
        VoyageBuoyKind.WhistleSpar => Drift(kind) + VoyageBuoyPlacement.ModelScale,
        VoyageBuoyKind.MooringDrum => SwingRadius,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private static float Drift(VoyageBuoyKind kind) => kind switch
    {
        VoyageBuoyKind.BellLight => 1.35f,
        VoyageBuoyKind.WhistleSpar => 0.75f,
        VoyageBuoyKind.MooringDrum => 1f,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private static string Serial(int i) => i.ToString("00", System.Globalization.CultureInfo.InvariantCulture);
}
#endif
