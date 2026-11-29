using Godot;
using System;
using System.Collections.Generic;
using System.IO;

internal sealed partial class StormFlotsamManager
{
    private const float CellMargin = 32f;
    private const int MinimumCandidates = 6;
    private const int CandidateVariation = 5;
    private const int CanisterAttempts = 64;
    private const float Spacing = 32f;

    private Site[] GenerateCell(Vector2I cell)
    {
        ulong state = CellSeed(cell);
        int count = MinimumCandidates + (int)(OffshoreSeed.Next(ref state) % CandidateVariation);
        var sites = new List<Site>(GroupsPerCell);
        if (_canister.Id != 0 && VoyageChartIndex.Cell(_canister.Anchor) == cell) sites.Add(_canister);
        bool container = false;
        bool flank = false;
        for (int n = 0; n < count && sites.Count < GroupsPerCell; n++)
        {
            ulong id = OffshoreSeed.Next(ref state);
            if (!TryCandidate(cell, id, sites, container, flank, out var site)) continue;
            container |= site.Kind == FlotsamKind.Container;
            flank |= site.Area.Id == "kittiwake-east-flank";
            sites.Add(site);
        }
        return sites.ToArray();
    }

    private bool TryCandidate(Vector2I cell, ulong id, List<Site> sites, bool container, bool flank, out Site site)
    {
        ulong random = id;
        site = default;
        var kind = PickKind(OffshoreSeed.Unit(ref random));
        if (kind == FlotsamKind.Container && container) return false;
        Vector2 at = SampleCell(cell, ref random);
        if (!_placement.TryArea(HabitatFor(kind), at, out var area)) return false;
        if (flank && area.Id == "kittiwake-east-flank") return false;
        at = GatherAlongFlow(at, cell, area);
        if (OffshoreSeed.Unit(ref random) > area.Density || !FarEnough(at, sites)) return false;
        float radius = RadiusFor(kind, OffshoreSeed.Unit(ref random));
        if (!_placement.CanDrift(area, at, radius)) return false;
        site = MakeSite(id, kind, at, radius, area, ref random);
        return true;
    }

    private Site FindCanister()
    {
        ulong random = OffshoreSeed.Mix(_seed ^ (uint)_cycle ^ 0x468ca712526414f9UL);
        var areas = _placement.Areas;
        for (int i = 0; i < CanisterAttempts; i++)
        {
            var area = areas[(int)(OffshoreSeed.Next(ref random) % (ulong)areas.Count)];
            if ((area.Habitat & SeaHabitat.Canister) == 0 || area.Id == "kittiwake-east-flank") continue;
            Vector2 at = SampleArea(area.Bounds.Grow(-CellMargin), ref random);
            float radius = RadiusFor(FlotsamKind.Canister, OffshoreSeed.Unit(ref random));
            if (!_placement.CanDrift(area, at, radius)) continue;
            return MakeSite(OffshoreSeed.Next(ref random), FlotsamKind.Canister, at, radius, area, ref random);
        }
        throw new InvalidDataException("The offshore chart has no clear canister site.");
    }

    private ulong CellSeed(Vector2I cell) =>
        OffshoreSeed.Mix(_seed ^ OffshoreSeed.Mix((uint)cell.X | ((ulong)(uint)cell.Y << 32)) ^ OffshoreSeed.Mix((uint)_cycle));

    private static Vector2 SampleCell(Vector2I cell, ref ulong random) => SampleArea(CellBounds(cell).Grow(-CellMargin), ref random);
    private static Rect2 CellBounds(Vector2I cell) => new((Vector2)cell * VoyageChart.SectorMeters, Vector2.One * VoyageChart.SectorMeters);

    private static Vector2 SampleArea(Rect2 area, ref ulong random) =>
        area.Position + new Vector2(OffshoreSeed.Unit(ref random), OffshoreSeed.Unit(ref random)) * area.Size;

    private static Vector2 GatherAlongFlow(Vector2 at, Vector2I cell, WorldHydrographyArea area)
    {
        var perpendicular = area.Transport.Orthogonal().Normalized();
        float offset = (area.Bounds.GetCenter() - at).Dot(perpendicular);
        Vector2 gathered = at + perpendicular * Mathf.Clamp(offset * 0.13f, -34f, 34f);
        return CellBounds(cell).Grow(-CellMargin).HasPoint(gathered) && area.Bounds.HasPoint(gathered) ? gathered : at;
    }

    private static bool FarEnough(Vector2 at, List<Site> sites)
    {
        foreach (var site in sites)
            if (site.Anchor.DistanceSquaredTo(at) < Spacing * Spacing) return false;
        return true;
    }

    private static FlotsamKind PickKind(float roll) =>
        roll < 0.44f ? FlotsamKind.Kelp : roll < 0.81f ? FlotsamKind.Driftwood : FlotsamKind.Container;

    private static SeaHabitat HabitatFor(FlotsamKind kind) => kind switch
    {
        FlotsamKind.Kelp => SeaHabitat.Kelp,
        FlotsamKind.Driftwood => SeaHabitat.Driftwood,
        FlotsamKind.Container => SeaHabitat.Container,
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private static float RadiusFor(FlotsamKind kind, float value) => kind switch
    {
        FlotsamKind.Kelp => Mathf.Lerp(20f, 45f, value),
        FlotsamKind.Driftwood => Mathf.Lerp(0.9f, 1.65f, value),
        FlotsamKind.Container => Mathf.Lerp(1.15f, 1.55f, value),
        FlotsamKind.Canister => Mathf.Lerp(0.28f, 0.45f, value),
        _ => throw new ArgumentOutOfRangeException(nameof(kind)),
    };

    private static Site MakeSite(ulong id, FlotsamKind kind, Vector2 at, float radius, WorldHydrographyArea area, ref ulong random) =>
        new(id == 0 ? 1 : id, kind, at, radius, OffshoreSeed.Unit(ref random) * Mathf.Tau, SitePhase(id), area);

    private static float SitePhase(ulong id) => OffshoreSeed.Unit(ref id) * Mathf.Tau;
}
