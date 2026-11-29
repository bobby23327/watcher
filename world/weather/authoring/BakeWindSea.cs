using Godot;
using System;
using System.Collections.Generic;

public partial class BakeWindSea : ResourceBake
{
    public const string Output = "res://world/weather/wind_sea_detail.res";
    private const int TileSize = 256;
    private const int WindComponents = 40;
    private const float FoamPeriod = 16f;
    private const float MeanFoamWall = 0.469f;
    private const ulong FieldSeed = 40352;
    private const float SlopeEncodingRange = 0.5f;
    private const float MaxSlopeEnergy = 0.25f;
    private readonly List<Vector4> _spectrum = new();
    private readonly List<Bubble> _bubbles = new();

    protected override void Bake()
    {
        using var random = new RandomNumberGenerator { Seed = FieldSeed };
        BuildSpectrum(random);
        BuildBubbles(random);
        var walls = SampleWalls();
        float shoulder = FitWallThickness(walls);
        using var image = Image.CreateEmpty(TileSize, TileSize, false, Image.Format.Rgba8);
        for (int y = 0; y < TileSize; y++)
        for (int x = 0; x < TileSize; x++)
            image.SetPixel(x, y, SampleTile(TexelCentre(x, y), walls[y * TileSize + x].Value(shoulder) / 255f));

        var status = image.GenerateMipmaps();
        if (status != Error.Ok)
            throw new InvalidOperationException($"Wind-sea mipmap generation failed ({status}).");
        using var texture = ImageTexture.CreateFromImage(image);
        status = ResourceSaver.Save(texture, Output, ResourceSaver.SaverFlags.Compress);
        if (status != Error.Ok)
            throw new InvalidOperationException($"Could not save {Output} ({status}).");
        Quit();
    }

    private static Vector2 TexelCentre(int x, int y) => new Vector2(x + 0.5f, y + 0.5f) / TileSize;

