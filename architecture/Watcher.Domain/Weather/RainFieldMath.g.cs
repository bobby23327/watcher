// Generated from rain_field_math.gdshaderinc by tools/generate_rain_field.ps1.
using System;

namespace Watcher.Domain.Weather;

public static class RainFieldMath
{
    public static float Smooth(float low, float high, float value)
    {
        float t = Math.Clamp((value - low) / (high - low), 0.0f, 1.0f);
        return t * t * (3.0f - 2.0f * t);
    }

    public static float ShowerBase()
    {
        return 1200.0f;
    }

    public static float ShowerEdge()
    {
        return 1650.0f;
    }

    public static float FallHeight(float height)
    {
        return MathF.Max(0.0f, height);
    }

    public static float Shower(float east, float south, float height, float tilt_east, float tilt_south, float peak)
    {
        if (height >= ShowerBase()) return 0.0f;
        float fall = ShowerBase() - FallHeight(height);
        float x = east - tilt_east * fall;
        float z = south - tilt_south * fall;
        float radius_squared = x * x + z * z;
        if (radius_squared >= ShowerEdge() * ShowerEdge()) return 0.0f;
        return peak * (1.0f - Smooth(500.0f, ShowerEdge(), MathF.Sqrt(radius_squared)));
    }

    public static float HpTop()
    {
        return 4600.0f;
    }

    public static float HpDrop(float height)
    {
        return FallHeight(height) - 1400.0f;
    }

    public static float Axis(float east, float south, float axis_east, float axis_south)
    {
        return east * axis_east + south * axis_south;
    }

    public static float HpAlong(float east, float south, float axis_east, float axis_south, float tilt_east, float tilt_south, float drop)
    {
        return Axis(east, south, axis_east, axis_south) + (Axis(tilt_east, tilt_south, axis_east, axis_south) + 0.55f) * drop;
    }

    public static float HpCross(float east, float south, float axis_east, float axis_south, float tilt_east, float tilt_south, float drop)
    {
        return Axis(east, south, -axis_south, axis_east) + (Axis(tilt_east, tilt_south, -axis_south, axis_east) - 0.16f) * drop;
    }

    public static float HpLobe(float east, float south, float centre_east, float centre_south, float radius_east, float radius_south)
    {
        float x = (east - centre_east) / radius_east;
        float z = (south - centre_south) / radius_south;
        return 1.0f - Smooth(0.22f, 1.0f, x * x + z * z);
    }

    public static float HpRate(float height, float coverage, float peak)
    {
        return peak * coverage * (1.0f - Smooth(3000.0f, HpTop(), height));
    }

    public static float WallBendReach()
    {
        return 440.0f;
    }

    public static float WallRainStart()
    {
        return -50.0f;
    }

    public static float WallFullStrengthDepth()
    {
        return 500.0f;
    }

    public static float WallRainEnvelope(float depth)
    {
        return Smooth(WallRainStart(), WallFullStrengthDepth(), depth);
    }

    public static float WallDepth(float flat_depth, float along_km, float broad_phase, float fine_phase)
    {
        float broad = 320.0f * MathF.Sin(along_km * 0.69f + broad_phase);
        float fine = 120.0f * MathF.Sin(along_km * 2.05f + fine_phase);
        return flat_depth + broad + fine;
    }

    public static float WallRate(float flat_depth, float normal, float along_km, float strength, float broad_phase, float fine_phase, float slow_phase, float gust_phase)
    {
        if (strength <= 0.0f || flat_depth + WallBendReach() <= WallRainStart()) return 0.0f;
        float depth = WallDepth(flat_depth, along_km, broad_phase, fine_phase);
        if (depth <= WallRainStart()) return 0.0f;
        float slow = MathF.Sin(along_km * 1.8f + slow_phase);
        float gust = MathF.Sin(normal * 0.01f + along_km * 1.45f + gust_phase + 0.65f * slow);
        float band = 0.5f + 0.5f * (0.77f * gust + 0.23f * slow);
        return strength * WallRainEnvelope(depth) * (22.0f + 48.0f * band);
    }

    public static float InfluenceWeight(float distance_squared, float radius, float feather, float strength)
    {
        if (radius == 0.0f) return strength;
        if (distance_squared >= radius * radius) return 0.0f;
        float core = radius - feather;
        if (distance_squared <= core * core) return strength;
        return strength * (1.0f - Smooth(core, radius, MathF.Sqrt(distance_squared)));
    }

    public static float ApplyInfluence(float current, float target, float weight, bool at_least)
    {
        return at_least ? MathF.Max(current, target * weight) : current + (target - current) * weight;
    }

    public static float OpticalTop()
    {
        return 4600.0f;
    }

    public static float Extinction(float rate, float height)
    {
        return 0.000045f * rate * (1.0f - Smooth(1100.0f, OpticalTop(), height));
    }

    public static float WhiteoutExtinction(float rate, float distance_squared, float envelope)
    {
        if (rate <= 0.0f || envelope <= 0.0f) return 0.0f;
        return 0.036f * envelope * (1.0f - Smooth(625.0f, 3600.0f, distance_squared));
    }

    public static float HandoffStart()
    {
        return 70.0f;
    }

    public static float HandoffEnd()
    {
        return 110.0f;
    }

    public static float Handoff(float distance_m)
    {
        return Smooth(HandoffStart(), HandoffEnd(), distance_m);
    }
}
