using Godot;
using System;

internal readonly record struct LaunchHornReflector(VoyagePosition Origin, Vector2 WaterSide, float Reflectivity);

internal static class LaunchHornReflectors
{
    // Chart positions on the rock above the waterline. Each site's seaward face limits its return.
    private static readonly LaunchHornReflector[] Sites =
    {
        new(new(-55.293f, 3.018f, 42.830f), new Vector2(-0.026f, 0.991f).Normalized(), 0.21f), // WATCH harbour wall
        new(new(-61.069f, 2.400f, 39.931f), new Vector2(0.348f, 0.647f).Normalized(), 0.17f), // WATCH inner rock face
        new(new(37, 3.02f, 1538), new Vector2(-0.23f, -1).Normalized(), 0.23f), // Kittiwake north bluff
        new(new(-55, 1.78f, 1537), new Vector2(0.24f, -1).Normalized(), 0.18f) // Kittiwake northwestern rocks
    };

    internal static ReadOnlySpan<LaunchHornReflector> Faces => Sites;
}
