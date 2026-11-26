using Godot;
using System;
using System.Collections.Generic;
using System.IO;

internal sealed class VoyageShelfSectors
{
    internal const int TextureCapacity = 4;
    private const float VisualReachMeters = 192f;
    private readonly Dictionary<Vector2I, List<VoyageCoastDepth>> _sectors = new();
    private readonly LinkedList<(VoyageCoastDepth Shelf, Texture2D Texture)> _recent = new();
    private readonly Dictionary<VoyageCoastDepth, LinkedListNode<(VoyageCoastDepth Shelf, Texture2D Texture)>> _textures = new();

    internal int CachedTextures => _textures.Count;

    internal void Register(VoyageCoastDepth shelf)
    {
        ArgumentNullException.ThrowIfNull(shelf);
        var bounds = shelf.Bounds.Grow(VisualReachMeters);
        var min = VoyageChartIndex.Cell(bounds.Position);
        var max = VoyageChartIndex.Cell(bounds.End);
        EnsureDisjoint(shelf.Bounds, min, max);
        for (int x = min.X; x <= max.X; x++)
        for (int z = min.Y; z <= max.Y; z++)
        {
            var key = new Vector2I(x, z);
            if (!_sectors.TryGetValue(key, out var bucket))
                _sectors.Add(key, bucket = new());
            bucket.Add(shelf);
        }
    }

    private void EnsureDisjoint(Rect2 bounds, Vector2I min, Vector2I max)
    {
        for (int x = min.X; x <= max.X; x++)
        for (int z = min.Y; z <= max.Y; z++)
        {
            if (!_sectors.TryGetValue(new(x, z), out var bucket)) continue;
            foreach (var previous in bucket)
                if (previous.Bounds.Intersects(bounds))
                    throw new InvalidDataException("Surveyed voyage shelves must have disjoint coverage.");
        }
    }

    internal float DepthAt(Vector2 point)
    {
        ValidatePoint(point);
        if (_sectors.TryGetValue(VoyageChartIndex.Cell(point), out var bucket))
            foreach (var shelf in bucket)
                if (shelf.Bounds.HasPoint(point)) return shelf.Sample(point);
        return float.PositiveInfinity;
    }

    internal bool TryVisibleShelf(Vector2 point, out VoyageCoastDepth shelf)
    {
        ValidatePoint(point);
        shelf = null;
        if (!_sectors.TryGetValue(VoyageChartIndex.Cell(point), out var bucket)) return false;
        float best = VisualReachMeters * VisualReachMeters;
        foreach (var entry in bucket)
        {
            float distance = point.DistanceSquaredTo(point.Clamp(entry.Bounds.Position, entry.Bounds.End));
            if (distance >= best) continue;
            best = distance;
            shelf = entry;
        }
        return shelf != null;
    }

    internal Texture2D TextureFor(VoyageCoastDepth shelf)
    {
        ArgumentNullException.ThrowIfNull(shelf);
        if (_textures.TryGetValue(shelf, out var cached))
        {
            _recent.Remove(cached);
            _recent.AddLast(cached);
            return cached.Value.Texture;
        }
        var texture = shelf.CreateTexture();
        _textures.Add(shelf, _recent.AddLast((shelf, texture)));
        if (_textures.Count > TextureCapacity)
        {
            var oldest = _recent.First.Value;
            _textures.Remove(oldest.Shelf);
            _recent.RemoveFirst();
            oldest.Texture.Dispose();
        }
        return texture;
    }

    private static void ValidatePoint(Vector2 point)
    {
        if (!point.IsFinite()) throw new ArgumentOutOfRangeException(nameof(point));
    }
}
