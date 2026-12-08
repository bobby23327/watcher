using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using Watcher.Domain.Voyage;

internal sealed class VoyageOffshoreRiseCoast : IDisposable
{
    internal static readonly StringName ZonesUniform = "voyage_rise_zones";
    internal static readonly StringName ZoneCountUniform = "voyage_rise_zone_count";
    internal static readonly StringName ProfileUniform = "voyage_rise_profile";
    internal static readonly string[] ShaderInputs = ["voyage_rise_zones", "voyage_rise_zone_count", "voyage_rise_profile"];

    private readonly OffshoreRiseField _field;
    private ImageTexture _texture;

    internal VoyageOffshoreRiseCoast(VoyageChartDefinition chart)
    {
        ArgumentNullException.ThrowIfNull(chart);
        if (chart.Coasts.Length == 0) throw new InvalidDataException("Voyage offshore rise requires chart coasts.");
        var zones = new List<OffshoreRiseZone>(chart.Coasts.Length + 12);
        foreach (var coast in chart.Coasts)
        {
            if (coast == null) throw new InvalidDataException("Missing coast definition in voyage chart.");
            AddIslandZones(zones, coast);
        }
        if (chart.ObstacleLayout?.Placements != null)
        {
            foreach (var placement in chart.ObstacleLayout.Placements)
            {
                if (placement == null) throw new InvalidDataException("Missing obstacle placement in voyage chart.");
                var obstacle = placement.Resolve(chart.Bounds);
                // Natural reefs stay in the rising offshore sea; only islands and megastructures flatten to zero.
                if (!obstacle.IsMegastructure) continue;
                zones.Add(OffshoreRiseZone.OrientedBox(
                    obstacle.Center.X, obstacle.Center.Y, obstacle.Yaw,
                    obstacle.HalfSize.X, obstacle.HalfSize.Y, OffshoreRiseField.StructureGuardMeters));
            }
        }
        _field = new OffshoreRiseField(zones.ToArray());
    }

    internal int ZoneCount => _field.ZoneCount;

    internal float SampleHeight(Vector2 chartXz, float riseMeters) =>
        _field.SampleHeight(chartXz.X, chartXz.Y, riseMeters);

    internal OffshoreRiseSample SampleHeightAndGradient(Vector2 chartXz, float riseMeters) =>
        _field.SampleHeightAndGradient(chartXz.X, chartXz.Y, riseMeters);

    internal void Bind(ShaderMaterial material, float riseMeters)
    {
        ArgumentNullException.ThrowIfNull(material);
        EnsureTexture();
        material.SetShaderParameter(ZonesUniform, _texture);
        material.SetShaderParameter(ZoneCountUniform, _field.ZoneCount);
        material.SetShaderParameter(ProfileUniform, ProfileVector(riseMeters));
    }

    internal static Vector2 ProfileVector(float riseMeters)
    {
        float width = OffshoreRiseField.TransitionWidthMeters(riseMeters);
        return new(width, OffshoreRiseField.JoinRadiusMeters(width));
    }

    public void Dispose()
    {
        _texture?.Dispose();
        _texture = null;
    }

    private void EnsureTexture()
    {
        if (_texture != null || _field.ZoneCount == 0) return;
        int count = _field.ZoneCount;
        var texels = new Vector4[count * 2];
        var zones = _field.Zones;
        for (int i = 0; i < count; i++)
        {
            ref readonly var zone = ref zones[i];
            texels[i] = new(zone.CenterX, zone.CenterZ, zone.CosYaw, zone.SinYaw);
            texels[count + i] = new(zone.HalfExtentX, zone.HalfExtentZ, zone.CornerRadius, zone.BoundingRadius);
        }
        var bytes = MemoryMarshal.AsBytes(texels.AsSpan()).ToArray();
        using var image = Image.CreateFromData(count, 2, false, Image.Format.Rgbaf, bytes);
        _texture = ImageTexture.CreateFromImage(image);
    }

    private static void AddIslandZones(List<OffshoreRiseZone> zones, VoyageCoastDefinition coast)
    {
        var primary = new List<Vector2>(coast.Shoreline.Length + 2)
        {
            new(coast.Landing.X, coast.Landing.Z),
            new(coast.Mooring.X, coast.Mooring.Z),
        };
        if (coast.Shoreline.Length > 0)
        {
            foreach (var p in coast.Shoreline) primary.Add(coast.Center + p);
        }
        else
        {
            AddBounds(primary, coast.CoastalBounds);
        }
        zones.Add(EncloseCapsule(primary, OffshoreRiseField.IslandGuardMeters));

        if (coast.SecondaryShoreline.Length == 0) return;
        var secondary = new List<Vector2>(coast.SecondaryShoreline.Length);
        foreach (var p in coast.SecondaryShoreline) secondary.Add(coast.Center + p);
        zones.Add(EncloseCapsule(secondary, OffshoreRiseField.IslandGuardMeters));
    }

    private static void AddBounds(List<Vector2> points, Rect2 bounds)
    {
        if (!bounds.Position.IsFinite() || !bounds.End.IsFinite() || bounds.Size.X <= 0f || bounds.Size.Y <= 0f)
            throw new InvalidDataException("Island coast bounds must be finite and have positive area.");
        points.Add(bounds.Position);
        points.Add(bounds.End);
        points.Add(new(bounds.Position.X, bounds.End.Y));
        points.Add(new(bounds.End.X, bounds.Position.Y));
    }

    private static OffshoreRiseZone EncloseCapsule(List<Vector2> points, float guard)
    {
        Rect2 bounds = new(points[0], Vector2.Zero);
        foreach (var p in points)
        {
            if (!p.IsFinite()) throw new InvalidDataException("An island shoreline contains nonfinite coordinates.");
            bounds = bounds.Expand(p);
        }
        bool alongX = bounds.Size.X >= bounds.Size.Y;
        float minorCenter = alongX ? bounds.GetCenter().Y : bounds.GetCenter().X;
        float radius = 0.5f * Mathf.Min(bounds.Size.X, bounds.Size.Y);
        float a = float.PositiveInfinity, b = float.NegativeInfinity;
        foreach (var p in points)
        {
            float side = (alongX ? p.Y : p.X) - minorCenter;
            float axis = alongX ? p.X : p.Y;
            float cap = Mathf.Sqrt(Mathf.Max(0f, radius * radius - side * side));
            a = Mathf.Min(a, axis + cap);
            b = Mathf.Max(b, axis - cap);
        }
        float center = 0.5f * (a + b);
        float half = 0.5f * Mathf.Max(0f, b - a);
        return alongX
            ? OffshoreRiseZone.Capsule(center, minorCenter, half, 0f, radius + guard)
            : OffshoreRiseZone.Capsule(minorCenter, center, 0f, half, radius + guard);
    }
}
