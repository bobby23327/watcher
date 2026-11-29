using Godot;
using System;

internal readonly record struct VoyageObstacleWaterForcing(Vector2 Primary, Vector2 Secondary, float PrimaryEnergy,
    float WaveBlocking, float WaterElevation)
{
    private const float HeadingStepRadians = Mathf.Pi / 90f;
    private const float EnergyStep = 0.025f;
    private const float TideStepMeters = 0.125f;
    private const float ScatteringLowTide = -1f;
    private const float ScatteringHighTide = 1.25f;
    private const float LowTideLoss = 0.50f;
    private const float HighTideLoss = 0.70f;

    internal static VoyageObstacleWaterForcing From(OffshoreSwellState swell, float tide)
    {
        float peak = Mathf.Max(swell.Primary.SignificantHeightMeters, swell.Secondary.SignificantHeightMeters);
        float primaryEnergy = peak > 0f ? EnergyFraction(swell, peak) : 0f;
        float level = Mathf.Snapped(tide, TideStepMeters);
        float blocking = peak > 0f ? Mathf.Lerp(LowTideLoss, HighTideLoss,
            Mathf.SmoothStep(ScatteringLowTide, ScatteringHighTide, level)) : 0f;
        return new(primaryEnergy > 0f ? SnapHeading(swell.Primary.Heading) : Vector2.Zero,
            peak > 0f && primaryEnergy < 1f ? SnapHeading(swell.Secondary.Heading) : Vector2.Zero,
            primaryEnergy, blocking, level);
    }

    private static Vector2 SnapHeading(Vector2 heading) =>
        Vector2.Right.Rotated(Mathf.Snapped(heading.Angle(), HeadingStepRadians));

    private static float EnergyFraction(OffshoreSwellState swell, float scale)
    {
        float a = swell.Primary.SignificantHeightMeters / scale, b = swell.Secondary.SignificantHeightMeters / scale;
        return Mathf.Clamp(Mathf.Snapped(a * a / (a * a + b * b), EnergyStep), 0f, 1f);
    }

    internal Vector2 Combine(Vector2 primary, Vector2 secondary)
    {
        float a = 1f - WaveBlocking * primary.X, b = 1f - WaveBlocking * secondary.X;
        float residualEnergy = LerpEnergy(a, b);
        return new(1f - residualEnergy, LerpEnergy(primary.Y, secondary.Y));
    }

    private float LerpEnergy(float a, float b) => MathF.Sqrt(Mathf.Lerp(b * b, a * a, PrimaryEnergy));
}
