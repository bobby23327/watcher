using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static VoyageStructureWaterline;

internal static class BakeVoyageStructureWaterlinesChecks
{
    private const float OpenClearance = 0.5f;
    private const float SolidClearance = 0.5f;
    private const float FractionalElevation = 0.37f;
    private const float ContactTolerance = 0.002f;
    private static readonly float[] TestElevations = [MinimumElevation, 0f, MinimumElevation + (LayerCount - 1) * ElevationStep];

    internal static int Verify(VoyageObstacle obstacle, VoyageStructureWaterline profile)
    {
        string label = $"{obstacle.Kind} variant {obstacle.Variant + 1}";
        foreach (float elevation in TestElevations)
        {
            switch (obstacle.Kind)
            {
                case VoyageObstacleKind.Platform: Platform(profile, elevation, label); break;
                case VoyageObstacleKind.Fortress: Fortress(obstacle.Variant, profile, elevation, label); break;
                case VoyageObstacleKind.Bridge: Bridge(obstacle.Variant, profile, elevation, label); break;
                case VoyageObstacleKind.Dam: Dam(obstacle.Variant, profile, elevation, label); break;
                case VoyageObstacleKind.Wreck: Wreck(obstacle.Variant, profile, elevation, label); break;
                default: throw new ArgumentOutOfRangeException(nameof(obstacle), obstacle.Kind, "Expected a megastructure.");
            }
        }
        if (obstacle.Kind == VoyageObstacleKind.Wreck) Screw(obstacle.Variant, profile, label);
        var rest = new List<VoyageStructureContactPoint>();
        profile.CollectContacts(0f, rest);
        CheckContacts(profile, label);
        return rest.Count;
    }

    private static void Platform(VoyageStructureWaterline profile, float y, string label)
    {
        RequireCentralPassage(profile, y, label);
        foreach (int side in new[] { -1, 1 })
        foreach (int end in new[] { -1, 1 })
            RequireSolid(profile, new(32f * side, 24f * end), y, label);
    }

    private static void Fortress(int variant, VoyageStructureWaterline profile, float y, string label)
    {
        RequireCentralPassage(profile, y, label);
        foreach (Vector2 center in VoyageStructureKit.FortressColumnCenters(variant))
            RequireSolid(profile, center, y, label);
        if (variant == 1) RequireOpen(profile, new(26f, 0f), y, label);
    }

    private static void Bridge(int variant, VoyageStructureWaterline profile, float y, string label)
    {
        foreach (float x in new[] { -92f, 0f, 92f })
        {
            RequireOpen(profile, new(x, 0f), y, label);
            RequireSolid(profile, new(x, -11.6f), y, label);
            RequireSolid(profile, new(x, 11.6f), y, label);
        }
        foreach (float x in new[] { -184f, 184f })
        {
            RequireOpen(profile, new(x, 0f), y, label);
            if (variant == 0) RequireOpen(profile, new(x, 11.6f), y, label);
            else RequireSolid(profile, new(x, 11.6f), y, label);
        }
    }

    private static void Dam(int variant, VoyageStructureWaterline profile, float y, string label)
    {
        float wallX = variant == 0 ? 130f : 195f;
        float wallZ = variant == 0 ? 29f : 35f;
        RequireCentralPassage(profile, y, label);
        RequireOpen(profile, new(wallX, 0f), y, label);
        RequireSolid(profile, new(wallX, wallZ), y, label);
        RequireSolid(profile, new(-wallX, wallZ), y, label);
    }

    private static void RequireCentralPassage(VoyageStructureWaterline profile, float y, string label)
    {
        for (float z = profile.Bounds.Position.Y; z <= profile.Bounds.End.Y; z += CellMeters)
            RequireOpen(profile, new(0f, z), y, label);
    }

    private static void Wreck(int variant, VoyageStructureWaterline profile, float y, string label)
    {
        float solidSide = variant == 0 ? -9f : 9f;
        RequireOpen(profile, new(10f, -solidSide), y, label);
        RequireSolid(profile, new(10f, solidSide), y, label);
    }

    private static void Screw(int variant, VoyageStructureWaterline profile, string label)
    {
        Vector2 hub = variant == 0 ? new(-96f, -3.7f) : new(-107f, 4f);
        float elevation = variant == 0 ? 0f : 2.5f;
        RequireSolid(profile, hub, elevation, label);
    }

    private static void CheckContacts(VoyageStructureWaterline profile, string label)
    {
        var points = new List<VoyageStructureContactPoint>();
        profile.CollectContacts(FractionalElevation, points);
        if (points.Count == 0) throw new InvalidDataException($"{label} lacks waterline contacts.");
        foreach (VoyageStructureContactPoint point in points)
        {
            float distance = profile.DistanceAt(point.Position, FractionalElevation);
            if (MathF.Abs(distance) > ContactTolerance || !Mathf.IsEqualApprox(point.Outward.LengthSquared(), 1f))
                throw new InvalidDataException($"{label} has an invalid contact {point} with signed distance {distance:F4} m.");
        }
        var repeat = new List<VoyageStructureContactPoint>();
        profile.CollectContacts(FractionalElevation, repeat);
        if (!points.SequenceEqual(repeat)) throw new InvalidDataException($"{label} contact sampling is unstable.");
    }

    private static void RequireOpen(VoyageStructureWaterline profile, Vector2 point, float y, string label)
    {
        float distance = profile.DistanceAt(point, y);
        if (distance <= OpenClearance)
            throw new InvalidDataException($"{label} blocks the water at {point}, y={y}: {distance:F3} m.");
    }

    private static void RequireSolid(VoyageStructureWaterline profile, Vector2 point, float y, string label)
    {
        float distance = profile.DistanceAt(point, y);
        if (distance >= -SolidClearance)
            throw new InvalidDataException($"{label} lacks its visible solid at {point}, y={y}: {distance:F3} m.");
    }
}
