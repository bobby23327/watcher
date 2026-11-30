using Godot;
using System;
using System.Collections.Generic;
using static VoyageStructureWaterline;

internal sealed class BakeVoyageStructureWaterlinesRaster(Vector2 origin, Vector2I size)
{
    private enum SweepAxis { X, Z }

    private readonly record struct Hit(float Along, int Winding);
    private readonly bool[] _insideX = new bool[checked(size.X * size.Y)];
    private readonly bool[] _solid = new bool[checked(size.X * size.Y)];
    private readonly List<Hit>[] _rowsX = Rows(size.Y);
    private readonly List<Hit>[] _rowsZ = Rows(size.X);

    internal ReadOnlySpan<bool> Fill(List<VoyageStructureWaterlineSectionEdge> cut)
    {
        Raster(cut, _rowsX, SweepAxis.X);
        Raster(cut, _rowsZ, SweepAxis.Z);
        return _solid;
    }

    private static List<Hit>[] Rows(int count)
    {
        var rows = new List<Hit>[count];
        for (int row = 0; row < count; row++) rows[row] = [];
        return rows;
    }

    private void Raster(List<VoyageStructureWaterlineSectionEdge> cut, List<Hit>[] rows, SweepAxis axis)
    {
        foreach (var row in rows) row.Clear();
        foreach (var edge in cut) AddHits(rows, edge, axis);
        int cells = axis == SweepAxis.X ? size.X : size.Y;
        float minimum = axis == SweepAxis.X ? origin.X : origin.Y;
        for (int across = 0; across < rows.Length; across++)
            FillScanline(rows[across], across, cells, minimum, axis);
    }

    private void AddHits(List<Hit>[] rows, VoyageStructureWaterlineSectionEdge edge, SweepAxis axis)
    {
        bool sweepX = axis == SweepAxis.X;
        float crossA = sweepX ? edge.A.Y : edge.A.X;
        float crossB = sweepX ? edge.B.Y : edge.B.X;
        float normal = sweepX ? edge.Normal.X : edge.Normal.Y;
        if (crossA == crossB || normal == 0f) return;
        float alongA = sweepX ? edge.A.X : edge.A.Y;
        float alongB = sweepX ? edge.B.X : edge.B.Y;
        float boundary = sweepX ? origin.Y : origin.X;
        int first = Math.Max(0, FirstRow(MathF.Min(crossA, crossB), boundary));
        int end = Math.Min(rows.Length, FirstRow(MathF.Max(crossA, crossB), boundary));
        int winding = normal < 0f ? 1 : -1;
        for (int row = first; row < end; row++)
        {
            float f = (Center(boundary, row) - crossA) / (crossB - crossA);
            rows[row].Add(new(Mathf.Lerp(alongA, alongB, f), winding));
        }
    }

    private void FillScanline(List<Hit> hits, int across, int cells, float minimum, SweepAxis axis)
    {
        hits.Sort(static (a, b) => a.Along.CompareTo(b.Along));
        int total = 0;
        foreach (var hit in hits) total += hit.Winding;
        // Both directions must enter solid so an open facing or a torn plate cannot fill the chart behind it.
        int threshold = Math.Max(0, total);
        int next = 0, winding = 0;
        for (int along = 0; along < cells; along++)
        {
            float center = Center(minimum, along);
            while (next < hits.Count && hits[next].Along <= center) winding += hits[next++].Winding;
            bool inside = winding > threshold;
            if (axis == SweepAxis.X) _insideX[across * size.X + along] = inside;
            else _solid[along * size.X + across] = inside && _insideX[along * size.X + across];
        }
    }

    private static int FirstRow(float point, float origin) => Mathf.CeilToInt((point - origin) / CellMeters - 0.5f);
    private static float Center(float origin, int index) => origin + (index + 0.5f) * CellMeters;
}
