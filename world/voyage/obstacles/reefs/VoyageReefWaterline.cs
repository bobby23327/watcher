using Godot;
using System;
using System.Collections.Generic;

internal sealed class VoyageReefWaterline : IWaterlineSection
{
    private const float CellMeters = 1f;
    private const float DistanceLimitMeters = 8f;
    private const float MinimumDistanceSlope = 0.08f;
    private const float EmptyBedMeters = -24f;
    private const int ContactTileCells = 16;

    private readonly float[] _heights;
    private readonly Vector2I _size;
    private readonly Tile[] _tiles;

    private readonly record struct Tile(Vector2I First, Vector2I End, float Low, float High);
    private readonly record struct Ground(float Height, Vector2 Slope);

    public Rect2 Bounds { get; }

    internal VoyageReefWaterline(Vector2 halfSize, ReefBed bed)
    {
        ArgumentNullException.ThrowIfNull(bed);
        if (!halfSize.IsFinite() || halfSize.X <= 0f || halfSize.Y <= 0f)
            throw new ArgumentOutOfRangeException(nameof(halfSize));
        var span = halfSize * 2f + Vector2.One * (CellMeters * 2f);
        _size = new(Math.Max(2, Mathf.CeilToInt(span.X / CellMeters)), Math.Max(2, Mathf.CeilToInt(span.Y / CellMeters)));
        var sizeMeters = (Vector2)_size * CellMeters;
        Bounds = new(-sizeMeters * 0.5f, sizeMeters);
        _heights = SampleHeights(bed);
        _tiles = BuildContactTiles();
    }

    public float SignedAt(Vector2 point, float elevation)
    {
        if (!point.IsFinite()) throw new ArgumentOutOfRangeException(nameof(point));
        if (!float.IsFinite(elevation)) throw new ArgumentOutOfRangeException(nameof(elevation));
        if (!Bounds.HasPoint(point)) return DistanceLimitMeters;
        Ground ground = SampleGround(point);
        float distance = (elevation - ground.Height) / Mathf.Max(ground.Slope.Length(), MinimumDistanceSlope);
        return Mathf.Clamp(distance, -DistanceLimitMeters, DistanceLimitMeters);
    }

    public void CollectContacts(float elevation, List<WaterlineContact> contacts)
    {
        ArgumentNullException.ThrowIfNull(contacts);
        if (!float.IsFinite(elevation)) throw new ArgumentOutOfRangeException(nameof(elevation));
        contacts.Clear();
        foreach (Tile tile in _tiles)
            if (tile.Low < elevation && tile.High >= elevation) CollectTile(tile, elevation, contacts);
    }

    private float[] SampleHeights(ReefBed bed)
    {
        var heights = new float[_size.X * _size.Y];
        for (int z = 0; z < _size.Y; z++)
        for (int x = 0; x < _size.X; x++)
        {
            Vector2 local = Bounds.Position + new Vector2(x + 0.5f, z + 0.5f) * CellMeters;
            float sampled = bed.Sample(local);
            heights[z * _size.X + x] = float.IsFinite(sampled) ? sampled : EmptyBedMeters;
        }
        return heights;
    }

    private Ground SampleGround(Vector2 point)
    {
        var last = _size - Vector2I.One;
        var texel = ((point - Bounds.Position) / CellMeters - Vector2.One * 0.5f).Clamp(Vector2.Zero, last);
        var first = (Vector2I)texel.Floor();
        var next = (first + Vector2I.One).Min(last);
        Vector2 weight = texel - (Vector2)first;
        float a = Height(first.X, first.Y), b = Height(next.X, first.Y);
        float c = Height(first.X, next.Y), d = Height(next.X, next.Y);
        float near = Mathf.Lerp(a, b, weight.X), far = Mathf.Lerp(c, d, weight.X);
        var slope = new Vector2(Mathf.Lerp(b - a, d - c, weight.Y), far - near) / CellMeters;
        return new(Mathf.Lerp(near, far, weight.Y), slope);
    }

    private Tile[] BuildContactTiles()
    {
        var tiles = new List<Tile>();
        for (int z = 0; z < _size.Y; z += ContactTileCells)
        for (int x = 0; x < _size.X; x += ContactTileCells)
        {
            var first = new Vector2I(x, z);
            var end = (first + Vector2I.One * ContactTileCells).Min(_size);
            tiles.Add(SurveyTile(first, end));
        }
        return tiles.ToArray();
    }

    private Tile SurveyTile(Vector2I first, Vector2I end)
    {
        float low = float.PositiveInfinity, high = float.NegativeInfinity;
        for (int z = first.Y; z <= Math.Min(end.Y, _size.Y - 1); z++)
        for (int x = first.X; x <= Math.Min(end.X, _size.X - 1); x++)
        {
            float height = Height(x, z);
            low = Mathf.Min(low, height);
            high = Mathf.Max(high, height);
        }
        return new(first, end, low, high);
    }

    private void CollectTile(Tile tile, float elevation, List<WaterlineContact> contacts)
    {
        for (int z = tile.First.Y; z < tile.End.Y; z++)
        for (int x = tile.First.X; x < tile.End.X; x++)
        {
            float height = Height(x, z);
            var sample = new Vector2I(x, z);
            if (x + 1 < _size.X)
                AddCrossing(sample, Vector2I.Right, height, Height(x + 1, z), elevation, contacts);
            if (z + 1 < _size.Y)
                AddCrossing(sample, Vector2I.Down, height, Height(x, z + 1), elevation, contacts);
        }
    }

    private void AddCrossing(Vector2I sample, Vector2I axis, float start, float end, float elevation,
        List<WaterlineContact> contacts)
    {
        if (!WaterlineContact.TryCrossing(elevation - start, elevation - end, out float fraction)) return;
        Vector2 texel = (Vector2)sample + Vector2.One * 0.5f;
        Vector2 contact = Bounds.Position + (texel + (Vector2)axis * fraction) * CellMeters;
        var normalAxis = new Vector2I(axis.Y, axis.X);
        float lateral = Mathf.Lerp(AcrossSlope(sample, normalAxis), AcrossSlope(sample + axis, normalAxis), fraction);
        Vector2 gradient = ((Vector2)axis * (end - start) + (Vector2)normalAxis * lateral) / CellMeters;
        float steepness = gradient.Length();
        if (steepness <= 0.0001f) return;
        contacts.Add(new(contact, -gradient / steepness, steepness));
    }

    private float AcrossSlope(Vector2I sample, Vector2I axis)
    {
        var before = (sample - axis).Max(Vector2I.Zero);
        var after = (sample + axis).Min(_size - Vector2I.One);
        int steps = after.X - before.X + after.Y - before.Y;
        return (Height(after.X, after.Y) - Height(before.X, before.Y)) / steps;
    }

    private float Height(int x, int z) => _heights[z * _size.X + x];
}
