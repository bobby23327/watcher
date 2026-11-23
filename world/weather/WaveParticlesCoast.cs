using Godot;

[Tool]
public partial class WaveParticlesCoast : RefCounted
{
    public static readonly Vector2 MainRadiiM = new Vector2(32.5f, 22.5f);
    public static readonly Vector2 SkerryCenterM = new Vector2(-48.0f, 36.0f);
    public static readonly Vector2 SkerryRadiiM = new Vector2(15.2f, 11.1f);
    public static readonly Vector2 SandCenterM = new Vector2(-10.0f, 22.0f);
    public static readonly Vector2[] SandSurvey = new Vector2[]
    {
        new Vector2(-11, 0),
        new Vector2(-9, 2.7f),
        new Vector2(-7, 7.95f),
        new Vector2(-4, 11.25f),
        new Vector2(0, 12.75f),
        new Vector2(4, 11.18f),
        new Vector2(7, 8.78f),
        new Vector2(10, 5.1f),
        new Vector2(11, 4.43f),
        new Vector2(12, -7),
        new Vector2(-11, -7)
    };

    public static float DistanceM(Vector2 point)
    {
        return Mathf.Min(MainDistance(point), Mathf.Min(SkerryDistance(point), SandDistance(point)));
    }

    private static float MainDistance(Vector2 p)
    {
        var angle = Mathf.Atan2(p.Y, p.X);
        var contour = 1.0f + 0.035f * Mathf.Sin(5.0f * angle + 1.0f) + 0.052f * Mathf.Sin(3.0f * angle);
        var inletZ = (p.Y - 2.0f) / 4.2f;
        var cleft = (1.0f - Mathf.SmoothStep(-28.0f, -17.0f, p.X)) * Mathf.Exp(-inletZ * inletZ);
        return ((p / MainRadiiM).Length() - contour) * 26.0f + 5.5f * cleft;
    }

    private static float SkerryDistance(Vector2 p)
    {
        var local = (p - SkerryCenterM) / SkerryRadiiM;
        var angle = local.Angle();
        var contour = 1.0f + 0.092f * Mathf.Cos(3.0f * angle + 1.24f) + 0.064f * Mathf.Sin(5.0f * angle - 0.53f) + 0.035f * Mathf.Cos(9.0f * angle);
        return (local.Length() - contour) * Mathf.Min(SkerryRadiiM.X, SkerryRadiiM.Y);
    }

    private static float SandDistance(Vector2 p)
    {
        var local = p - SandCenterM;
        var bounds = Mathf.Max(Mathf.Abs(local.X) - 12.0f, Mathf.Abs(local.Y - 2.8f) - 10.0f);
        if (bounds > 18.0f)
            return bounds;
        var nearest = float.PositiveInfinity;
        Vector2 previous = SandSurvey[^1];
        foreach (Vector2 next in SandSurvey)
        {
            var edge = Geometry2D.GetClosestPointToSegment(local, previous, next);
            nearest = Mathf.Min(nearest, local.DistanceSquaredTo(edge));
            previous = next;
        }
        return Geometry2D.IsPointInPolygon(local, SandSurvey) ? -Mathf.Sqrt(nearest) : Mathf.Sqrt(nearest);
    }
}
