using Godot;
using System;
using System.Runtime.InteropServices;

internal readonly record struct WadingWaterColumn(float Surface, float Bed, Vector2 Velocity);

internal sealed class WadingBackground
{
    // Nine nodes span the entire window, including its edges, at two-metre intervals.
    internal const int Side = 9;
    internal const float TickSeconds = 1f / 60f;
    private const float MaxCourantSum = 0.85f;
    internal Vector2I Origin { get; }
    internal byte[] Pixels { get; } = new byte[Side * Side * 4 * sizeof(float)];
    internal int Substeps { get; }

    internal WadingBackground(Vector2I origin, Func<Vector2, WadingWaterColumn> sample)
    {
        ArgumentNullException.ThrowIfNull(sample);
        Origin = origin;
        var pixels = MemoryMarshal.Cast<byte, Vector4>(Pixels);
        var start = (Vector2)origin * PlayerWadingRipples.CellMeters;
        float maxDepth = 0, maxX = 0, maxZ = 0;
        for (int z = 0; z < Side; z++)
        for (int x = 0; x < Side; x++)
        {
            var position = start + new Vector2(x, z) * (PlayerWadingRipples.WidthMeters / (Side - 1));
            var water = sample(position);
            float depth = water.Surface - water.Bed;
            if (!float.IsFinite(depth) || !float.IsFinite(water.Bed) || !water.Velocity.IsFinite())
                throw new InvalidOperationException($"Nonfinite wading background at {position}.");
            pixels[z * Side + x] = new(depth, water.Velocity.X, water.Velocity.Y, water.Bed);
            maxDepth = Mathf.Max(maxDepth, depth);
            maxX = Mathf.Max(maxX, Mathf.Abs(water.Velocity.X));
            maxZ = Mathf.Max(maxZ, Mathf.Abs(water.Velocity.Y));
        }
        float speedSum = maxX + maxZ + 2 * Mathf.Sqrt(FiniteDepthWave.Gravity * maxDepth);
        Substeps = Math.Max(1, checked((int)Math.Ceiling(speedSum * TickSeconds / (PlayerWadingRipples.CellMeters * MaxCourantSum))));
    }
}
