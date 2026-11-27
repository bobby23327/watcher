using Godot;
using System;

internal sealed class ShoreStormReplayCoverage
{
    private const int Patch = 24, VisibleSrgbCodes = 4, StabilityAllowance = 2;
    private readonly int[,] _mass;
    private readonly Vector2I _size;
    internal int Changed { get; private set; }
    internal float Fraction => (float)Changed / (_size.X * _size.Y);
    internal Rect2I Bounds { get; private set; }

    private ShoreStormReplayCoverage(Vector2I size)
    {
        _size = size;
        _mass = new int[(size.X + Patch - 1) / Patch, (size.Y + Patch - 1) / Patch];
    }

    internal static ShoreStormReplayCoverage Measure(Image first, Image bare, Image restored)
    {
        if (bare.GetSize() != first.GetSize() || restored.GetSize() != first.GetSize())
            throw new ArgumentException("Paired replay captures must have the same size.");
        var map = new ShoreStormReplayCoverage(first.GetSize());
        var a = Rgb(first);
        var b = Rgb(bare);
        var c = Rgb(restored);
        Vector2I min = map._size, max = -Vector2I.One;
        for (int y = 0, p = 0; y < map._size.Y; y++)
        for (int x = 0; x < map._size.X; x++, p += 3)
        {
            int contrast = StableContrast(a, b, c, p);
            if (contrast < VisibleSrgbCodes) continue;
            min = min.Min(new Vector2I(x, y));
            max = max.Max(new Vector2I(x, y));
            map.Changed++;
            map._mass[x / Patch, y / Patch]++;
        }
        map.Bounds = map.Changed == 0 ? default : new(min, max - min + Vector2I.One);
        return map;
    }

    private static byte[] Rgb(Image image)
    {
        if (image.GetFormat() != Image.Format.Rgb8) image.Convert(Image.Format.Rgb8);
        return image.GetData();
    }

    private static int StableContrast(byte[] first, byte[] bare, byte[] restored, int offset)
    {
        int contrast = 0;
        for (int c = offset; c < offset + 3; c++)
        {
            int a = first[c] - bare[c], b = restored[c] - bare[c];
            int repeat = Math.Min(Math.Abs(a), Math.Abs(b));
            if (Math.Sign(a) == Math.Sign(b) && Math.Abs(a - b) <= StabilityAllowance)
                contrast = Math.Max(contrast, repeat);
        }
        return contrast;
    }

    internal Vector2 DensestPatch()
    {
        if (Changed == 0) throw new InvalidOperationException("The framing image contains no repeatable spray pixels.");
        int strongest = 0;
        var middle = new Vector2I(_mass.GetLength(0) / 2, _mass.GetLength(1) / 2);
        Vector2I best = middle;
        for (int y = 1; y < _mass.GetLength(1) - 1; y++)
        for (int x = 1; x < _mass.GetLength(0) - 1; x++)
        {
            int mass = 0;
            for (int j = -1; j <= 1; j++)
            for (int i = -1; i <= 1; i++) mass += _mass[x + i, y + j];
            var at = new Vector2I(x, y);
            if (mass < strongest || (mass == strongest && at.DistanceSquaredTo(middle) >= best.DistanceSquaredTo(middle))) continue;
            strongest = mass;
            best = at;
        }
        return ((Vector2)best + Vector2.One * 0.5f) * Patch;
    }
}
