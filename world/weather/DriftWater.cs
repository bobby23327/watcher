using Godot;

public readonly record struct DriftWater(float Height, Vector2 Velocity);

public interface IDriftSea
{
    float SampleHeight(Vector2 worldXz);
    DriftWater SampleDrift(Vector2 worldXz);
    float MeanDepthAt(Vector2 worldXz);
    float WaveRmsMeters { get; }
}

internal static class ShoalCurrent
{
    // Same island ellipse, potential flow and two lee eddies as shoal_current.gdshaderinc.
    private static readonly Vector2 Radii = new(32.5f, 22.5f);

    internal static Vector2 At(Vector2 p, Vector2 wind, float clock, float storm)
    {
        var ellipse = p / Radii;
        float radiusSq = Mathf.Max(1, ellipse.LengthSquared());
        var radial = ellipse / Mathf.Sqrt(radiusSq);
        var incoming = wind / Radii;
        var deflected = incoming + (incoming - 2 * radial * incoming.Dot(radial)) / radiusSq;
        return (deflected * Radii + Eddy(p, wind, clock, -1) + Eddy(p, wind, clock, 1)) * Mathf.Lerp(0.96f, 2.05f, storm);
    }

    private static Vector2 Eddy(Vector2 p, Vector2 wind, float clock, int flank)
    {
        float wander = 4 * Mathf.Sin(clock * 0.11f + flank);
        var offset = p - wind * (36 + wander) - new Vector2(-wind.Y, wind.X) * (14 * flank);
        return new Vector2(-offset.Y, offset.X) * (flank * 0.18f * Mathf.Exp(-offset.LengthSquared() / 210));
    }
}
