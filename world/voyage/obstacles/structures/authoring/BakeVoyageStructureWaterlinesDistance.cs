using Godot;
using System;
using static VoyageStructureWaterline;

internal sealed class BakeVoyageStructureWaterlinesDistance(Vector2I size)
{
    private const int LimitCells = (int)(DistanceRange / CellMeters) + 1;
    private readonly int[] _horizontal = new int[checked(size.X * size.Y)];
    private readonly int[] _sites = new int[size.Y];
    private readonly float[] _ends = new float[size.Y];

    internal void Encode(ReadOnlySpan<bool> inside, Span<byte> pixels)
    {
        WriteSide(inside, pixels, targetSolid: true);
        WriteSide(inside, pixels, targetSolid: false);
    }

    private void WriteSide(ReadOnlySpan<bool> inside, Span<byte> pixels, bool targetSolid)
    {
        for (int z = 0; z < size.Y; z++)
            FindHorizontalCosts(inside.Slice(z * size.X, size.X), _horizontal.AsSpan(z * size.X, size.X), targetSolid);
        for (int x = 0; x < size.X; x++)
            WriteColumn(inside, pixels, x, targetSolid, BuildEnvelope(x));
    }

    private static void FindHorizontalCosts(ReadOnlySpan<bool> cells, Span<int> costs, bool targetSolid)
    {
        int distance = LimitCells;
        for (int x = 0; x < cells.Length; x++)
        {
            distance = cells[x] == targetSolid ? 0 : Math.Min(distance + 1, LimitCells);
            costs[x] = distance * distance;
        }
        distance = LimitCells;
        for (int x = cells.Length - 1; x >= 0; x--)
        {
            distance = cells[x] == targetSolid ? 0 : Math.Min(distance + 1, LimitCells);
            costs[x] = Math.Min(costs[x], distance * distance);
        }
    }

    // Each row contributes a parabola. Their lower envelope gives squared Euclidean distance in linear time.
    private int BuildEnvelope(int x)
    {
        int last = 0;
        _sites[0] = 0;
        _ends[0] = float.PositiveInfinity;
        for (int row = 1; row < size.Y; row++)
        {
            float split = Intersection(x, _sites[last], row);
            while (last > 0 && split <= _ends[last - 1])
                split = Intersection(x, _sites[--last], row);
            _ends[last] = split;
            _sites[++last] = row;
            _ends[last] = float.PositiveInfinity;
        }
        return last;
    }

    private float Intersection(int x, int a, int b) =>
        (_horizontal[b * size.X + x] - _horizontal[a * size.X + x] + b * b - a * a) / (2f * (b - a));

    private void WriteColumn(ReadOnlySpan<bool> inside, Span<byte> pixels, int x, bool targetSolid, int last)
    {
        int nearest = 0;
        for (int row = 0; row < size.Y; row++)
        {
            int cell = row * size.X + x;
            if (inside[cell] == targetSolid) continue;
            while (nearest < last && _ends[nearest] < row) nearest++;
            int site = _sites[nearest], offset = row - site;
            int squared = _horizontal[site * size.X + x] + offset * offset;
            // The signed interface falls halfway between the two cell centers.
            float meters = (MathF.Sqrt(squared) - 0.5f) * CellMeters;
            pixels[cell] = VoyageStructureWaterline.Encode(targetSolid ? meters : -meters);
        }
    }
}
