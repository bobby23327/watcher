using Godot;
using System;

[Tool]
public partial class ShelfProfile : Resource
{
    public const float SubmergedColumnFoot = -4.0f;
    public const float ContactMargin = 0.55f;
    public static readonly Vector2 DockLip = new Vector2(2.0f, 21.05f);
    public static readonly Vector2 QuayWestEdge = new Vector2(0.35f, 24.35f);
    public static readonly Vector2 SandAccess = new Vector2(-3.0f, 25.0f);
    [ExportGroup("Survey extent")]
    [Export(PropertyHint.Range, "130.0,320.0,1.0,suffix:m")]
    public float HalfSpan { get; set; } = 180.0f;
    [Export]
    public Vector2 OuterIsland { get; set; } = CoastalLayout.Horizontal(CoastalLayout.SatelliteOrigin);
    [Export]
    public Vector2 OuterIslandRadii { get; set; } = SatelliteLandform.Radii;
    [Export(PropertyHint.Range, "16.0,80.0,0.5,suffix:m")]
    public float DeepWater { get; set; } = 31.0f;
    [ExportGroup("Shell beach")]
    [Export]
    public Vector2 BankCentre { get; set; } = new Vector2(-10.0f, 22.25f);
    [Export(PropertyHint.Range, "5.0,20.0,0.1,suffix:m")]
    public float BeachWidth { get; set; } = 13.7f;
    [Export(PropertyHint.Range, "3.0,20.0,0.1,suffix:m")]
    public float BeachReach { get; set; } = 11.8f;
    [Export(PropertyHint.Range, "0.1,0.35,0.01")]
    public float ForeshoreGrade { get; set; } = 0.215f;
    [Export]
    public int SedimentSeed { get; set; } = 402153;
    private FastNoiseLite _noise = new FastNoiseLite();

    public void Prepare()
    {
        if (!(OuterIslandRadii.X > 0 && OuterIslandRadii.Y > 0))
            throw new InvalidOperationException("Both radii of the outer island must be positive.");
        if (!(HalfSpan > Mathf.Max(OuterIsland.Length() + OuterIslandRadii.Length(), 120.0f)))
            throw new InvalidOperationException("The shelf must extend beyond both islands and the 120 m survey area.");
        if (!(ForeshoreGrade > 0.0f && BeachWidth > 0.0f && BeachReach > 0.0f))
            throw new InvalidOperationException("The foreshore grade, beach width and reach must all be positive.");
        _noise.Seed = SedimentSeed;
        _noise.Frequency = 0.076f;
        _noise.FractalOctaves = 3;
    }

    public float HeightAt(Vector2 p)
    {
        var relief = _noise.GetNoise2Dv(p);
        var shoreDistance = ShelfDistance(p);
        var offshore = 1.0f - Mathf.Exp(-Mathf.Max(shoreDistance, 0.0f) / 66.0f);
        var depth = Mathf.Lerp(-2.68f, -DeepWater, offshore);
        depth += relief * Mathf.Lerp(0.7f, 4.9f, offshore);
        depth += Mathf.Sin(p.X * 0.135f - p.Y * 0.091f) * 1.12f * offshore;
        if (shoreDistance <= 0.0f)
        {
            depth = Mathf.Max(depth, SubmergedColumnFoot + ContactMargin);
        }
        return Deposit(p, depth - ChannelScour(p, shoreDistance), relief);
    }

    private float ShelfDistance(Vector2 p)
    {
        var radius = SiteLayout.FootprintRadius(p);
        var mainEdge = (radius - 1.235f) * SiteLayout.IslandRadii.Y;
        var secondary = SatelliteLandform.Outline(p - OuterIsland, OuterIslandRadii);
        var secondEdge = (secondary - 1.22f) * OuterIslandRadii.Y;
        return Mathf.Min(mainEdge, secondEdge);
    }

    private float ChannelScour(Vector2 p, float clearance)
    {
        var swale = (p - new Vector2(-28.2f, 20.9f)) / new Vector2(6.8f, 8.0f);
        return 5.4f * Mathf.Exp(-swale.LengthSquared()) * Mathf.SmoothStep(-0.2f, 2.1f, clearance);
    }

    public float SandExtent(Vector2 p)
    {
        var westernTip = BankCentre.X - BeachWidth * 0.96f;
        var easternTip = BankCentre.X + BeachWidth * 1.09f;
        var west = Mathf.SmoothStep(westernTip, westernTip + 6.0f, p.X);
        var east = 1.0f - Mathf.SmoothStep(easternTip - 5.0f, easternTip, p.X);
        var slope = 1.0f - Mathf.SmoothStep(3.5f, 14.0f, p.Y - SwashZ(p.X));
        return west * east * slope * Mathf.SmoothStep(BankCentre.Y - 8.2f, BankCentre.Y - 3.3f, p.Y);
    }

    public float SwashZ(float easting)
    {
        var offset = (easting - BankCentre.X) / BeachWidth;
        return BankCentre.Y + BeachReach * Mathf.Exp(-offset * offset);
    }

    private float Deposit(Vector2 p, float floorHeight, float relief)
    {
        var sand = SandExtent(p);
        if (sand < 0.001f)
            return floorHeight;
        var distance = SwashZ(p.X) - p.Y;
        var bank = Mathf.Min(2.16f, distance * ForeshoreGrade);
        bank += relief * 0.23f + 0.025f * Mathf.Sin(p.Y * 1.22f + 0.45f * p.X);
        var inlet = Mathf.Exp(-Mathf.Pow((p.X - 2.8f) / 2.15f, 2.0f)) * Mathf.SmoothStep(22.3f, 25.9f, p.Y);
        bank -= inlet * 3.25f + TidalRunout(p);
        var sandLevel = Mathf.Lerp(floorHeight, Mathf.Max(floorHeight, bank), sand);
        return LandAccess(p, sandLevel);
    }

    private float TidalRunout(Vector2 p)
    {
        var mainPool = (p - new Vector2(-15.4f, 30.5f)) / new Vector2(2.15f, 1.3f);
        var runnel = (p - new Vector2(-15.1f, 31.85f)) / new Vector2(0.58f, 2.7f);
        var easternPool = (p - new Vector2(-5.9f, 31.3f)) / new Vector2(1.42f, 0.79f);
        return 0.9f * Mathf.Exp(-mainPool.LengthSquared()) + 0.31f * Mathf.Exp(-runnel.LengthSquared()) + 0.47f * Mathf.Exp(-easternPool.LengthSquared());
    }

    private float LandAccess(Vector2 p, float height)
    {
        var front = AccessGrade(p, DockLip, height);
        return AccessGrade(p, QuayWestEdge, front);
    }

    private float AccessGrade(Vector2 p, Vector2 start, float height)
    {
        var centre = Geometry2D.GetClosestPointToSegment(p, start, SandAccess);
        var distance = centre.DistanceTo(p);
        var fraction = centre.DistanceTo(start) / start.DistanceTo(SandAccess);
        var grade = Mathf.Lerp(1.96f, 1.59f, fraction);
        var width = Mathf.Lerp(1.15f, 0.88f, fraction);
        return Mathf.Lerp(Mathf.Max(grade, height), height, Mathf.SmoothStep(width, width + 1.9f, distance));
    }
}
