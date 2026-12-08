using Godot;
using System;
using System.Collections.Generic;
using System.IO;

internal sealed class VoyageWreckWaterline
{
    private const float ContactSpacing = 0.5f;
    private const float TileMeters = 8f;
    private const float OutsideDistance = 8f;
    private static readonly StringName WreckSolids = "wreck_solids";
    private readonly Dictionary<Vector2I, List<Solid>> _tiles = [];
    private readonly Lazy<Vector2I[]> _contactCells;

    private readonly record struct Solid(Transform3D FromCoast, Aabb Bounds, Vector3 HalfSize, float Radius)
    {
        internal float DistanceAt(Vector3 point)
        {
            Vector3 local = FromCoast * point;
            if (Radius > 0f)
            {
                float halfSegment = HalfSize.Y - Radius;
                local.Y -= Mathf.Clamp(local.Y, -halfSegment, halfSegment);
                return local.Length() - Radius;
            }
            Vector3 edge = local.Abs() - HalfSize;
            return edge.Max(Vector3.Zero).Length() + Mathf.Min(Mathf.Max(edge.X, Mathf.Max(edge.Y, edge.Z)), 0f);
        }
    }

    private VoyageWreckWaterline(Solid[] solids)
    {
        foreach (var solid in solids)
        foreach (var cell in Cells(Footprint(solid.Bounds).Grow(ContactSpacing), TileMeters))
        {
            if (!_tiles.TryGetValue(cell, out var bucket)) _tiles.Add(cell, bucket = []);
            bucket.Add(solid);
        }
        _contactCells = new(() => ContactCells(solids));
    }

    internal static VoyageWreckWaterline Read(Image survey)
    {
        if (!survey.HasMeta(WreckSolids)) return null;
        using var entries = survey.GetMeta(WreckSolids).AsGodotDictionary();
        if (entries.Count == 0) return null;
        var solids = new Solid[entries.Count];
        int index = 0;
        foreach (var entry in entries)
        {
            using var data = entry.Value.AsGodotDictionary();
            var pose = data["pose"].AsTransform3D();
            float radius = data.ContainsKey("radius") ? data["radius"].AsSingle() : 0f;
            var half = radius > 0f ? new Vector3(radius, data["height"].AsSingle() / 2f, radius)
                : data["size"].AsVector3() / 2f;
            if (!pose.IsFinite() || !half.IsFinite() || half.X <= 0f || half.Y <= 0f || half.Z <= 0f || half.Y < radius)
                throw new InvalidDataException($"Invalid wreck waterline solid {entry.Key} in {survey.ResourcePath}.");
            solids[index++] = new(pose.AffineInverse(), pose * new Aabb(-half, 2f * half), half, radius);
        }
        return new(solids);
    }

    internal float DistanceAt(Vector2 point, float elevation)
    {
        if (!_tiles.TryGetValue(Cell(point, TileMeters), out var solids)) return OutsideDistance;
        float distance = OutsideDistance;
        var sample = new Vector3(point.X, elevation, point.Y);
        foreach (var solid in solids)
        {
            if (elevation < solid.Bounds.Position.Y - ContactSpacing || elevation > solid.Bounds.End.Y + ContactSpacing)
                continue;
            distance = Mathf.Min(distance, solid.DistanceAt(sample));
        }
        return distance;
    }

    internal void AppendContacts(float elevation, List<WaterlineContact> contacts, Func<Vector2, float, float> terrainDistance)
    {
        foreach (var cell in _contactCells.Value)
        {
            Vector2 start = ((Vector2)cell + Vector2.One * 0.5f) * ContactSpacing;
            float distance = DistanceAt(start, elevation);
            AddContact(start, Vector2.Right, distance, elevation, contacts, terrainDistance);
            AddContact(start, Vector2.Down, distance, elevation, contacts, terrainDistance);
        }
    }

    private void AddContact(Vector2 start, Vector2 axis, float a, float elevation, List<WaterlineContact> contacts,
        Func<Vector2, float, float> terrainDistance)
    {
        Vector2 end = start + axis * ContactSpacing;
        float b = DistanceAt(end, elevation);
        if (!WaterlineContact.TryCrossing(a, b, out float fraction)) return;
        Vector2 point = start.Lerp(end, fraction);
        if (terrainDistance(point, elevation) <= 0f) return;
        var across = new Vector2(axis.Y, axis.X) * (ContactSpacing / 2f);
        float lateral = DistanceAt(point + across, elevation) - DistanceAt(point - across, elevation);
        var gradient = (axis * (b - a) + across.Normalized() * lateral) / ContactSpacing;
        contacts.Add(new(point, gradient.Normalized(), Mathf.Max(1f, gradient.Length()))
            { SolidSample = a <= 0f ? start : end });
    }

    private static Vector2I[] ContactCells(Solid[] solids)
    {
        var cells = new HashSet<Vector2I>();
        foreach (var solid in solids)
            cells.UnionWith(Cells(Footprint(solid.Bounds).Grow(ContactSpacing), ContactSpacing));
        var ordered = new Vector2I[cells.Count];
        cells.CopyTo(ordered);
        Array.Sort(ordered, static (a, b) => a.Y != b.Y ? a.Y.CompareTo(b.Y) : a.X.CompareTo(b.X));
        return ordered;
    }

    private static Rect2 Footprint(Aabb bounds) => new(bounds.Position.X, bounds.Position.Z, bounds.Size.X, bounds.Size.Z);

    private static Vector2I Cell(Vector2 point, float spacing) => (Vector2I)(point / spacing).Floor();

    private static IEnumerable<Vector2I> Cells(Rect2 bounds, float spacing)
    {
        var first = Cell(bounds.Position, spacing);
        var last = Cell(bounds.End, spacing);
        for (int z = first.Y; z <= last.Y; z++)
        for (int x = first.X; x <= last.X; x++)
            yield return new(x, z);
    }
}
