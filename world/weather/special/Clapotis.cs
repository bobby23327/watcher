using Godot;
using System;

internal static class Clapotis
{
    private const float Reflection = 0.79f;
    private const float PeakSharpening = 0.018f;
    private const float TangentialPinch = 0.035f;
    private const float EdgeAmplitudeLoss = 0.28f;
    private const float RiseSeconds = 2.5f;
    private const float Gravity = 9.81f;
    private const float MinWavelengthM = 12f, MaxWavelengthM = 48f;
    // Caps horizontal strain and keeps the inverse surface query single-valued near the wall.
    private const float MaximumSteepness = 0.25f;

    internal static void Begin(Span<Vector4> row, Vector2 wallCenter, Vector2 seawardNormal,
        float halfWallLength, float clock, float swellRms)
    {
        if (!wallCenter.IsFinite()) throw new ArgumentOutOfRangeException(nameof(wallCenter));
        if (!seawardNormal.IsFinite() || !seawardNormal.IsNormalized()) throw new ArgumentOutOfRangeException(nameof(seawardNormal));
        if (!float.IsFinite(halfWallLength) || halfWallLength <= 0) throw new ArgumentOutOfRangeException(nameof(halfWallLength));
        if (!float.IsFinite(clock) || clock < 0) throw new ArgumentOutOfRangeException(nameof(clock));
        if (!float.IsFinite(swellRms) || swellRms <= 0) throw new ArgumentOutOfRangeException(nameof(swellRms));
        float length = Mathf.Clamp(4 * halfWallLength, MinWavelengthM, MaxWavelengthM);
        float k = Mathf.Tau / length;
        row[0] = new(wallCenter.X, wallCenter.Y, seawardNormal.X, seawardNormal.Y);
        row[1] = new(k, Mathf.Sqrt(Gravity * k), Mathf.Min(Mathf.Sqrt(2) * swellRms, MaximumSteepness / k), clock);
        row[2] = new(halfWallLength, length, Reflection, PeakSharpening);
        row[3] = new(RiseSeconds, 0.75f * length, 1.3f * length, 1f / (5.5f * length));
        row[4] = new(TangentialPinch, EdgeAmplitudeLoss, 0, 0);
    }

    internal static Vector2 JetSource(ReadOnlySpan<Vector4> row) =>
        new Vector2(row[0].X, row[0].Y) + new Vector2(row[0].Z, row[0].W) * (0.5f * row[2].Y);

    internal static SeaWaveMotion Sample(ReadOnlySpan<Vector4> row, Vector2 p, float clock)
    {
        var normal = new Vector2(row[0].Z, row[0].W);
        var delta = p - new Vector2(row[0].X, row[0].Y);
        float d = delta.Dot(normal), side = delta.Cross(normal), age = clock - row[1].W;
        if (age <= 0 || d >= row[3].Z || d <= -0.8f || Mathf.Abs(side) >= row[2].X) return SeaWaveMotion.Identity;
        float space = Footprint(d, side, row[2].X, row[3]);
        if (space == 0 || age <= 0) return new(1, 0, Vector3.Zero, Vector3.Zero);
        float u = Mathf.Clamp(age / row[3].X, 0, 1);
        float weight = space * u * u * (3 - 2 * u);
        float rate = space * 6 * u * (1 - u) / row[3].X;
        var wave = MirrorPair(d, age, row[1], row[2], row[3].W);
        float sideFraction = side / row[2].X;
        float crest = Mathf.Max(wave.Y, 0f) / row[1].Z;
        float focus = 1f - row[4].Y * Mathf.SmoothStep(0, 1, Mathf.Abs(sideFraction));
        float pinch = -row[4].X * sideFraction * crest;
        var offset = focus * Components(normal, wave.X, wave.Y, pinch * Mathf.Max(wave.Y, 0f));
        var velocity = focus * Components(normal, wave.Z, wave.W, 2f * pinch * wave.W);
        return new(1 - weight, -rate, weight * offset, weight * velocity + rate * offset);
    }

    private static Vector3 Components(Vector2 normal, float across, float vertical, float along)
    {
        Vector2 orbit = normal * across + normal.Orthogonal() * along;
        return new(orbit.X, vertical, orbit.Y);
    }

    private static float Footprint(float distance, float side, float halfLength, Vector4 band)
    {
        // Across a thin wall the field terminates just inside the rock. Both ends feather on the wet face.
        float face = Mathf.SmoothStep(-Mathf.Min(0.8f, 0.2f * halfLength), 0f, distance);
        float seaward = 1f - Mathf.SmoothStep(band.Y, band.Z, distance);
        float along = 1f - Mathf.SmoothStep(0.52f * halfLength, halfLength, Mathf.Abs(side));
        return face * seaward * along;
    }

    // xy = normal orbit / height, zw = their time derivatives. The incident phase is mirrored at d=0.
    private static Vector4 MirrorPair(float d, float age, Vector4 mode, Vector4 wall, float inverseDecay)
    {
        var (si, ci) = MathF.SinCos(mode.X * d + mode.Y * age);
        var (sr, cr) = MathF.SinCos(mode.X * d - mode.Y * age);
        float r = wall.Z * Mathf.Exp(-Mathf.Max(d, 0f) * inverseDecay);
        float level = ci + r * cr;
        float peak = Mathf.Max(level, 0f);
        float vertical = mode.Y * (-si + r * sr);
        return mode.Z * new Vector4(-si - r * sr, level + wall.W * peak * peak,
            mode.Y * (-ci + r * cr), vertical * (1f + 2f * wall.W * peak));
    }
}
