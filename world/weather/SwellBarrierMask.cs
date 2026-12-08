using Godot;
using System;
using System.Collections.Generic;

internal sealed class SwellBarrierMask
{
    internal const int GridSide = 256;
    internal const float CellMeters = 2f;
    internal const float HalfExtentMeters = GridSide * CellMeters / 2;
    private const int WidthBins = 32;
    private readonly LandSurvey _land;
    private readonly uint[] _widths = new uint[GridSide * GridSide];
    private Vector2 _heading;
    public float[] Coverage { get; } = new float[GridSide * GridSide];

    internal sealed class LandSurvey
    {
        private readonly (int Index, float LastDryRise)[] _cells;
        internal ReadOnlySpan<(int Index, float LastDryRise)> Cells => _cells;

        internal LandSurvey(CoastalBathymetry bed)
        {
            ArgumentNullException.ThrowIfNull(bed);
            var section = new CoastalSurveyWaterline(bed);
            var cells = new List<(int, float)>();
            for (int z = 0; z < GridSide; z++)
            for (int x = 0; x < GridSide; x++)
            {
                var point = (new Vector2(x, z) + Vector2.One * 0.5f) * CellMeters - Vector2.One * HalfExtentMeters;
                if (!section.Bounds.HasPoint(point)) continue;
                float depth = section.SignedAt(point, 0);
                if (depth <= 0) cells.Add((z * GridSide + x, section.LastDryElevation(point, depth)));
            }
            _cells = cells.ToArray();
        }
    }

    public SwellBarrierMask(LandSurvey land) => _land = land;

    public void SetWaterline(IReadOnlyList<(Vector2 A, Vector2 B)> segments, Vector2 heading, float rise)
    {
        _heading = heading;
        Array.Clear(_widths);
        foreach (var (index, lastDryRise) in _land.Cells)
            if (rise <= lastDryRise) _widths[index] = uint.MaxValue;
        foreach (var (a, b) in segments) RasterizeSegment(a, b);
        for (int i = 0; i < _widths.Length; i++)
            Coverage[i] = System.Numerics.BitOperations.PopCount(_widths[i]) / (float)WidthBins;
    }

    private void RasterizeSegment(Vector2 a, Vector2 b)
    {
        var start = (a + Vector2.One * HalfExtentMeters) / CellMeters;
        var delta = b / CellMeters - a / CellMeters;
        float enter = 0f, leave = 1f;
        if (delta == Vector2.Zero || !ClipAxis(start.X, delta.X, ref enter, ref leave) ||
            !ClipAxis(start.Y, delta.Y, ref enter, ref leave)) return;
        var first = (start + enter * delta).Clamp(Vector2.Zero, Vector2.One * GridSide);
        var last = (start + leave * delta).Clamp(Vector2.Zero, Vector2.One * GridSide);
        RasterizeClipped(first, last - first);
    }

    private void RasterizeClipped(Vector2 start, Vector2 delta)
    {
        float crossX = NextCrossing(start.X, delta.X);
        float crossZ = NextCrossing(start.Y, delta.Y);
        float stepX = 1 / Mathf.Abs(delta.X), stepZ = 1 / Mathf.Abs(delta.Y);
        float enter = 0;
        while (enter < 1)
        {
            float next = Mathf.Min(1, Mathf.Min(crossX, crossZ));
            if (next > enter) CoverWidth(start + enter * delta, start + next * delta);
            if (crossX <= next) crossX += stepX;
            if (crossZ <= next) crossZ += stepZ;
            enter = next;
        }
    }

    private static bool ClipAxis(float start, float delta, ref float enter, ref float leave)
    {
        if (delta == 0) return start >= 0 && start <= GridSide;
        float a = -start / delta, b = (GridSide - start) / delta;
        enter = Mathf.Max(enter, Mathf.Min(a, b));
        leave = Mathf.Min(leave, Mathf.Max(a, b));
        return enter < leave;
    }

    private static float NextCrossing(float start, float delta)
    {
        if (delta == 0) return float.PositiveInfinity;
        float boundary = delta > 0 ? Mathf.Floor(start) + 1 : Mathf.Ceil(start) - 1;
        return (boundary - start) / delta;
    }

    private void CoverWidth(Vector2 a, Vector2 b)
    {
        var cell = (Vector2I)((a + b) * 0.5f).Floor();
        if (cell.X < 0 || cell.X >= GridSide || cell.Y < 0 || cell.Y >= GridSide) return;
        var center = (Vector2)cell + Vector2.One * 0.5f;
        float width = Mathf.Abs(_heading.X) + Mathf.Abs(_heading.Y);
        int binA = WidthBin(_heading.Cross(a - center) / width);
        int binB = WidthBin(_heading.Cross(b - center) / width);
        // Union projected widths so shared or subdivided triangle edges retain their actual silhouette.
        uint footprint = (uint)((1UL << Math.Max(binA, binB)) - (1UL << Math.Min(binA, binB)));
        _widths[cell.Y * GridSide + cell.X] |= footprint;
    }

    private static int WidthBin(float offset) => Mathf.Clamp(Mathf.RoundToInt((offset + 0.5f) * WidthBins), 0, WidthBins);
}
