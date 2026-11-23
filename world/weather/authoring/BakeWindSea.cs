using Godot;
using System;
using System.Collections.Generic;

public partial class BakeWindSea : ResourceBake
{
    public const string Output = "res://world/weather/wind_sea_detail.res";
    private const int TileSize = 256;
    private const int WindComponents = 40;
    private const int FoamCells = 16;
    private const ulong FieldSeed = 40352;
    private const float SlopeEncodingRange = 0.5f;
    private const float MaxSlopeEnergy = 0.25f;
    private const float WallCoreCells = 0.035f;
    private const float WallShoulderCells = 0.25f;
    private readonly List<Vector4> _spectrum = new();
    private readonly Vector2[] _sites = new Vector2[FoamCells * FoamCells];

    protected override void Bake()
    {
        using var random = new RandomNumberGenerator { Seed = FieldSeed };
        BuildSpectrum(random);
        for (int i = 0; i < _sites.Length; i++)
            _sites[i] = new Vector2(random.RandfRange(0.10f, 0.90f), random.RandfRange(0.10f, 0.90f));

        using var image = Image.CreateEmpty(TileSize, TileSize, false, Image.Format.Rgba8);
        for (int y = 0; y < TileSize; y++)
        for (int x = 0; x < TileSize; x++)
            image.SetPixel(x, y, SampleTile(new Vector2(x + 0.5f, y + 0.5f) / TileSize));

        var status = image.GenerateMipmaps();
        if (status != Error.Ok)
            throw new InvalidOperationException($"Wind-sea mipmap generation failed ({status}).");
        using var texture = ImageTexture.CreateFromImage(image);
        status = ResourceSaver.Save(texture, Output, ResourceSaver.SaverFlags.Compress);
        if (status != Error.Ok)
            throw new InvalidOperationException($"Could not save {Output} ({status}).");
        Quit();
    }

    private Color SampleTile(Vector2 uv)
    {
        var slope = SlopeAt(uv);
        var encoded = Vector2.One * 0.5f + slope * (0.5f / SlopeEncodingRange);
        // Linear mips preserve the slope's second moment even when opposing normals average out.
        return new Color(encoded.X, encoded.Y, FoamWallAt(uv), Mathf.Min(1.0f, slope.LengthSquared() / MaxSlopeEnergy));
    }

    private void BuildSpectrum(RandomNumberGenerator random)
    {
        for (int index = 0; index < WindComponents; index++)
        {
            var k = Mathf.Round(Mathf.Exp(random.RandfRange(Mathf.Log(2.0f), Mathf.Log(22.0f))));
            var crosswind = Mathf.Round(k * Mathf.Clamp(random.Randfn(0.0f, 0.43f), -1.1f, 1.1f));
            var strength = 0.052f / Mathf.Pow(k, 0.28f);
            // Integer frequencies let adjacent tiles meet at every scale and mip level.
            _spectrum.Add(new Vector4(k, crosswind, random.Randf() * Mathf.Tau, strength));
        }
    }

    private Vector2 SlopeAt(Vector2 uv)
    {
        var slope = Vector2.Zero;
        foreach (var mode in _spectrum)
        {
            var k = new Vector2(mode.X, mode.Y);
            slope += k.Normalized() * (Mathf.Cos(Mathf.Tau * uv.Dot(k) + mode.Z) * mode.W);
        }
        return slope;
    }

    private float FoamWallAt(Vector2 uv)
    {
        var angle = uv * Mathf.Tau;
        var warp = new Vector2(Mathf.Sin(3 * angle.Y + Mathf.Cos(5 * angle.X)),
            Mathf.Cos(4 * angle.X + Mathf.Sin(3 * angle.Y)));
        var point = uv * FoamCells + warp * 0.36f;
        var center = (Vector2I)point.Floor();
        var first = new Vector2(float.PositiveInfinity, 0);
        var second = first;
        for (int y = -2; y <= 2; y++)
        for (int x = -2; x <= 2; x++)
        {
            var cell = center + new Vector2I(x, y);
            int index = Mathf.PosMod(cell.Y, FoamCells) * FoamCells + Mathf.PosMod(cell.X, FoamCells);
            var offset = (Vector2)cell + _sites[index] - point;
            if (offset.LengthSquared() < first.LengthSquared())
                (first, second) = (offset, first);
            else if (offset.LengthSquared() < second.LengthSquared())
                second = offset;
        }
        float wallDistance = (second.LengthSquared() - first.LengthSquared()) / (2.0f * first.DistanceTo(second));
        return 1.0f - Mathf.SmoothStep(WallCoreCells, WallShoulderCells, wallDistance);
    }
}
