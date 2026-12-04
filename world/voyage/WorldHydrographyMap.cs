using Godot;
using System.Collections.Generic;
using System.IO;

[GlobalClass]
public partial class WorldHydrographyMap : Resource
{
    private const float SoundingShoulderMeters = 140f;
    private const float DeepWaterThreshold = 60f;
    private const SeaHabitat KnownHabitats = SeaHabitat.Kelp | SeaHabitat.Driftwood | SeaHabitat.Container |
        SeaHabitat.Canister | SeaHabitat.Fog | SeaHabitat.Ice | SeaHabitat.Whale | SeaHabitat.Seal | SeaHabitat.Bioluminescence;

    [Export] public WorldHydrographyArea[] Areas { get; set; } = [];
    [Export] public WorldSurfaceCurrentBand[] SurfaceCurrents { get; set; } = [];

    internal void Validate(Rect2 chart)
    {
        if (Areas.Length == 0) throw new InvalidDataException("The hydrography map requires authored sea areas.");
        var ids = new HashSet<string>(System.StringComparer.Ordinal);
        foreach (var area in Areas)
        {
            if (area == null || !VoyageBuoyLayout.IsToken(area.Id) || !ids.Add(area.Id))
                throw new InvalidDataException("Each hydrography area requires a unique, stable identifier.");
            ValidateArea(area, chart);
        }
    }

    private static void ValidateArea(WorldHydrographyArea area, Rect2 chart)
    {
        if (!area.Bounds.Position.IsFinite() || !area.Bounds.Size.IsFinite() || area.Bounds.Size.X <= 0 ||
            area.Bounds.Size.Y <= 0 || !chart.Encloses(area.Bounds))
            throw new InvalidDataException($"Hydrography area '{area.Id}' has invalid chart bounds.");
        if (area.Habitat == SeaHabitat.None || (area.Habitat & ~KnownHabitats) != 0 || !area.Transport.IsFinite() ||
            !float.IsFinite(area.Density) || area.Density is <= 0 or > 1)
            throw new InvalidDataException($"Hydrography area '{area.Id}' has invalid habitat or transport settings.");
        bool whale = (area.Habitat & SeaHabitat.Whale) != 0;
        if (!float.IsFinite(area.DepthMeters) || (whale ? area.DepthMeters <= DeepWaterThreshold : area.DepthMeters != 0))
            throw new InvalidDataException($"Hydrography area '{area.Id}' has an invalid sounding.");
    }

    internal float DeepSounding(Vector2 at)
    {
        foreach (var area in Areas)
        {
            if (area.DepthMeters == 0f || !area.Bounds.HasPoint(at)) continue;
            Vector2 edge = (at - area.Bounds.Position).Min(area.Bounds.End - at);
            float shoulder = Mathf.SmoothStep(0f, SoundingShoulderMeters, Mathf.Min(edge.X, edge.Y));
            return Mathf.Lerp(CoastalBathymetry.OffshoreDepthM, area.DepthMeters, shoulder);
        }
        return float.PositiveInfinity;
    }
}
