using Godot;
using System;

internal sealed class RockDistanceSlice
{
    private const byte OpenWater = byte.MaxValue;
    private readonly record struct Row(int First, int Last, int Offset);
    private readonly Row[] _rows;
    private readonly byte[] _distance;

    internal RockDistanceSlice(ReadOnlySpan<byte> rgb, Vector2I size)
    {
        int stride = checked(size.X * RockWaterlineField.Channels);
        if (size.X <= 0 || size.Y <= 0 || rgb.Length != checked(stride * size.Y))
            throw new ArgumentException("A rock distance slice requires one RGB triplet per cell.", nameof(rgb));
        _rows = new Row[size.Y];
        int length = 0;
        for (int y = 0; y < size.Y; y++)
        {
            _rows[y] = MeasureRow(rgb.Slice(y * stride, stride), size.X, length);
            var row = _rows[y];
            if (row.Last >= row.First) length = checked(length + row.Last - row.First + 2);
        }
        _distance = new byte[length];
        for (int y = 0; y < size.Y; y++)
            CopyRow(rgb.Slice(y * stride, stride), _rows[y]);
    }

    private static Row MeasureRow(ReadOnlySpan<byte> rgb, int width, int offset)
    {
        int first = 0, last = width - 1;
        while (first <= last && rgb[first * RockWaterlineField.Channels] == OpenWater) first++;
        if (first > last) return new Row(0, -1, offset);
        while (rgb[last * RockWaterlineField.Channels] == OpenWater) last--;
        // Store an open-water guard on each side so a filtered sample crossing either end stays continuous.
        return new Row(first - 1, last, offset);
    }

    private void CopyRow(ReadOnlySpan<byte> rgb, Row row)
    {
        if (row.First > row.Last) return;
        int dst = row.Offset;
        _distance[dst++] = OpenWater;
        for (int x = row.First + 1; x <= row.Last; x++)
            _distance[dst++] = rgb[x * RockWaterlineField.Channels];
        _distance[dst] = OpenWater;
    }

    internal float Distance(Vector2I cell, Vector2 weight)
    {
        float near = Interpolate(_rows[cell.Y], cell.X, weight.X);
        float far = Interpolate(_rows[Math.Min(cell.Y + 1, _rows.Length - 1)], cell.X, weight.X);
        return (Mathf.Lerp(near, far, weight.Y) / 255f * 2 - 1) * RockWaterlineField.BandM;
    }

    private float Interpolate(Row row, int x, float weight)
    {
        if (x < row.First || x > row.Last) return OpenWater;
        int i = row.Offset + (x - row.First);
        return Mathf.Lerp(_distance[i], _distance[i + 1], weight);
    }
}
