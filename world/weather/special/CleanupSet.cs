using Godot;
using System;

internal static class CleanupSet
{
    private const int ParameterCount = 8;
    private const float Gravity = 9.81f, Period = 8f, FirstCrest = 29f;
    private const float CrestGain = 2.05f, HorizontalGain = 1.25f, SetupMeters = 0.45f;
    private const float LullLoss = 0.28f, FadeInSeconds = 2f;
    private static readonly Vector4 LullSeconds = new(0, 2, 20, 24);
    private static readonly Vector4 SetSeconds = new(22, 30, 55, 69);
    private static readonly Vector4 SetupSeconds = new(31, 36, 54, 60);
    // Full and outer half-width, then full and outer along-wave reach, in station metres.
    private static readonly Vector4 Reach = new(90, 140, 125, 160);
    private static readonly Vector2 SetupRadius = new(20, 60);

    internal static float Begin(Span<Vector4> row, Vector2 target, Vector2 heading, float clock, float swellRms)
    {
        if (row.Length < ParameterCount) throw new ArgumentException("The cleanup set needs eight parameter texels.", nameof(row));
        if (!target.IsFinite()) throw new ArgumentOutOfRangeException(nameof(target));
        if (!heading.IsFinite() || !heading.IsNormalized()) throw new ArgumentOutOfRangeException(nameof(heading));
        if (!float.IsFinite(clock)) throw new ArgumentOutOfRangeException(nameof(clock));
        if (!float.IsFinite(swellRms) || swellRms <= 0) throw new ArgumentOutOfRangeException(nameof(swellRms));
        float omega = Mathf.Tau / Period;
        float k = omega * omega / Gravity;
        float groupSpeed = Gravity / (2f * omega);
        row[0] = new(target.X, target.Y, heading.X, heading.Y);
        row[1] = new(clock, 1f / groupSpeed, k, omega);
        row[2] = new(swellRms * Mathf.Sqrt(2f) * CrestGain, HorizontalGain, FirstCrest, SetupMeters);
        row[3] = LullSeconds;
        row[4] = SetSeconds;
        row[5] = SetupSeconds;
        row[6] = Reach;
        row[7] = new(SetupRadius.X, SetupRadius.Y, LullLoss, FadeInSeconds);
        return clock + SetSeconds.W + Reach.W / groupSpeed;
    }

    internal static SeaWaveMotion Sample(ReadOnlySpan<Vector4> row, Vector2 p, float clock, bool withVelocity = true)
    {
        var heading = new Vector2(row[0].Z, row[0].W);
        var delta = p - new Vector2(row[0].X, row[0].Y);
        float age = clock - row[1].X, along = delta.Dot(heading);
        float local = age - along * row[1].Y;
        if (age <= 0 || local <= row[3].X || local >= row[4].W) return SeaWaveMotion.Identity;
        float lane = Falloff(heading.Cross(delta), row[6].X, row[6].Y) * Falloff(along, row[6].Z, row[6].W);
        if (lane == 0) return SeaWaveMotion.Identity;
        if (!withVelocity) return SurfaceOnly(row, delta, heading, age, local, along, lane);
        var visibility = Step(age, 0, row[7].W) * lane;
        var lull = Product(Window(local, row[3]), visibility) * row[7].Z;
        var body = Product(Window(local, row[4]), visibility);
        var setup = Product(Window(local, row[5]), visibility) * (row[2].W * Falloff(delta.Length(), row[7].X, row[7].Y));
        float phase = row[1].Z * along - row[1].W * (age - row[2].Z);
        var carrier = Carrier(phase, row[1].W, row[2], heading);
        // The packet replaces the background under its envelope. Its shoaling crest is counted only once.
        return new(1f - lull.X - body.X, -lull.Y - body.Y,
            carrier.Offset * body.X + Vector3.Up * setup.X,
            carrier.Velocity * body.X + carrier.Offset * body.Y + Vector3.Up * setup.Y);
    }

    private static SeaWaveMotion SurfaceOnly(ReadOnlySpan<Vector4> row, Vector2 delta, Vector2 heading,
        float age, float local, float along, float lane)
    {
        float visible = lane * Mathf.SmoothStep(0, row[7].W, age);
        float gain = 1 - visible * Level(local, row[3]) * row[7].Z;
        float body = visible * Level(local, row[4]);
        if (body == 0) return new(gain, 0, Vector3.Zero, Vector3.Zero);
        float setup = row[2].W * visible * Level(local, row[5]) * Falloff(delta.Length(), row[7].X, row[7].Y);
        var (s, c) = MathF.SinCos(row[1].Z * along - row[1].W * (age - row[2].Z));
        float height = row[2].X * body, horizontal = -s * height * row[2].Y;
        return new(gain - body, 0, new(heading.X * horizontal, c * height + setup, heading.Y * horizontal), Vector3.Zero);
    }

    private static float Level(float t, Vector4 window) =>
        Mathf.SmoothStep(window.X, window.Y, t) - Mathf.SmoothStep(window.Z, window.W, t);

    private static (Vector3 Offset, Vector3 Velocity) Carrier(float phase, float omega, Vector4 shape, Vector2 heading)
    {
        var (sine, cosine) = MathF.SinCos(phase);
        var horizontal = new Vector3(heading.X, 0, heading.Y) * shape.Y;
        return ((Vector3.Up * cosine - horizontal * sine) * shape.X,
            (Vector3.Up * sine + horizontal * cosine) * (shape.X * omega));
    }

    private static float Falloff(float distance, float inner, float outer) =>
        1f - Mathf.SmoothStep(inner, outer, Mathf.Abs(distance));

    // Each pair carries a scalar and its derivative with respect to the window coordinate.
    private static Vector2 Step(float x, float start, float end)
    {
        float t = Mathf.Clamp((x - start) / (end - start), 0f, 1f);
        return new(t * t * (3f - 2f * t), 6f * t * (1f - t) / (end - start));
    }

    private static Vector2 Window(float x, Vector4 edges) => Step(x, edges.X, edges.Y) - Step(x, edges.Z, edges.W);

    private static Vector2 Product(Vector2 a, Vector2 b) => new(a.X * b.X, a.Y * b.X + a.X * b.Y);
}
