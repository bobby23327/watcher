using Godot;
using System;
using System.Runtime.InteropServices;

internal static class ShortWindDerivativeReference
{
    private const int Side = FftSea.Side;
    private const int Layer = FftSeaSpectrum.LayerSamples;
    private const int Tile = Layer * FftSeaSpectrum.LayersPerTile;

    internal static ImageTexture CentralDifferenceAtlas(Texture2D spectralAtlas)
    {
        ArgumentNullException.ThrowIfNull(spectralAtlas);
        using var image = spectralAtlas.GetImage() ?? throw new InvalidOperationException("The FFT atlas must be readable.");
        if (image.GetWidth() != Side || image.GetHeight() != 4 * Tile / Side || image.GetFormat() != Image.Format.Rgbaf)
            throw new ArgumentException("Expected the shared four-tile RGBA32F sea atlas.", nameof(spectralAtlas));
        var bytes = image.GetData();
        var samples = MemoryMarshal.Cast<byte, Vector4>(bytes);
        WriteCentralDifferences(samples.Slice(Tile, Tile));
        WriteCentralDifferences(samples.Slice(3 * Tile, Tile));
        image.SetData(image.GetWidth(), image.GetHeight(), false, Image.Format.Rgbaf, bytes);
        return ImageTexture.CreateFromImage(image);
    }

    internal static void WriteCentralDifferences(Span<Vector4> tile)
    {
        float perMeter = Side / (2f * FftSea.DomainM.Y);
        for (int z = 0; z < Side; z++)
        for (int x = 0; x < Side; x++)
        {
            int index = z * Side + x;
            var dx = (tile[z * Side + (x + 1) % Side] - tile[z * Side + (x + Side - 1) % Side]) * perMeter;
            var dz = (tile[((z + 1) % Side) * Side + x] - tile[((z + Side - 1) % Side) * Side + x]) * perMeter;
            dx.W = dz.Y;
            tile[Layer + index] = dx;
            tile[2 * Layer + index] = dz;
        }
        for (int offset = Layer; offset < Tile; offset += Layer)
            tile.Slice(offset, Side).CopyTo(tile.Slice(offset + Side * Side, Side));
    }
}
