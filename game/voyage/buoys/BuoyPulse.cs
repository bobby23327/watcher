using Godot;
using System;

internal readonly record struct BuoyPulse(Color Color, int Count, double Period, double Duration)
{
    internal const double FlashSpacing = 0.68;
    private const double RiseSeconds = 0.045;
    private const double AfterglowSeconds = 0.145;
    private const float CutoffIntensity = 0.004f;

    internal float Evaluate(double time, double phase)
    {
        double cycle = PositiveModulo(time + phase, Period);
        int pulse = (int)(cycle / FlashSpacing);
        return pulse < Count ? EvaluateWindow(cycle - pulse * FlashSpacing, Duration, time + phase) : 0f;
    }

    internal static float EvaluateSingle(double elapsed, double duration, double time) =>
        EvaluateWindow(elapsed, duration, time);

    internal static Color NormalizeSignalLinear(Color srgbColor, float targetLuminance = 0.56f)
    {
        Color linear = srgbColor.SrgbToLinear();
        // Balance photometric brightness across dark maritime pigments (sea green / faded red vs warm white)
        // while keeping each route hue clearly recognizable.
        float luma = 0.2126f * linear.R + 0.7152f * linear.G + 0.0722f * linear.B;
        float gain = luma > 0.001f ? Mathf.Clamp(Mathf.Pow(targetLuminance / luma, 0.72f), 0.70f, 3.20f) : 1f;
        return new(linear.R * gain, linear.G * gain, linear.B * gain, 1f);
    }

    private static float EvaluateWindow(double localTime, double duration, double flickerTime)
    {
        if (localTime < 0d || localTime >= duration + AfterglowSeconds) return 0f;
        if (localTime < RiseSeconds)
        {
            float t = (float)(localTime / RiseSeconds);
            return t * t * (3f - 2f * t);
        }
        if (localTime <= duration)
        {
            float shimmer = 1f + 0.016f * MathF.Sin((float)(flickerTime * 13.7))
                + 0.010f * MathF.Sin((float)(flickerTime * 23.3));
            return Mathf.Min(1.02f, shimmer);
        }
        float tail = (float)((localTime - duration) / AfterglowSeconds);
        float afterglow = MathF.Exp(-4.4f * tail) * (1f - tail);
        return afterglow >= CutoffIntensity ? afterglow : 0f;
    }

    private static double PositiveModulo(double value, double modulus)
    {
        double remainder = value % modulus;
        return remainder < 0d ? remainder + modulus : remainder;
    }
}
