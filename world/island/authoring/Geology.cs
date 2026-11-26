using Godot;

public partial class Geology : RefCounted
{
    public const float ColumnRadius = 0.81f;
    public const float Seabed = -4.0f;
    public const int HexSides = 6;
    public const int GeologySeed = 418304;
    public const float ReefLimit = 1.2f;
    public const float SqrThree = 1.7320508076f;
    public MeshBuilder Rock = new MeshBuilder();
    public MeshBuilder Ground = new MeshBuilder();
    public MeshBuilder CrownSurface { get; } = new();
    public ColumnDressing Dressing = new ColumnDressing();
    public BasaltJoints Joints { get; } = new();
    public RandomNumberGenerator Random = new RandomNumberGenerator();
    public FastNoiseLite Noise = new FastNoiseLite();
    public Vector2 BeddingTilt = Vector2.Zero;
    private const float CrownReliefLimit = 1.25f;
    private readonly record struct CrownGrade(float Height, float Offset, float Influence);
    public Vector2 ColumnInclination = Vector2.Zero;

    public void Build()
    {
        Random.Seed = (ulong)GeologySeed;
        Noise.Seed = GeologySeed;
        Noise.Frequency = 1.0f;
        for (int row = -29; row <= 29; row++)
        {
            for (int col = -41; col < 42; col++)
            {
                PlaceColumn(row, col);
            }
        }
        Joints.CloseInterior(Rock, Ground);
    }

    public void PlaceColumn(int row, int col)
    {
        var origin = new Vector2(SqrThree * ColumnRadius * (col + row * 0.5f), 1.5f * ColumnRadius * row);
        var site = Warp(origin);
        var radius = SiteLayout.FootprintRadius(site);
        var regions = IslandRegions.Main;
        bool reserved = regions.SupportsGround(site);
        if ((radius > ReefLimit && !reserved) || SiteLayout.UnderWestBridge(site) || CoastalLayout.InBridgeGap(site))
            return;
        var roughness = Noise.GetNoise2Dv(site * 0.13f);
        var isReef = !reserved && radius > 1.0f + Noise.GetNoise2Dv(site * 0.36f) * 0.045f;
        if (site.Y > 15.0f && SiteLayout.ClosestCutGrade(site).X < 2.0f)
        {
            isReef = false;
        }
        if (isReef && (radius > 1.03f && roughness + Random.Randf() * 0.48f < 0.32f))
            return;
        float uncut = CoastalLayout.ShoreCut(site, SummitHeight(site, radius, roughness, isReef));
        float top = regions.At(site).Shape(uncut);
        var baseRing = ColumnRim(new Vector2I(col, row));
        var upper = EmitColumn(baseRing, site, top, uncut, regions);
        Joints.Add(new Vector2I(col, row), site, baseRing, upper);
        if (top > 3 && !SiteLayout.ReservedSurface(site, SiteLayout.RouteFootprint.Excavation) && CoastalLayout.RouteGrade(site, CoastalLayout.MainApproach).X > 2.0f)
        {
            Dressing.Scatter(CrownPeak(site, top), upper, roughness, Random);
        }
    }

    public Vector2 Warp(Vector2 point)
    {
        var x = Noise.GetNoise2Dv(point * 0.105f + new Vector2(0.3f, 10)) * 1.95f;
        var z = Noise.GetNoise2Dv(point * 0.105f - new Vector2(4, 18)) * 1.5f;
        return point + new Vector2(x, z);
    }

    public float SummitHeight(Vector2 site, float radius, float roughness, bool reef)
    {
        var field = Noise.GetNoise2Dv(site * 0.33f + new Vector2(10, 6));
        var high = 13.6f + 7.3f * (1.0f - radius * radius) + 3.5f * roughness + field * 1.45f;
        var lip = Mathf.SmoothStep(0.82f, 1.03f, radius) * (5.2f + 3.9f * field);
        var terrace = Mathf.Snapped(high - lip + CoastalLayout.HeadlandRelief(site) + Random.RandfRange(-0.58f, 0.58f), 0.41f);
        if (reef)
            return Mathf.Lerp(2.3f, -1.3f, Mathf.SmoothStep(1.0f, ReefLimit, radius)) + 2.8f * field;
        var cut = CoastalLayout.FeatherRoute(site, terrace, CoastalLayout.MainApproach);
        cut = CoastalLayout.LevelLanding(site, cut, CoastalLayout.MainLanding);
        return SiteLayout.LocalSurface(site, cut);
    }

