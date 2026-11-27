using Godot;
using Godot.Collections;
using System;
using System.IO;

public partial class BakeCloudBillows : ResourceBake
{
    private const string Output = "res://world/weather/cloud_billows.res";
    private const int TileSize = 144;
    private const int NoiseChannels = 2;

    protected override void Bake()
    {
        var body = SampleBillows(47, 6.2f, 0.8f);
        var erosion = SampleBillows(731, 24.0f, 0.55f);
        for (var z = 0; z < TileSize; z++)
            body[z] = PackNoiseChannels(body[z], erosion[z]);

        var volume = new ImageTexture3D();
        var created = volume.Create(Image.Format.Rg8, TileSize, TileSize, TileSize, true, MipChain(body));
        if (created != Error.Ok)
            throw new InvalidOperationException($"Cannot create the cloud volume ({created}).");
        var saved = ResourceSaver.Save(volume, Output, ResourceSaver.SaverFlags.Compress);
        if (saved != Error.Ok)
            throw new IOException($"Cannot save {Output} ({saved}).");
        Quit();
    }

    private static Array<Image> MipChain(Array<Image> baseLevel)
    {
        var previous = baseLevel;
        var levels = new Array<Image>(baseLevel);
        for (int side = TileSize; side > 1; side /= 2)
        {
            int nextSide = side / 2;
            var bytes = new byte[side][];
            for (int layer = 0; layer < side; layer++) bytes[layer] = previous[layer].GetData();
            previous = new Array<Image>();
            for (int layer = 0; layer < nextSide; layer++)
            {
                var slice = DownsampleSlice(bytes, side, nextSide, layer);
                previous.Add(slice);
                levels.Add(slice);
            }
        }
        return levels;
    }

    private static Image DownsampleSlice(byte[][] source, int sourceSide, int targetSide, int layer)
    {
        var bytes = new byte[targetSide * targetSide * NoiseChannels];
        for (int row = 0; row < targetSide; row++)
        for (int column = 0; column < targetSide; column++)
        {
            var voxel = new Vector3I(column, row, layer);
            // The 144³ chain reaches odd sizes, so each source voxel must belong to one filter box.
            var first = voxel * sourceSide / targetSide;
            var pastEnd = (voxel + Vector3I.One) * sourceSide / targetSide;
            int offset = (row * targetSide + column) * NoiseChannels;
            for (int channel = 0; channel < NoiseChannels; channel++)
                bytes[offset + channel] = AverageVoxel(source, sourceSide, first, pastEnd, channel);
        }
        return Image.CreateFromData(targetSide, targetSide, false, Image.Format.Rg8, bytes);
    }

    private static byte AverageVoxel(byte[][] source, int side, Vector3I first, Vector3I pastEnd, int channel)
    {
        int total = 0;
        for (int z = first.Z; z < pastEnd.Z; z++)
        for (int y = first.Y; y < pastEnd.Y; y++)
        for (int x = first.X; x < pastEnd.X; x++)
            total += source[z][(y * side + x) * NoiseChannels + channel];
        var extent = pastEnd - first;
        int count = extent.X * extent.Y * extent.Z;
        return (byte)((total + count / 2) / count);
    }

    private static Array<Image> SampleBillows(int seed, float cellsPerTile, float warpInCells)
    {
        var frequency = cellsPerTile / TileSize;
        using var noise = new FastNoiseLite
        {
            Seed = seed,
            NoiseType = FastNoiseLite.NoiseTypeEnum.Cellular,
            CellularDistanceFunction = FastNoiseLite.CellularDistanceFunctionEnum.Euclidean,
            CellularReturnType = FastNoiseLite.CellularReturnTypeEnum.Distance,
            Frequency = frequency,
            FractalType = FastNoiseLite.FractalTypeEnum.Fbm,
            FractalOctaves = 4,
            FractalGain = 0.46f,
            DomainWarpEnabled = true,
            DomainWarpFrequency = frequency,
            DomainWarpAmplitude = warpInCells / frequency
        };
        return noise.GetSeamlessImage3D(TileSize, TileSize, TileSize, true);
    }

    private static Image PackNoiseChannels(Image body, Image erosion)
    {
        body.Convert(Image.Format.R8);
        erosion.Convert(Image.Format.R8);
        var shapeData = body.GetData();
        var erosionData = erosion.GetData();
        var rg = new byte[shapeData.Length * NoiseChannels];
        for (var i = 0; i < shapeData.Length; i++)
        {
            rg[i * NoiseChannels] = shapeData[i];
            rg[i * NoiseChannels + 1] = erosionData[i];
        }
        return Image.CreateFromData(TileSize, TileSize, false, Image.Format.Rg8, rg);
    }
}
