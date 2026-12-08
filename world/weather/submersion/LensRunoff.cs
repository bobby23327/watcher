using Godot;
using System;

// Tracks the finite supply of beads. Only tiles touched by a moving capsule visit that bead on the GPU.
internal sealed class LensRunoff
{
    internal const int Capacity = 32;
    private const int Sources = 24;
    private const int TileColumns = 10, TileRows = 6;
    private const float SecondsPerBead = 1.25f;
    private readonly Vector2[] _sites = new Vector2[Sources];
    private readonly Bead[] _beads = new Bead[Capacity];
    private readonly Vector4[] _segments = new Vector4[Capacity];
    private readonly Vector2[] _shapes = new Vector2[Capacity];
    private readonly int[] _tiles = new int[TileColumns * TileRows];
    private static readonly StringName TilesParameter = "tile_beads", SegmentsParameter = "segments", ShapesParameter = "shapes";
    private readonly Published[] _published = [new(), new()];

    private sealed class Published
    {
        internal readonly int[] Tiles = new int[TileColumns * TileRows];
        internal readonly Vector4[] Segments = new Vector4[Capacity];
        internal readonly Vector2[] Shapes = new Vector2[Capacity];
        internal bool Bound;
    }
    private uint _random = 0x73ad5cb7;
    private int _next;
    private float _time, _skimDelay;

    private struct Bead
    {
        internal Vector2 Position, Velocity;
        internal float Mass, Radius, Phase;
    }

    internal LensRunoff() => Reset();

    internal void Reset()
    {
        Array.Clear(_beads);
        Array.Clear(_tiles);
        _time = _skimDelay = 0;
        _next = 0;
        for (int i = 0; i < Sources; i++) _sites[i] = Site(i);
    }

    private float Random()
    {
        _random ^= _random << 13;
        _random ^= _random >> 17;
        _random ^= _random << 5;
        return (_random >> 8) * (1f / 16777216);
    }

    private Vector2 Site(int i) => new((i + Random()) / Sources, Random());

    internal static float Depth(Vector4 d, Vector2 uv) =>
        Mathf.Lerp(Mathf.Lerp(d.X, d.Y, uv.X), Mathf.Lerp(d.Z, d.W, uv.X), uv.Y);

    internal void Release(Vector4 before, Vector4 now)
    {
        bool seeded = false;
        for (int i = 0; i < Sources; i++)
        {
            var site = _sites[i];
            if (Depth(before, site) < 0 || Depth(now, site) >= 0) continue;
            Spawn(site);
            _sites[i] = Site(i);
            seeded = true;
        }
        if (seeded) _skimDelay = 0.16f;
        else if (_skimDelay <= 0) SeedThinCrossing(before, now);
    }

    private static float WaterlineY(float top, float bottom) =>
        Mathf.Clamp(top / (top - bottom), 0, 1);

    private void SeedThinCrossing(Vector4 before, Vector4 now)
    {
        for (int i = 0; i < 12; i++)
        {
            float x = (i + Random()) / 12;
            float a = Mathf.Lerp(before.X, before.Y, x), b = Mathf.Lerp(before.Z, before.W, x);
            float c = Mathf.Lerp(now.X, now.Y, x), d = Mathf.Lerp(now.Z, now.W, x);
            if (Mathf.Max(a, b) <= 0 || Mathf.Min(c, d) >= 0) continue;
            float lo = 0, hi = 1;
            if (a < 0) lo = WaterlineY(a, b);
            if (b < 0) hi = WaterlineY(a, b);
            if (c >= 0) lo = Mathf.Max(lo, WaterlineY(c, d));
            if (d >= 0) hi = Mathf.Min(hi, WaterlineY(c, d));
            if (lo >= hi) continue;
            Spawn(new(x, Mathf.Lerp(lo, hi, Random())));
            _skimDelay = 0.16f;
            return;
        }
    }

