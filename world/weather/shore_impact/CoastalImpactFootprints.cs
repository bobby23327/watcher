using Godot;
using System;

internal sealed class CoastalImpactFootprints
{
    internal const int Side = CoastalImpactCells.FieldSide;
    private const int ReachMeters = 5;
    private const int OffsetBias = 128;
    private const int IsletOffsetBias = 64;
    private const int LookupKindBoundary = (OffsetBias + IsletOffsetBias) / 2;
    private const float CenterEncodingRangeM = 8;
    private const float MaxRingWidthM = 3.5f;
    private const int Channels = 4;
    internal ImageTexture Texture { get; }

    internal CoastalImpactFootprints()
    {
        using var empty = Image.CreateEmpty(Side, Side, false, Image.Format.Rgba8);
        Texture = ImageTexture.CreateFromImage(empty);
    }

    internal void Rebuild(CoastalImpactCell[] cells)
    {
        using var lookup = Bake(cells);
        Texture.Update(lookup);
    }

    internal static Image Bake(CoastalImpactCell[] cells)
    {
        ArgumentNullException.ThrowIfNull(cells);
        var bytes = new byte[Side * Side * Channels];
        foreach (var cell in cells) Stamp(bytes, cell);
        return Image.CreateFromData(Side, Side, false, Image.Format.Rgba8, bytes);
    }

    private static void Stamp(byte[] bytes, CoastalImpactCell cell)
    {
        if (!cell.Position.IsFinite() || !cell.Outward.IsNormalized())
            throw new ArgumentException("Coastal footprints require finite positions and unit outward normals.", nameof(cell));
        var source = (Vector2I)(cell.Position + Vector2.One * (Side / 2)).Floor();
        if ((uint)source.X >= Side || (uint)source.Y >= Side)
            throw new ArgumentOutOfRangeException(nameof(cell), "Impact lies outside the shoreline field.");
        var center = (Vector2)source + Vector2.One * 0.5f;
        var direction = cell.Outward;
        float radius = ReachMeters;
        int bias = OffsetBias;
        if (cell.IsletCenter is Vector2 islet)
        {
            var rock = islet + Vector2.One * (Side / 2);
            direction = (center - rock) / CenterEncodingRangeM;
            if (!direction.IsFinite() || direction.Length() >= 1)
                throw new ArgumentOutOfRangeException(nameof(cell), "The offshore rock exceeds the footprint encoding range.");
            radius = center.DistanceTo(rock) + MaxRingWidthM + CoastalImpactCells.CellMeters;
            center = rock;
            bias = IsletOffsetBias;
        }
        var encoded = (Vector2I)((direction * 0.5f + Vector2.One * 0.5f) * byte.MaxValue).Round();
        StampCircle(bytes, source, center, radius, bias, encoded);
    }

    private static void StampCircle(byte[] bytes, Vector2I source, Vector2 center, float radius, int bias, Vector2I payload)
    {
        var low = (Vector2I)(center - Vector2.One * radius).Floor().Max(Vector2.Zero);
        var high = (Vector2I)(center + Vector2.One * radius).Floor().Min(Vector2.One * (Side - 1));
        for (int z = low.Y; z <= high.Y; z++)
        for (int x = low.X; x <= high.X; x++)
        {
            var texel = new Vector2I(x, z);
            if (center.DistanceSquaredTo((Vector2)texel + Vector2.One * 0.5f) <= radius * radius)
                KeepNearest(bytes, (z * Side + x) * Channels, source - texel, bias, payload);
        }
    }

    private static void KeepNearest(byte[] bytes, int index, Vector2I offset, int bias, Vector2I payload)
    {
        int distance = offset.LengthSquared();
        if (bytes[index] != 0)
        {
            int previousBias = bytes[index] < LookupKindBoundary ? IsletOffsetBias : OffsetBias;
            var previous = new Vector2I(bytes[index] - previousBias, bytes[index + 1] - OffsetBias);
            if (distance >= previous.LengthSquared()) return;
        }
        bytes[index] = (byte)(offset.X + bias);
        bytes[index + 1] = (byte)(offset.Y + OffsetBias);
        bytes[index + 2] = (byte)payload.X;
        bytes[index + 3] = (byte)payload.Y;
    }
}
