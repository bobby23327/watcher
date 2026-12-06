using Godot;
using System;
using BitOperations = System.Numerics.BitOperations;

internal sealed partial class OceanHillSystem
{
    private const float RollingSlopeShare = 0.70f;
    private const float ResidentSlopeShare = 0.74f;

    private static float ExactDirectionalSlopeBound(ReadOnlySpan<Vector4> waves)
    {
        int count = waves.Length;
        if (count == 0) return 0f;
        // max_{|u|=1} sum_i |v_i · u| equals max_{s in {+1} x {+1,-1}^{N-1}} |sum_i s_i v_i|.
        Span<Vector2> slopes = stackalloc Vector2[count];
        for (int i = 0; i < count; i++) slopes[i] = new Vector2(waves[i].X, waves[i].Y) * Mathf.Abs(waves[i].Z);
        int combinations = 1 << (count - 1);
        float maxSquared = 0f;
        for (int mask = 0; mask < combinations; mask++)
        {
            Vector2 sum = slopes[0];
            for (int i = 1; i < count; i++)
                sum += ((mask & (1 << (i - 1))) != 0 ? -1f : 1f) * slopes[i];
            maxSquared = Mathf.Max(maxSquared, sum.LengthSquared());
        }
        return Mathf.Sqrt(maxSquared);
    }

    private static float LimitRollingWaves(Span<Vector4> waves, float budget)
    {
        float bound = ExactDirectionalSlopeBound(waves);
        if (bound <= budget || bound == 0f) return bound;
        float gain = budget / bound;
        for (int i = 0; i < waves.Length; i++) waves[i].Z *= gain;
        return budget;
    }

    private static Vector2 OverlappingSlopes(OceanHillEntity a, OceanHillEntity b, bool periodic)
    {
        var d = a.Center - b.Center;
        if (periodic) d = NearestImage(d);
        float distanceSq = d.LengthSquared(), max = a.Radius + b.Radius;
        if (distanceSq >= max * max) return Vector2.Zero;
        if (distanceSq == 0f) return new(a.MaximumGradient(), b.MaximumGradient());
        float distance = Mathf.Sqrt(distanceSq);
        var axis = d / distance;
        float reachA = a.SupportAlong(axis), reachB = b.SupportAlong(axis);
        if (distance >= reachA + reachB) return Vector2.Zero;
        // Where two supports meet, neither hill can reach radii that lie beyond the other's projection.
        return new(a.MaximumGradient(Mathf.Max(0f, (distance - reachB) / reachA)),
            b.MaximumGradient(Mathf.Max(0f, (distance - reachA) / reachB)));
    }

    private static float MaxCliqueWeight(ulong candidates, ReadOnlySpan<ulong> adjacency, ReadOnlySpan<float> weights)
    {
        if (candidates == 0) return 0f;
        int first = BitOperations.TrailingZeroCount(candidates);
        ulong rest = candidates & ~(1UL << first);
        float withFirst = weights[first] + MaxCliqueWeight(rest & adjacency[first], adjacency, weights);
        if ((rest & ~adjacency[first]) == 0) return withFirst;
        return Mathf.Max(withFirst, MaxCliqueWeight(rest, adjacency, weights));
    }

    private static void LimitOverlaps(Span<OceanHillEntity> entities, float budget, Span<ulong> adjacency)
    {
        int count = entities.Length;
        adjacency.Clear();
        Span<float> contributions = stackalloc float[count * count];
        contributions.Clear();
        for (int i = 0; i < count; i++)
        for (int j = i + 1; j < count; j++)
        {
            var slopes = OverlappingSlopes(entities[i], entities[j], true);
            if (slopes == Vector2.Zero) continue;
            adjacency[i] |= 1UL << j;
            adjacency[j] |= 1UL << i;
            contributions[i * count + j] = slopes.Y;
            contributions[j * count + i] = slopes.X;
        }
        Span<float> bounds = stackalloc float[count];
        for (int i = 0; i < count; i++)
            bounds[i] = entities[i].MaximumGradient() + MaxCliqueWeight(adjacency[i], adjacency, contributions.Slice(i * count, count));
        // Any point inside multiple supports belongs to a pairwise-intersecting clique in the overlap graph.
        for (int i = 0; i < count; i++)
            if (bounds[i] > budget) entities[i] = entities[i].WithAmplitude(budget / bounds[i]);
    }

    private static void LimitLocalEvents(OceanHillEntity[] field, ReadOnlySpan<ulong> adjacency, OceanHillEntity[] local, float budget)
    {
        Span<float> gains = stackalloc float[MaximumLocalEvents];
        Span<float> weights = stackalloc float[field.Length];
        for (int i = 0; i < local.Length; i++)
        {
            var e = local[i];
            if (e.Amplitude == 0f) continue;
            ulong overlapping = 0;
            weights.Clear();
            for (int f = 0; f < field.Length; f++)
            {
                if (field[f].Amplitude == 0f) continue;
                float slope = OverlappingSlopes(e, field[f], true).Y;
                if (slope <= 0f) continue;
                overlapping |= 1UL << f;
                weights[f] = slope;
            }
            float residentBound = MaxCliqueWeight(overlapping, adjacency, weights);
            float eventBound = e.MaximumGradient();
            for (int j = 0; j < local.Length; j++)
                if (j != i && local[j].Amplitude != 0f) eventBound += OverlappingSlopes(e, local[j], false).Y;
            gains[i] = Mathf.Clamp((budget - residentBound) / eventBound, 0f, 1f);
        }
        for (int i = 0; i < local.Length; i++)
            if (local[i].Amplitude != 0f) local[i] = local[i].WithAmplitude(gains[i]);
    }
}
