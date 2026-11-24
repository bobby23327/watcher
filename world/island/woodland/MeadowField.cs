using Godot;
using System;

public sealed class MeadowField
{
    public static readonly Godot.Collections.Array<Vector2> BridgeRoute = new() { new Vector2(-16.4f, 5.8f), new Vector2(-20, 12), new Vector2(-36, 29) };
    public const float BridgeClearance = 2.65f;
    public const float LowWaterLimit = 4.1f;
    private static readonly Vector2 WestHollowCentre = new(-10.4f, 11.4f);
    private static readonly Vector2 WestHollowRadii = new(12.2f, 6.9f);
    public static readonly Godot.Collections.Array<Godot.Collections.Array<Vector2>> Hollows = new()
    {
        new Godot.Collections.Array<Vector2> { WestHollowCentre, WestHollowRadii },
        new Godot.Collections.Array<Vector2> { new Vector2(8.2f, -7.5f), new Vector2(11.3f, 6.8f) },
        new Godot.Collections.Array<Vector2> { new Vector2(-15.1f, -5.8f), new Vector2(8.5f, 6.8f) },
        new Godot.Collections.Array<Vector2> { new Vector2(16.9f, 5.6f), new Vector2(8.9f, 7.5f) },
        new Godot.Collections.Array<Vector2> { new Vector2(-6.2f, -6.6f), new Vector2(7.4f, 4.8f) }
    };
    public FastNoiseLite Noise = new FastNoiseLite();
    private float _reach;

    public MeadowField(int seedValue, float reach)
    {
        if (!(reach > 0.0f))
            throw new InvalidOperationException("Meadow footprint must be positive.");
        Noise.Seed = seedValue;
        Noise.Frequency = 0.19f;
        _reach = reach;
    }

    public float Strength(Vector3 point)
    {
        var xz = new Vector2(point.X, point.Z);
        var margin = -float.PositiveInfinity;
        foreach (Godot.Collections.Array hollow in Hollows)
        {
            var offset = (xz - (Vector2)hollow[0]) / (Vector2)hollow[1];
            margin = Mathf.Max(margin, 1.0f - offset.Length() / _reach);
        }
        return margin + 0.33f * Noise.GetNoise2Dv(xz) + 0.09f * Noise.GetNoise2Dv(xz * 3.3f);
    }

    public bool AllowsGrowth(Vector3 point)
    {
        var xz = new Vector2(point.X, point.Z);
        if (point.Y < LowWaterLimit || SiteLayout.ReservedSurface(xz))
            return false;
        for (int i = 0; i < BridgeRoute.Count - 1; i++)
        {
            var nearest = Geometry2D.GetClosestPointToSegment(xz, BridgeRoute[i], BridgeRoute[i + 1]);
            if (nearest.DistanceTo(xz) < BridgeClearance)
                return false;
        }
        return true;
    }

    public static float WestHollowInfluence(Vector3 point)
    {
        var xz = new Vector2(point.X, point.Z);
        var radius = ((xz - WestHollowCentre) / WestHollowRadii).Length();
        return 1f - Mathf.SmoothStep(0.78f, 1.13f, radius);
    }

    public float WestHollowExposure(Vector3 point, float strength)
    {
        var influence = WestHollowInfluence(point);
        if (influence == 0) return 0;
        var xz = new Vector2(point.X, point.Z);
        var patch = Mathf.SmoothStep(-0.38f, 0.38f, Noise.GetNoise2Dv(xz * 1.65f));
        var edge = 1f - Mathf.SmoothStep(0.04f, 0.6f, strength);
        return influence * (0.73f * patch + 0.27f * edge);
    }
}