    public Vector2[] ColumnRim(Vector2I cell)
    {
        var rim = new Vector2[HexSides];
        for (int i = 0; i < rim.Length; i++)
        {
            var key = BasaltJoints.CornerKey(cell, i);
            rim[i] = Warp(new Vector2(key.X * SqrThree, key.Y) * (ColumnRadius * 0.5f));
        }
        return rim;
    }

    internal Vector3[] EmitColumn(Vector2[] outline, Vector2 site, float summit, float uncut, RegionGround regions)
    {
        var profile = SurveyCrown(outline, summit, uncut, regions);
        var tone = Random.RandfRange(0.8f, 1.17f);
        var lean = new Vector2(Mathf.Sin(site.Y * 0.15f) + 0.22f, Mathf.Cos(site.X * 0.17f)) * 0.45f;
        lean += ColumnInclination;
        var splits = new float[] { 0.0f, Random.RandfRange(0.28f, 0.46f), Random.RandfRange(0.66f, 0.83f), 1.0f };
        var current = RingAt(outline, site, Seabed, 0.94f, lean, 0.0f);
        for (int i = 1; i < splits.Length; i++)
        {
            var ratio = splits[i];
            var crown = i == splits.Length - 1;
            var level = Mathf.Lerp(Seabed, summit, ratio);
            var offset = lean * (1.0f - ratio);
            var lip = RingAt(outline, site, level - 0.07f, 0.98f, offset, ratio, profile);
            var edge = RingAt(outline, site, level, 0.92f, offset, ratio, profile, crown);
            ConnectFaces(current, lip, tone);
            ConnectFaces(lip, edge, tone * 1.14f);
            current = edge;
            if (!crown)
            {
                current = RingAt(outline, site, level + 0.065f, 0.975f, offset, ratio, profile);
                ConnectFaces(edge, current, tone * 0.57f);
            }
        }
        CapColumn(site, current, summit, tone);
        return current;
    }

    private static CrownGrade[] SurveyCrown(Vector2[] outline, float summit, float uncut, RegionGround regions)
    {
        var profile = new CrownGrade[outline.Length];
        for (int i = 0; i < outline.Length; i++)
        {
            var grade = regions.At(outline[i]);
            float offset = grade.Shape(uncut) - summit;
            // A terrace meets the deeper cliff across separate columns instead of stretching one crown into a blade.
            float influence = Mathf.Abs(offset) <= CrownReliefLimit ? grade.Influence : 0f;
            profile[i] = new CrownGrade(grade.Height, Mathf.Clamp(offset, -CrownReliefLimit, CrownReliefLimit), influence);
        }
        return profile;
    }

    private Vector3[] RingAt(Vector2[] outline, Vector2 site, float height, float scale, Vector2 offset,
        float fraction, CrownGrade[] profile = null, bool crown = false)
    {
        var result = new Vector3[outline.Length];
        for (int i = 0; i < outline.Length; i++)
        {
            var point = outline[i];
            var grade = profile?[i] ?? default;
            if (crown && grade.Influence == 1f)
            {
                result[i] = new Vector3(point.X, grade.Height, point.Y);
                continue;
            }
            float radius = crown ? Mathf.Lerp(scale, 1f, grade.Influence) : scale;
            var xz = site + (point - site) * radius + offset;
            float slant = Noise.GetNoise2Dv(point * 0.65f) * 0.12f + (point - site).Dot(BeddingTilt);
            float elevation = height + (slant * (1f - grade.Influence) + grade.Offset) * fraction;
            result[i] = new Vector3(xz.X, elevation, xz.Y);
        }
        return result;
    }

    public void ConnectFaces(Vector3[] lower, Vector3[] upper, float tone)
    {
        for (int i = 0; i < HexSides; i++)
        {
            var j = (i + 1) % HexSides;
            var faceTone = tone * (0.92f + 0.13f * Mathf.Abs(Mathf.Cos(i * 3.3f)));
            Rock.Quad(lower[i], upper[i], upper[j], lower[j], new Color(faceTone, faceTone, faceTone));
        }
    }

    public void CapColumn(Vector2 site, Vector3[] rim, float summit, float tone)
    {
        var peak = CrownPeak(site, summit);
        for (int i = 0; i < HexSides; i++)
        {
            var j = (i + 1) % HexSides;
            Rock.Triangle(peak, rim[j], rim[i], Colors.White * tone);
            Ground.Triangle(peak, rim[j], rim[i], Colors.White);
            CrownSurface.Triangle(peak, rim[j], rim[i], Colors.White);
        }
    }

    public static Vector3 CrownPeak(Vector2 site, float summit) => new(site.X, summit + 0.018f, site.Y);
}
