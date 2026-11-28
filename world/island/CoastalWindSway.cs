using Godot;

internal static class CoastalWindSway
{
    private const float FrontWindowSeconds = 5.8f;
    private static readonly StringName WindHeading = "wind_heading";
    private static readonly StringName WindTravel = "wind_travel";
    private static readonly StringName WindSpeed = "wind_speed_mps";
    internal static float SwayStrength(this HorizontalWind wind) => Mathf.Min(wind.Speed / HorizontalWind.GaleSpeed, 1.6f);

    internal static Vector3 GustDisplacement(this HorizontalWind wind, Vector3 worldPoint, float seconds, float galeTravel)
    {
        if (wind.Speed == 0) return Vector3.Zero;
        var heading = wind.Heading;
        float gust = wind.GustAt(worldPoint, seconds);
        return new Vector3(heading.X, 0, heading.Y) * (galeTravel * wind.SwayStrength() * (0.30f + 0.70f * gust));
    }

    internal static float GustAt(this HorizontalWind wind, Vector3 worldPoint, float seconds)
    {
        if (wind.Speed == 0) return 0;
        float energy = Mathf.SmoothStep(0, 28f, wind.Speed);
        float along = new Vector2(worldPoint.X, worldPoint.Z).Dot(wind.Heading);
        float time = seconds - along / Mathf.Lerp(8f, 26f, energy);
        int window = Mathf.FloorToInt(time / FrontWindowSeconds);
        uint bits = FrontBits(window);
        float start = FrontStart(window, bits);
        float end;
        if (time < start)
        {
            end = start;
            bits = FrontBits(--window);
            start = FrontStart(window, bits);
        }
        else end = FrontStart(window + 1, FrontBits(window + 1));
        return Pulse((time - start) / (end - start), bits, energy);
    }

    // Displaced front boundaries can be sampled out of order by any receiver, including shader vertices.
    private static uint FrontBits(int window)
    {
        uint state = unchecked((uint)window * 747796405u + 2891336453u);
        uint word = unchecked(((state >> (int)((state >> 28) + 4)) ^ state) * 277803737u);
        return (word >> 22) ^ word;
    }

    private static float Draw(uint bits, int shift) => ((bits >> shift) & 255u) / 255f;

    private static float FrontStart(int window, uint bits) =>
        (window + 0.82f * Draw(bits, 0)) * FrontWindowSeconds;

    private static float Pulse(float progress, uint bits, float energy)
    {
        float chance = Mathf.Lerp(0.28f, 0.98f, energy);
        float threshold = Draw(bits, 24);
        float active = Mathf.SmoothStep(threshold - 0.05f, threshold + 0.05f, chance);
        float width = Mathf.Lerp(0.20f + 0.13f * energy, 0.48f + 0.32f * energy, Draw(bits, 8));
        float peakDraw = Draw(bits, 16);
        float peak = Mathf.Lerp(0.14f + 0.22f * energy, 0.52f + 0.48f * energy, peakDraw);
        float age = progress / width;
        return active * peak * Mathf.SmoothStep(0, 0.18f + 0.16f * peakDraw, age)
            * (1f - Mathf.SmoothStep(0.5f, 1f, age));
    }

    internal static void Bend(this HorizontalWind wind, GeometryInstance3D mesh, float galeTravel)
    {
        mesh.SetInstanceShaderParameter(WindHeading, wind.Heading);
        mesh.SetInstanceShaderParameter(WindTravel, wind.SwayStrength() * galeTravel);
        mesh.SetInstanceShaderParameter(WindSpeed, wind.Speed);
    }
}
