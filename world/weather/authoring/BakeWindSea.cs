using Godot;
using System.Collections.Generic;

public partial class BakeWindSea : ResourceBake
{
    public const string Output = "res://world/weather/wind_sea_detail.res";
    public const int TileSize = 256;
    public const int WindComponents = 40;
    public const int FoamClusters = 16;
    public const int FieldSeed = 40352;
    public const float SlopeEncodingRange = 0.5f;
    private List<Vector4> _spectrum = new();
    private List<Vector3> _clusters = new();

    protected override void Bake()
    {
        var random = new RandomNumberGenerator();
        random.Seed = (ulong)FieldSeed;
        BuildSpectrum(random);
        BuildClusters(random);
        var tile = Image.CreateEmpty(TileSize, TileSize, false, Image.Format.Rgba8);
        for (int z = 0; z < TileSize; z++)
        {
            for (int x = 0; x < TileSize; x++)
            {
                var uv = new Vector2(x + 0.5f, z + 0.5f) / TileSize;
                var slope = SlopeAt(uv) / SlopeEncodingRange;
                tile.SetPixel(x, z, new Color(0.5f + 0.5f * slope.X, 0.5f + 0.5f * slope.Y, FoamAt(uv), 1.0f));
            }
        }
        var status = tile.GenerateMipmaps();
        if (status == Error.Ok)
        {
            status = ResourceSaver.Save(ImageTexture.CreateFromImage(tile), Output, ResourceSaver.SaverFlags.Compress);
        }
        if (status != Error.Ok)
        {
            GD.PushError("Could not bake short wind waves: " + status.ToString());
        }
        Quit((int)status);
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

    private void BuildClusters(RandomNumberGenerator random)
    {
        for (int index = 0; index < FoamClusters * FoamClusters; index++)
        {
            _clusters.Add(new Vector3(random.RandfRange(0.1f, 0.9f), random.RandfRange(0.1f, 0.9f), random.RandfRange(0.2f, 0.66f)));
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

    private float FoamAt(Vector2 uv)
    {
        var point = uv * FoamClusters;
        var center = (Vector2I)point.Floor();
        var nearest = 1.0f;
        for (int dz = -1; dz < 2; dz++)
        {
            for (int dx = -1; dx < 2; dx++)
            {
                var cell = center + new Vector2I(dx, dz);
                var cluster = _clusters[Mathf.PosMod(cell.Y, FoamClusters) * FoamClusters + Mathf.PosMod(cell.X, FoamClusters)];
                var offset = point - (Vector2)cell - new Vector2(cluster.X, cluster.Y);
                nearest = Mathf.Min(nearest, offset.Length() / cluster.Z);
            }
        }
        return Mathf.SmoothStep(0.24f, 1.0f, nearest);
    }
}
