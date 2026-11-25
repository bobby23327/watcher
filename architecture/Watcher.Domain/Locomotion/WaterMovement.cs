using System;

namespace Watcher.Domain.Locomotion;

public enum WaterMedium { Land, Surface, Diving }

public sealed class WaterMovement
{
    public const float ChestDepth = 1.24f;
    public const float WadingDepth = 0.89f;
    public WaterMedium Medium { get; private set; }
    public float Depth { get; private set; }

    public void Place(float depth, float eyeHeight)
    {
        if (!float.IsFinite(eyeHeight) || eyeHeight <= 0) throw new ArgumentOutOfRangeException(nameof(eyeHeight));
        Depth = FiniteDepth(depth);
        Medium = depth > eyeHeight ? WaterMedium.Diving : WaterMedium.Land;
    }

    public void Observe(float depth, LocomotionInput input)
    {
        Depth = FiniteDepth(depth);
        if (depth < WadingDepth || Medium == WaterMedium.Land && depth < ChestDepth)
            Medium = WaterMedium.Land;
        else if (input.Lift < 0 || Medium == WaterMedium.Diving && depth > ChestDepth)
            Medium = WaterMedium.Diving;
        else
            Medium = WaterMedium.Surface;
    }

    private static float FiniteDepth(float value) => float.IsFinite(value)
        ? value : throw new ArgumentOutOfRangeException(nameof(value));
}
