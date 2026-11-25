using Godot;
using System;

internal sealed class RockSliceRaster(Vector2I size, float cellM, Vector2 origin)
{
    private readonly float[] _distanceSquared = Filled(size, RockWaterlineField.BandM * RockWaterlineField.BandM);
    private readonly Vector2[] _offset = new Vector2[size.X * size.Y];

    private static float[] Filled(Vector2I size, float value)
    {
        var values = new float[size.X * size.Y];
        Array.Fill(values, value);
        return values;
    }

    public void Mark(Vector2 start, Vector2 end)
    {
        var a = (start - origin) / cellM - Vector2.One * 0.5f;
        var b = (end - origin) / cellM - Vector2.One * 0.5f;
        var span = b - a;
        if (span.LengthSquared() < 1e-12f) return;
        var inverse = span / span.LengthSquared();
        var padding = Vector2.One * (RockWaterlineField.BandM / cellM);
        var lo = ((Vector2I)(a.Min(b) - padding).Ceil()).Max(Vector2I.Zero);
        var hi = ((Vector2I)(a.Max(b) + padding).Floor()).Min(size - Vector2I.One);
        for (int z = lo.Y; z <= hi.Y; z++)
        for (int x = lo.X; x <= hi.X; x++)
        {
            var delta = new Vector2(x, z) - a;
            var offset = (delta - span * Mathf.Clamp(delta.Dot(inverse), 0, 1)) * cellM;
            int i = z * size.X + x;
            float squared = offset.LengthSquared();
            if (squared >= _distanceSquared[i]) continue;
            _distanceSquared[i] = squared;
            _offset[i] = offset;
        }
    }

    public void Encode(byte[] atlas, int layer, RockVolumeCoverage coverage)
    {
        int width = size.X * RockWaterlineField.Columns;
        int tile = layer / RockWaterlineField.Columns * size.Y * width + layer % RockWaterlineField.Columns * size.X;
        for (int z = 0; z < size.Y; z++)
        {
            for (int x = 0; x < size.X; x++)
            {
                int i = z * size.X + x;
                int side = coverage.Inside(layer, i) ? -1 : 1;
                if ((x == 0 || z == 0 || x == size.X - 1 || z == size.Y - 1) && side < 0)
                    throw new InvalidOperationException("The rock waterline chart must end in open water.");
                var outward = _offset[i].Normalized() * side;
                int pixel = (tile + z * width + x) * RockWaterlineField.Channels;
                atlas[pixel] = Pack(side * Mathf.Sqrt(_distanceSquared[i]) / RockWaterlineField.BandM);
                atlas[pixel + 1] = Pack(outward.X);
                atlas[pixel + 2] = Pack(outward.Y);
            }
        }
    }

    private static byte Pack(float value) => (byte)Mathf.RoundToInt(127.5f * (Mathf.Clamp(value, -1, 1) + 1));
}