    private void Spawn(Vector2 site)
    {
        _beads[_next] = new Bead { Position = site, Mass = 0.72f + 0.28f * Random(),
            Radius = 0.015f + 0.010f * Random(), Phase = Mathf.Tau * Random() };
        _next = (_next + 1) % Capacity;
    }

    internal void Spray(Vector2 centre, int count, float spread)
    {
        for (int i = 0; i < count; i++)
        {
            var scatter = new Vector2(Random() - 0.5f, Random() - 0.5f);
            Spawn((centre + spread * scatter).Clamp(Vector2.Zero, Vector2.One));
        }
    }

    internal void Advance(Vector4 waterline, float seconds, float drying, LensForces forces)
    {
        Array.Clear(_tiles);
        _time += seconds;
        _skimDelay -= seconds;
        for (int i = 0; i < Capacity; i++)
        {
            ref var bead = ref _beads[i];
            if (bead.Mass <= 0) continue;
            var start = bead.Position;
            float step = Mathf.Min(seconds, bead.Mass * SecondsPerBead / drying);
            Move(ref bead, step, forces);
            bead.Mass -= seconds * drying / SecondsPerBead;
            if (Depth(waterline, bead.Position) >= 0) { bead.Mass = 0; continue; }
            Stamp(i, start, bead, forces.Aspect);
            if (!new Rect2(0, 0, 1, 1).HasPoint(bead.Position)) bead.Mass = 0;
        }
    }

    private void Move(ref Bead bead, float seconds, LensForces forces)
    {
        var across = forces.Gravity.Orthogonal() * (0.064f * Mathf.Sin(4.2f * _time + bead.Phase));
        var flow = forces.Gravity * (0.32f + 0.24f * bead.Mass) + forces.Shear + across;
        float response = 1f - Mathf.Exp(-3f * seconds);
        var travel = flow * seconds + (bead.Velocity - flow) * (response / 3f);
        bead.Velocity = bead.Velocity.Lerp(flow, response);
        bead.Position += new Vector2(travel.X / forces.Aspect, travel.Y);
    }

    private void Stamp(int i, Vector2 start, Bead bead, float aspect)
    {
        var end = bead.Position;
        float width = bead.Radius * Mathf.Lerp(0.58f, 1f, Mathf.Max(0, bead.Mass));
        var pad = new Vector2(width / aspect, width) * 1.7f;
        var grid = new Vector2(TileColumns, TileRows);
        var lo = (Vector2I)((start.Min(end) - pad) * grid).Floor().Clamp(Vector2.Zero, grid - Vector2.One);
        var hi = (Vector2I)((start.Max(end) + pad) * grid).Floor().Clamp(Vector2.Zero, grid - Vector2.One);
        _segments[i] = new(start.X, start.Y, end.X, end.Y);
        _shapes[i] = new(width, Mathf.Max(0, bead.Mass));
        for (int y = lo.Y; y <= hi.Y; y++)
            for (int x = lo.X; x <= hi.X; x++) _tiles[y * TileColumns + x] |= 1 << i;
    }

    internal void Bind(ShaderMaterial pass, int slot)
    {
        var previous = _published[slot];
        if (!previous.Bound || !_tiles.AsSpan().SequenceEqual(previous.Tiles))
        {
            pass.SetShaderParameter(TilesParameter, _tiles);
            _tiles.CopyTo(previous.Tiles, 0);
        }
        if (!previous.Bound || !_segments.AsSpan().SequenceEqual(previous.Segments))
        {
            pass.SetShaderParameter(SegmentsParameter, _segments);
            _segments.CopyTo(previous.Segments, 0);
        }
        if (!previous.Bound || !_shapes.AsSpan().SequenceEqual(previous.Shapes))
        {
            pass.SetShaderParameter(ShapesParameter, _shapes);
            _shapes.CopyTo(previous.Shapes, 0);
        }
        previous.Bound = true;
    }
}

internal readonly record struct LensForces(Vector2 Gravity, Vector2 Shear, float WindSpeed, float Aspect);
