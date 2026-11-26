using Godot;

public partial class SatelliteLandform : RefCounted
{
    public const int SkerryGeologySeed = 602817;
    public static readonly Vector2 Radii = new(19, 15);
    private static readonly Vector2 BridgeRadii = new(15.2f, 11.1f);
    public const float OuterReef = 1.235f;
    public Geology Cliff = new Geology();

    public void Build()
    {
        Cliff.Random.Seed = (ulong)SkerryGeologySeed;
        Cliff.Noise.Seed = SkerryGeologySeed;
        Cliff.Noise.Frequency = 1.0f;
        for (int row = -20; row <= 20; row++)
        {
            for (int col = -25; col <= 25; col++)
            {
                PlaceStack(row, col);
            }
        }
        Cliff.Joints.CloseInterior(Cliff.Rock, Cliff.Ground);
    }

    public static float Outline(Vector2 point) => Outline(point, Radii);

    internal static float Outline(Vector2 point, Vector2 size)
    {
        var towardsBridge = (point / BridgeRadii).Normalized().Dot(new Vector2(0.85f, -0.53f));
        float headland = 1f - Mathf.SmoothStep(0.15f, 0.9f, towardsBridge);
        var norm = point / BridgeRadii.Lerp(size, headland);
        var bearing = norm.Angle();
        var edge = 1.0f + 0.092f * Mathf.Cos(bearing * 3.0f + 1.24f);
        edge += 0.064f * Mathf.Sin(bearing * 5.0f - 0.53f) + 0.035f * Mathf.Cos(bearing * 9.0f);
        return norm.Length() / edge;
    }

    public void PlaceStack(int row, int col)
    {
        var radius = Geology.ColumnRadius;
        var origin = new Vector2(Geology.SqrThree * radius * (col + row * 0.5f), 1.5f * radius * row);
        var site = Cliff.Warp(origin);
        if (CoastalLayout.InBridgeGap(site + CoastalLayout.Horizontal(CoastalLayout.SatelliteOrigin)))
            return;
        var shore = Outline(site);
        var landingDist = site.DistanceTo(CoastalLayout.Horizontal(CoastalLayout.SatelliteLanding));
        var field = Cliff.Noise.GetNoise2Dv(site * 0.33f);
        var regions = IslandRegions.Satellite;
        bool reserved = regions.SupportsGround(site);
        var outerStack = shore > 1.0f + field * 0.065f && landingDist > 2.2f;
        if (outerStack && !reserved && (shore > OuterReef || field < 0.16f))
            return;
        var grade = CoastalLayout.RouteGrade(site, CoastalLayout.SatelliteClimb);
        float uncut = CapHeight(site, shore, field, grade.X, outerStack);
        float top = regions.At(site).Shape(uncut);
        var sheared = Mathf.SmoothStep(2.1f, 4.1f, grade.X);
        Cliff.ColumnInclination = new Vector2(-0.85f - field, 0.5f + field) * sheared;
        Cliff.BeddingTilt = new Vector2(0.38f, -0.62f) * sheared;
        var rim = Cliff.ColumnRim(new Vector2I(col, row));
        var cap = Cliff.EmitColumn(rim, site, top, uncut, regions);
        Cliff.Joints.Add(new Vector2I(col, row), site, rim, cap);
        if (!reserved && grade.X > 2.2f && top > 4.5f)
        {
            Cliff.Dressing.Scatter(Geology.CrownPeak(site, top), cap, field, Cliff.Random);
        }
    }

    public float CapHeight(Vector2 site, float shore, float field, float routeDistance, bool outerStack)
    {
        if (outerStack)
            return 0.55f + field * 3.2f + 1.6f * Mathf.Cos(site.X * 0.4f);
        var broad = 14.8f + 4.1f * (1.0f - shore * shore);
        var tooth = 9.0f * CoastalLayout.Ridge(site, new Vector2(-8, -3.7f), new Vector2(6.2f, 3.4f), -0.43f);
        tooth += 6.6f * CoastalLayout.Ridge(site, new Vector2(0.8f, 7.1f), new Vector2(5.4f, 2.6f), -0.32f);
        tooth += 7.0f * CoastalLayout.Ridge(site, new Vector2(2.4f, -7), new Vector2(4.3f, 2.6f), 0.42f);
        var rift = 10.1f * CoastalLayout.Ridge(site, new Vector2(5.0f, 3.8f), new Vector2(6.4f, 3.7f), 0.44f);
        var broken = Cliff.Random.RandfRange(-1.15f, 1.15f) + field * 3.1f;
        var lip = 5.7f * Mathf.SmoothStep(0.82f, 1.05f, shore);
        var top = Mathf.Snapped(broad + tooth - rift + broken - lip, 0.52f);
        if (routeDistance < 3.0f)
        {
            top = CoastalLayout.FeatherRoute(site, top, CoastalLayout.SatelliteClimb);
        }
        top = CoastalLayout.LevelLanding(site, top, CoastalLayout.SatelliteLanding);
        return CoastalLayout.LevelLanding(site, top, CoastalLayout.Lookout);
    }
}
