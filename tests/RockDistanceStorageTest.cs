using Godot;
using System;
using System.Threading.Tasks;

public partial class RockDistanceStorageTest : AsyncSceneTest
{
    protected override Task RunTest()
    {
        var atlas = GD.Load<Image>("res://world/weather/rock_waterlines.res");
        var size = new Vector2I(atlas.GetWidth() / RockWaterlineField.Columns,
            atlas.GetHeight() / (RockWaterlineField.Layers / RockWaterlineField.Columns));
        long packedBytes = 0;
        for (int layer = 0; layer < RockWaterlineField.Layers; layer++)
        {
            var tile = new Vector2I(layer % RockWaterlineField.Columns, layer / RockWaterlineField.Columns);
            using var slice = atlas.GetRegion(new Rect2I(tile * size, size));
            packedBytes += CheckSlice(slice.GetData(), size);
        }
        CheckEdges();
        int texels = size.X * size.Y * RockWaterlineField.Layers;
        GD.Print($"Verified {texels} centres and fractional offsets. Dense R8 payload {texels} B, packed slice allocations {packedBytes} B.");
        Quit();
        return Task.CompletedTask;
    }

    private static void CheckEdges()
    {
        Vector2I size = new(5, 4);
        byte[] rgb = new byte[size.X * size.Y * RockWaterlineField.Channels];
        Array.Fill(rgb, byte.MaxValue);
        // Include empty rows, both texture boundaries, and a one-cell strip between open-water texels.
        rgb[0] = 0;
        rgb[(size.X - 1) * RockWaterlineField.Channels] = 91;
        rgb[(size.X * 2 + 2) * RockWaterlineField.Channels] = 174;
        rgb[(size.X * size.Y - 1) * RockWaterlineField.Channels] = 3;
        CheckSlice(rgb, size);
    }

    private static long CheckSlice(byte[] rgb, Vector2I size)
    {
        long before = GC.GetAllocatedBytesForCurrentThread();
        var packed = new RockDistanceSlice(rgb, size);
        long packedBytes = GC.GetAllocatedBytesForCurrentThread() - before;
        for (int y = 0; y < size.Y; y++)
        for (int x = 0; x < size.X; x++)
        {
            Vector2I cell = new(x, y);
            CheckSample(rgb, size, packed, cell, Vector2.Zero);
            var weight = new Vector2(x + 1 < size.X ? 0.37f : 0f, y + 1 < size.Y ? 0.83f : 0f);
            CheckSample(rgb, size, packed, cell, weight);
        }
        return packedBytes;
    }

    private static void CheckSample(byte[] rgb, Vector2I size, RockDistanceSlice packed, Vector2I cell, Vector2 weight)
    {
        var next = (cell + Vector2I.One).Min(size - Vector2I.One);
        float Red(int x, int y) => rgb[(y * size.X + x) * RockWaterlineField.Channels];
        float near = Mathf.Lerp(Red(cell.X, cell.Y), Red(next.X, cell.Y), weight.X);
        float far = Mathf.Lerp(Red(cell.X, next.Y), Red(next.X, next.Y), weight.X);
        float expected = (Mathf.Lerp(near, far, weight.Y) / 255f * 2 - 1) * RockWaterlineField.BandM;
        if (BitConverter.SingleToInt32Bits(expected) != BitConverter.SingleToInt32Bits(packed.Distance(cell, weight)))
            throw new InvalidOperationException($"Rock distance changed at cell {cell}, sub-texel offset {weight}.");
    }
}
