using Godot;
using System;

internal static class RogueWave
{
    internal const int ModeCount = 6;
    internal const float FocusLeadSeconds = 12f;
    private const float TaperSeconds = 3f;
    private const float WindowSigmaSeconds = 3.2f;
    private const float PeakLengthM = 72f;
    private const float FocusAmplitudeInRms = 7f;
    private const float MaximumOrbitalSteepness = 0.42f;
    private const float MaximumOrbitFraction = 0.8f;
    private const float TroughDepthFraction = 0.28f;
    private const float BackgroundSuppression = 0.96f;
    private const float AlongSigmaM = 54f, AcrossSigmaM = 42f, TroughSigmaM = 10f;
    private const float OuterSigmaSquared = 25f, EdgeSigmaSquaredRange = 9f;
    private const int FirstMode = 4;
    private static readonly float[] LengthsM = [48f, 57f, 65f, PeakLengthM, 82f, 96f];
    private static readonly float[] AnglesRad = [-0.18f, 0.13f, -0.07f, 0f, 0.09f, -0.12f];
    private static readonly float[] Weights = [0.07f, 0.12f, 0.20f, 0.27f, 0.21f, 0.13f];

    internal static float Begin(Span<Vector4> row, Vector2 target, Vector2 heading, float clock, float swellRms)
    {
        if (row.Length < FirstMode + ModeCount) throw new ArgumentException("Missing rogue-wave mode slots.", nameof(row));
        if (!target.IsFinite()) throw new ArgumentOutOfRangeException(nameof(target));
        if (!heading.IsNormalized()) throw new ArgumentOutOfRangeException(nameof(heading));
        if (!float.IsFinite(clock) || clock < 0) throw new ArgumentOutOfRangeException(nameof(clock));
        if (!float.IsFinite(swellRms) || swellRms < 0) throw new ArgumentOutOfRangeException(nameof(swellRms));
        float k = Mathf.Tau / PeakLengthM;
        float speed = Mathf.Sqrt(FftSeaSpectrum.Gravity / k);
        float amplitude = swellRms * FocusAmplitudeInRms;
        float focus = clock + FocusLeadSeconds;
        row[0] = new(target.X, target.Y, focus, amplitude);
        row[1] = new(heading.X, heading.Y, 0.5f * speed, speed);
        float meanK = WriteModes(row, heading);
        float orbit = Mathf.Min(MaximumOrbitFraction * amplitude, MaximumOrbitalSteepness / meanK);
        row[2] = new(1f / (AlongSigmaM * AlongSigmaM), 1f / (AcrossSigmaM * AcrossSigmaM),
            1f / (WindowSigmaSeconds * WindowSigmaSeconds), orbit);
        row[3] = new(Mathf.Min(0.5f * k * amplitude, 0.18f) * amplitude, TroughDepthFraction * amplitude,
            0.5f * PeakLengthM, 1f / (TroughSigmaM * TroughSigmaM));
        return focus + FocusLeadSeconds;
    }

    private static float WriteModes(Span<Vector4> row, Vector2 heading)
    {
        float meanK = 0;
        for (int i = 0; i < ModeCount; i++)
        {
            float k = Mathf.Tau / LengthsM[i];
            var vector = heading.Rotated(AnglesRad[i]) * k;
            row[FirstMode + i] = new(vector.X, vector.Y, Mathf.Sqrt(FftSeaSpectrum.Gravity * k), Weights[i]);
            meanK += Weights[i] * k;
        }
        return meanK;
    }

    internal static SeaWaveMotion Sample(ReadOnlySpan<Vector4> row, Vector2 p, float clock, bool withVelocity = true)
    {
        var focus = row[0];
        float t = clock - focus.Z;
        if (Mathf.Abs(t) >= FocusLeadSeconds || focus.W == 0) return SeaWaveMotion.Identity;
        var relative = p - new Vector2(focus.X, focus.Y);
        var heading = new Vector2(row[1].X, row[1].Y);
        var window = Envelope(row, relative, heading, t);
        if (window.X == 0) return SeaWaveMotion.Identity;
        var offset = Vector3.Zero;
        var velocity = Vector3.Zero;
        for (int i = 0; i < ModeCount; i++)
            AddMode(row[FirstMode + i], relative, t, focus.W, row[3].X, row[2].W, withVelocity, ref offset, ref velocity);
        AddTrough(relative.Dot(heading) - row[1].W * t, row[1].W, row[3], ref offset, ref velocity);
        return new(1f - BackgroundSuppression * window.X, -BackgroundSuppression * window.Y,
            offset * window.X, velocity * window.X + offset * window.Y);
    }

    private static Vector2 Envelope(ReadOnlySpan<Vector4> row, Vector2 relative, Vector2 heading, float t)
    {
        float along = relative.Dot(heading) - row[1].Z * t;
        float across = heading.Cross(relative);
        var variance = row[2];
        float r2 = along * along * variance.X + across * across * variance.Y;
        if (r2 >= OuterSigmaSquared) return Vector2.Zero;
        float gaussian = Mathf.Exp(-0.5f * (r2 + t * t * variance.Z));
        float rim = Math.Min(1f, (OuterSigmaSquared - r2) / EdgeSigmaSquaredRange);
        float spatial = rim * rim * (3f - 2f * rim);
        float spatialRate = 12f * rim * (1f - rim) * along * variance.X * row[1].Z / EdgeSigmaSquaredRange;
        float edge = Mathf.Clamp((FocusLeadSeconds - Mathf.Abs(t)) / TaperSeconds, 0f, 1f);
        float taper = edge * edge * (3f - 2f * edge);
        float taperRate = -Mathf.Sign(t) * 6f * edge * (1f - edge) / TaperSeconds;
        float value = gaussian * taper * spatial;
        return new(value, value * (along * variance.X * row[1].Z - t * variance.Z)
            + gaussian * (taperRate * spatial + taper * spatialRate));
    }

    private static void AddMode(Vector4 mode, Vector2 relative, float t, float amplitude, float harmonic, float orbit,
        bool withVelocity, ref Vector3 offset, ref Vector3 velocity)
    {
        float invK = FftSeaSpectrum.Gravity / (mode.Z * mode.Z);
        var (s, c) = MathF.SinCos(mode.X * relative.X + mode.Y * relative.Y - mode.Z * t);
        float horizontal = -orbit * s * mode.W * invK;
        offset.X += mode.X * horizontal;
        offset.Y += mode.W * (amplitude * c + harmonic * (c * c - s * s));
        offset.Z += mode.Y * horizontal;
        if (!withVelocity) return;
        float horizontalRate = orbit * c * mode.W * mode.Z * invK;
        float verticalRate = mode.W * mode.Z * s * (amplitude + 4f * harmonic * c);
        velocity.X += mode.X * horizontalRate;
        velocity.Y += verticalRate;
        velocity.Z += mode.Y * horizontalRate;
    }

    private static void AddTrough(float along, float phaseSpeed, Vector4 shape, ref Vector3 offset, ref Vector3 velocity)
    {
        float distance = along - shape.Z;
        float depth = -shape.Y * Mathf.Exp(-0.5f * distance * distance * shape.W);
        offset.Y += depth;
        velocity.Y += depth * distance * shape.W * phaseSpeed;
    }
}