    private Color SampleTile(Vector2 uv, float wall)
    {
        var slope = SlopeAt(uv);
        var encoded = Vector2.One * 0.5f + slope * (0.5f / SlopeEncodingRange);
        // Linear mips preserve the slope's second moment even when opposing normals average out.
        return new Color(encoded.X, encoded.Y, wall, Mathf.Min(1.0f, slope.LengthSquared() / MaxSlopeEnergy));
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

    private void BuildBubbles(RandomNumberGenerator random)
    {
        PlaceBubbles(random, 28, new(0.75f, 1.02f), []);
        PlaceBubbles(random, 90, new(0.32f, 0.55f), []);
        var clusters = new Vector2[12];
        for (int i = 0; i < clusters.Length; i++) clusters[i] = RandomPoint(random);
        PlaceBubbles(random, 118, new(0.13f, 0.29f), clusters);
        foreach (var bubble in _bubbles) bubble.CacheWalls(_bubbles);
    }

    private void PlaceBubbles(RandomNumberGenerator random, int count, Vector2 radiusRange, Vector2[] clusters)
    {
        int target = _bubbles.Count + count;
        for (int attempt = 0; _bubbles.Count < target; attempt++)
        {
            if (attempt >= 100000) throw new InvalidOperationException("The bubble radii exceed the space available in this tile.");
            var point = clusters.Length == 0 ? RandomPoint(random) :
                (clusters[random.RandiRange(0, clusters.Length - 1)] + new Vector2(random.Randfn(), random.Randfn()) * 1.05f).PosMod(FoamPeriod);
            float radius = random.RandfRange(radiusRange.X, radiusRange.Y);
            if (Fits(point, radius)) _bubbles.Add(new Bubble(point, radius));
        }
    }

    private bool Fits(Vector2 point, float radius)
    {
        foreach (var bubble in _bubbles)
        {
            float separation = radius + bubble.Radius;
            if (NearestImage(point - bubble.Centre).LengthSquared() < separation * separation) return false;
        }
        return true;
    }

    private static Vector2 RandomPoint(RandomNumberGenerator random) => FoamPeriod * new Vector2(random.Randf(), random.Randf());
    private static Vector2 NearestImage(Vector2 delta) => delta - FoamPeriod * (delta / FoamPeriod).Round();

    private readonly record struct Wall(Vector2 Normal, float Offset);

    private sealed class Bubble(Vector2 centre, float radius)
    {
        internal Vector2 Centre => centre;
        internal float Radius => radius;
        internal float Weight { get; } = radius * radius;
        private readonly List<Wall> _walls = new();

        internal void CacheWalls(List<Bubble> bubbles)
        {
            foreach (var other in bubbles)
            {
                var nearest = NearestImage(other.Centre - Centre);
                // The owner's own periodic copies bound its cell to ±half a tile on both axes.
                // These nine images include every potentially closest neighbour within that square.
                for (int y = -1; y <= 1; y++)
                for (int x = -1; x <= 1; x++)
                {
                    if (this == other && x == 0 && y == 0) continue;
                    var offset = nearest + FoamPeriod * new Vector2(x, y);
                    float length = offset.Length();
                    float plane = (offset.LengthSquared() + Weight - other.Weight) / (2f * length);
                    _walls.Add(new(offset / length, plane));
                }
            }
            _walls.Sort((a, b) => a.Offset.CompareTo(b.Offset));
        }

        internal float WallDistance(Vector2 local)
        {
            float best = float.PositiveInfinity, reach = local.Length();
            foreach (var wall in _walls)
            {
                if (wall.Offset - reach >= best) break;
                best = Mathf.Min(best, wall.Offset - wall.Normal.Dot(local));
            }
            return Mathf.Max(0f, best);
        }
    }

    private float WallDistance(Vector2 point)
    {
        var owner = _bubbles[0];
        var local = NearestImage(point - owner.Centre);
        float lowest = local.LengthSquared() - owner.Weight;
        foreach (var bubble in _bubbles)
        {
            var delta = NearestImage(point - bubble.Centre);
            float power = delta.LengthSquared() - bubble.Weight;
            if (power >= lowest) continue;
            owner = bubble;
            lowest = power;
            local = delta;
        }
        return owner.WallDistance(local);
    }

    private readonly record struct Film(float Distance, float Width, float Integrity)
    {
        internal int Value(float shoulder)
        {
            float outer = shoulder * Width;
            return Mathf.RoundToInt(255f * Integrity * (1f - Mathf.SmoothStep(0.13f * outer, outer, Distance)));
        }
    }

    private Film[] SampleWalls()
    {
        var walls = new Film[TileSize * TileSize];
        for (int y = 0; y < TileSize; y++)
        for (int x = 0; x < TileSize; x++) walls[y * TileSize + x] = FilmAt(TexelCentre(x, y));
        return walls;
    }

    private Film FilmAt(Vector2 uv)
    {
        uv = uv.PosMod(1f);
        float x = uv.X * Mathf.Tau, y = uv.Y * Mathf.Tau;
        var warp = new Vector2(
            Mathf.Sin(2 * y + 0.81f * Mathf.Cos(3 * x + y)) + 0.23f * Mathf.Sin(6 * x - 4 * y),
            Mathf.Cos(3 * x + 0.77f * Mathf.Sin(2 * y - x)) + 0.24f * Mathf.Cos(4 * x + 7 * y));
        float moisture = 0.52f * Mathf.Sin(2 * x - y + 0.55f * Mathf.Cos(3 * y))
            + 0.30f * Mathf.Cos(4 * y + x) + 0.18f * Mathf.Sin(4 * x + 3 * y);
        float tearing = 0.50f * Mathf.Cos(4 * x - 3 * y + 0.80f * Mathf.Sin(2 * y))
            + 0.30f * Mathf.Sin(2 * x + 5 * y) + 0.20f * Mathf.Cos(7 * x + 2 * y);
        float width = Mathf.Lerp(0.72f, 1.39f, Mathf.SmoothStep(-0.72f, 0.72f, moisture));
        float integrity = 1f - 0.91f * Mathf.SmoothStep(0.36f, 0.75f, tearing - 0.35f * moisture);
        return new(WallDistance(uv * FoamPeriod + 0.38f * warp), width, integrity);
    }

    private static float FitWallThickness(Film[] walls)
    {
        // Far-water shading uses this average. Fit the quantized channel without filling its transparent pores.
        double target = MeanFoamWall * 255d * walls.Length;
        float low = 0f, high = FoamPeriod;
        for (int pass = 0; pass < 20; pass++)
        {
            float mid = (low + high) * 0.5f;
            int sum = 0;
            foreach (var wall in walls) sum += wall.Value(mid);
            if (sum < target) low = mid;
            else high = mid;
        }
        return (low + high) * 0.5f;
    }
}
