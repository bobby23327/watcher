using Godot;
using System;
using System.Runtime.InteropServices;

internal static class ShortWindDerivativeReference
{
    private const int Side = FftSea.Side;
    private const int Layer = FftSeaSpectrum.LayerSamples;
    private const int Tile = Layer * FftSeaSpectrum.LayersPerTile;

    internal static ImageTexture CentralDifferenceAtlas(Texture2D spectralAtlas, Vector2 detailDomains)
    {
        ArgumentNullException.ThrowIfNull(spectralAtlas);
        using var image = spectralAtlas.GetImage() ?? throw new InvalidOperationException("The FFT atlas must be readable.");
        int rowsPerTile = Tile / Side;
        int bands = image.GetHeight() / (2 * rowsPerTile);
        if (image.GetWidth() != Side || bands is not (2 or 4) || image.GetHeight() != 2 * bands * rowsPerTile
            || image.GetFormat() != Image.Format.Rgbaf)
            throw new ArgumentException("Expected a two-endpoint RGBA32F sea atlas with two or four bands.", nameof(spectralAtlas));
        var bytes = image.GetData();
        var samples = MemoryMarshal.Cast<byte, Vector4>(bytes);
        for (int endpoint = 0; endpoint < 2; endpoint++)
        {
            int offset = endpoint * bands * Tile;
            WriteCentralDifferences(samples.Slice(offset + Tile, Tile));
            if (bands == 2) continue;
            WriteCentralDifferences(samples.Slice(offset + 2 * Tile, Tile), detailDomains.X);
            WriteCentralDifferences(samples.Slice(offset + 3 * Tile, Tile), detailDomains.Y);
        }
        image.SetData(image.GetWidth(), image.GetHeight(), false, Image.Format.Rgbaf, bytes);
        return ImageTexture.CreateFromImage(image);
    }

    internal static void WriteCentralDifferences(Span<Vector4> tile) => WriteCentralDifferences(tile, FftSea.DomainM.Y);

    internal static void WriteCentralDifferences(Span<Vector4> tile, float domainM)
    {
        float perMeter = Side / (2f * domainM);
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
