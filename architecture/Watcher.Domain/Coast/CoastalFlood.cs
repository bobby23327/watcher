using System;
using System.Collections.Generic;

namespace Watcher.Domain.Coast;

public static class CoastalFlood
{
    public const float MinimumPitDepthMeters = 0.02f;

    public static (float[] Barrier, float[] PitDepth) Bake(int width, int height, float[] terrain)
    {
        ArgumentNullException.ThrowIfNull(terrain);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(width);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(height);
        if (terrain.Length != checked(width * height))
            throw new ArgumentException("Terrain heights must cover the entire grid.", nameof(terrain));
        foreach (float elevation in terrain)
            if (!float.IsFinite(elevation))
                throw new ArgumentOutOfRangeException(nameof(terrain), "Every terrain elevation must be finite.");

        var barrier = new float[terrain.Length];
        Array.Fill(barrier, float.PositiveInfinity);
        var front = SeedOpenCoast(width, height, terrain, barrier);
        while (front.TryDequeue(out int cell, out float sill))
            VisitNeighbors(cell, sill, width, height, terrain, barrier, front);
        return (barrier, MeasurePits(terrain, barrier));
    }

    private static PriorityQueue<int, float> SeedOpenCoast(int width, int height, float[] terrain, float[] barrier)
    {
        var front = new PriorityQueue<int, float>();
        for (int row = 0; row < height; row++)
        for (int col = 0; col < width; col++)
        {
            if (row != 0 && row != height - 1 && col != 0 && col != width - 1) continue;
            int cell = row * width + col;
            barrier[cell] = terrain[cell];
            front.Enqueue(cell, terrain[cell]);
        }
        return front;
    }

    private static void VisitNeighbors(int cell, float sill, int width, int height, float[] terrain,
        float[] barrier, PriorityQueue<int, float> front)
    {
        int x = cell % width, z = cell / width;
        for (int row = Math.Max(0, z - 1); row <= Math.Min(height - 1, z + 1); row++)
        for (int col = Math.Max(0, x - 1); col <= Math.Min(width - 1, x + 1); col++)
        {
            int next = row * width + col;
            if (float.IsFinite(barrier[next])) continue;
            // The cheapest reachable sill leaves the heap first, so discovery is already final.
            barrier[next] = Math.Max(sill, terrain[next]);
            front.Enqueue(next, barrier[next]);
        }
    }

    private static float[] MeasurePits(float[] terrain, float[] barrier)
    {
        var depths = new float[terrain.Length];
        for (int i = 0; i < depths.Length; i++)
        {
            float capacity = barrier[i] - terrain[i];
            if (!float.IsFinite(capacity)) throw new ArgumentOutOfRangeException(nameof(terrain), "Pit capacity exceeds the supported range.");
            depths[i] = capacity < MinimumPitDepthMeters ? 0 : capacity;
        }
        return depths;
    }
}
