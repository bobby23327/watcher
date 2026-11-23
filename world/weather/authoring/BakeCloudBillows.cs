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
        var created = volume.Create(Image.Format.Rg8, TileSize, TileSize, TileSize, false, body);
        if (created != Error.Ok)
            throw new InvalidOperationException($"Cannot create the cloud volume ({created}).");
        var saved = ResourceSaver.Save(volume, Output, ResourceSaver.SaverFlags.Compress);
        if (saved != Error.Ok)
            throw new IOException($"Cannot save {Output} ({saved}).");
        Quit();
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
