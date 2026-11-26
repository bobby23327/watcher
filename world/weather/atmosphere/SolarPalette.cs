using Godot;
using System;

internal static class SolarPalette
{
    internal static Color Lerp(Color start, Color end, float weight)
    {
        if (!(weight >= 0f && weight <= 1f)) throw new ArgumentOutOfRangeException(nameof(weight));
        if (weight == 0f || start == end) return start;
        if (weight == 1f) return end;
        Vector3 first = ToOklab(start.SrgbToLinear());
        Vector3 last = ToOklab(end.SrgbToLinear());
        return ToLinear(first.Lerp(last, weight), Mathf.Lerp(start.A, end.A, weight)).LinearToSrgb();
    }

    private static Vector3 ToOklab(Color linear)
    {
        float l = MathF.Cbrt(0.41222147f * linear.R + 0.53633254f * linear.G + 0.05144599f * linear.B);
        float m = MathF.Cbrt(0.21190350f * linear.R + 0.68069955f * linear.G + 0.10739696f * linear.B);
        float s = MathF.Cbrt(0.08830246f * linear.R + 0.28171884f * linear.G + 0.62997870f * linear.B);
        return new Vector3(0.21045426f * l + 0.79361779f * m - 0.00407205f * s,
            1.97799850f * l - 2.42859221f * m + 0.45059371f * s,
            0.02590404f * l + 0.78277177f * m - 0.80867577f * s);
    }

    private static Color ToLinear(Vector3 lab, float alpha)
    {
        float l = Cube(lab.X + 0.39633778f * lab.Y + 0.21580376f * lab.Z);
        float m = Cube(lab.X - 0.10556135f * lab.Y - 0.06385417f * lab.Z);
        float s = Cube(lab.X - 0.08948418f * lab.Y - 1.29148555f * lab.Z);
        return new Color(Mathf.Max(0f, 4.07674166f * l - 3.30771159f * m + 0.23096993f * s),
            Mathf.Max(0f, -1.26843800f * l + 2.60975740f * m - 0.34131940f * s),
            Mathf.Max(0f, -0.00419609f * l - 0.70341861f * m + 1.70761470f * s), alpha);
    }

    private static float Cube(float value) => value * value * value;
}
