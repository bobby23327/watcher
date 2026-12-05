using Godot;
using System;
using System.Collections.Generic;
using static VoyageStructureWaterline;

internal sealed class VoyageStructureWaterlineContacts(byte[] pixels, Vector2I size, Vector2 corner)
{
    private const float ContactSpacingMeters = 1.35f;
    private const float ContactSpacingSquared = ContactSpacingMeters * ContactSpacingMeters;

    private readonly record struct Edge(int Cell, bool AlongX);

    private readonly List<Edge> _edges = [];
    private readonly List<WaterlineContact> _points = [];
    private readonly Dictionary<Vector2I, Vector2> _spacedPoints = [];
    private int? _edgeLayer;
    private float? _pointLayer;

    internal void Collect(float layer, List<WaterlineContact> points)
    {
        int lower = Math.Min(Mathf.FloorToInt(layer), LayerCount - 2);
        if (_edgeLayer != lower) FindEdges(lower);
        if (_pointLayer != layer) LocateContacts(lower, layer - lower);
        _pointLayer = layer;
        points.Clear();
        points.AddRange(_points);
    }

    private void FindEdges(int lower)
    {
        _edges.Clear();
        int cells = size.X * size.Y;
        int offset = lower * cells;
        for (int z = 1; z < size.Y - 1; z++)
        for (int x = 1; x < size.X - 1; x++)
        {
            int cell = z * size.X + x;
            if (MayCross(offset + cell, offset + cell + 1, cells)) _edges.Add(new(cell, true));
            if (MayCross(offset + cell, offset + cell + size.X, cells)) _edges.Add(new(cell, false));
        }
        _edgeLayer = lower;
    }

    private bool MayCross(int a, int b, int cells)
    {
        int low = Math.Min(Math.Min(pixels[a], pixels[b]), Math.Min(pixels[a + cells], pixels[b + cells]));
        int high = Math.Max(Math.Max(pixels[a], pixels[b]), Math.Max(pixels[a + cells], pixels[b + cells]));
        return low < ZeroByte && high > ZeroByte;
    }

    private void LocateContacts(int lower, float blend)
    {
        _points.Clear();
        _spacedPoints.Clear();
        foreach (var edge in _edges) AddCrossing(edge, lower, blend);
    }

    private void AddCrossing(Edge edge, int lower, float blend)
    {
        int along = edge.AlongX ? 1 : size.X;
        int across = edge.AlongX ? size.X : 1;
        int cell = edge.Cell;
        float start = Level(cell, lower, blend);
        float end = Level(cell + along, lower, blend);
        if (!WaterlineContact.TryCrossing(start, end, out float fraction)) return;
        var axis = edge.AlongX ? Vector2.Right : Vector2.Down;
        var texel = new Vector2(cell % size.X + 0.5f, cell / size.X + 0.5f) + axis * fraction;
        Vector2 contact = corner + texel * CellMeters;
        if (!TrySpace(contact)) return;
        float lateral = Mathf.Lerp(Slope(cell, across, lower, blend), Slope(cell + along, across, lower, blend), fraction);
        Vector2 outward = edge.AlongX ? new(end - start, lateral) : new(lateral, end - start);
        float steepness = WallSteepness(cell, cell + along, fraction, lower);
        _points.Add(new(contact, outward.Normalized(), steepness));
    }

    private float WallSteepness(int firstCell, int secondCell, float fraction, int lower)
    {
        int below = Math.Max(0, lower - 1);
        int above = Math.Min(LayerCount - 1, lower + 1);
        float verticalSpan = (above - below) * ElevationStep;
        if (verticalSpan <= 0f) return 1f;
        int cells = size.X * size.Y;
        float dBelow = Mathf.Lerp(pixels[below * cells + firstCell], pixels[below * cells + secondCell], fraction);
        float dAbove = Mathf.Lerp(pixels[above * cells + firstCell], pixels[above * cells + secondCell], fraction);
        float horizontalShiftPerMeter = Mathf.Abs(dAbove - dBelow) / ZeroByte * DistanceRange / verticalSpan;
        return Mathf.Clamp(1f / Mathf.Max(0.15f, horizontalShiftPerMeter), 0.15f, 1f);
    }

    private float Slope(int cell, int stride, int lower, float blend) =>
        (Level(cell + stride, lower, blend) - Level(cell - stride, lower, blend)) * 0.5f;

    private float Level(int cell, int lower, float blend)
    {
        int cells = size.X * size.Y;
        return Mathf.Lerp(pixels[lower * cells + cell], pixels[(lower + 1) * cells + cell], blend) - ZeroByte;
    }

    private bool TrySpace(Vector2 contact)
    {
        var cell = (Vector2I)(((contact - corner) / ContactSpacingMeters).Floor());
        if (_spacedPoints.ContainsKey(cell)) return false;
        for (int z = -1; z <= 1; z++)
        for (int x = -1; x <= 1; x++)
        {
            if (_spacedPoints.TryGetValue(cell + new Vector2I(x, z), out var nearby) &&
                nearby.DistanceSquaredTo(contact) < ContactSpacingSquared)
                return false;
        }
        _spacedPoints.Add(cell, contact);
        return true;
    }
}
