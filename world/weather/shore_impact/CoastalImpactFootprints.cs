using Godot;
using System;

internal sealed class CoastalImpactFootprints
{
    internal const int Side = CoastalImpactCells.FieldSide;
    private const int ReachMeters = 5;
    private const int OffsetBias = 128;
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
        var encoded = (Vector2I)((cell.Outward * 0.5f + Vector2.One * 0.5f) * byte.MaxValue).Round();
        for (int z = Math.Max(0, source.Y - ReachMeters); z <= Math.Min(Side - 1, source.Y + ReachMeters); z++)
        for (int x = Math.Max(0, source.X - ReachMeters); x <= Math.Min(Side - 1, source.X + ReachMeters); x++)
            KeepNearest(bytes, (z * Side + x) * Channels, source - new Vector2I(x, z), encoded);
    }

    private static void KeepNearest(byte[] bytes, int index, Vector2I offset, Vector2I normal)
    {
        int distance = offset.LengthSquared();
        if (distance > ReachMeters * ReachMeters) return;
        if (bytes[index] != 0)
        {
            var previous = new Vector2I(bytes[index] - OffsetBias, bytes[index + 1] - OffsetBias);
            if (distance >= previous.LengthSquared()) return;
        }
        bytes[index] = (byte)(offset.X + OffsetBias);
        bytes[index + 1] = (byte)(offset.Y + OffsetBias);
        bytes[index + 2] = (byte)normal.X;
        bytes[index + 3] = (byte)normal.Y;
    }
}
