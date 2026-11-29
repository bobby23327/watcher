using Godot;
using System;

internal sealed partial class OceanHillSystem
{
    private const float OverlapFadeMeters = 24f;

    private static float Overlap(OceanHillEntity a, OceanHillEntity b, bool periodic)
    {
        var d = a.Center - b.Center;
        if (periodic) d = NearestImage(d);
        float distanceSq = d.LengthSquared(), max = a.Radius + b.Radius + OverlapFadeMeters;
        if (distanceSq >= max * max) return 0f;
        if (distanceSq <= 0.0001f) return 1f;
        float distance = Mathf.Sqrt(distanceSq);
        var axis = d / distance;
        float gap = distance - a.SupportAlong(axis) - b.SupportAlong(axis);
        return 1f - Mathf.SmoothStep(0f, OverlapFadeMeters, gap);
    }

    private static void LimitOverlaps(Span<OceanHillEntity> entities, float budget)
    {
        Span<float> slopes = stackalloc float[entities.Length], sums = stackalloc float[entities.Length];
        for (int i = 0; i < entities.Length; i++) sums[i] = slopes[i] = entities[i].MaximumGradient();
        for (int i = 0; i < entities.Length; i++)
        for (int j = i + 1; j < entities.Length; j++)
        {
            float overlap = Overlap(entities[i], entities[j], true);
            sums[i] += overlap * slopes[j];
            sums[j] += overlap * slopes[i];
        }
        // All supports containing the same point belong to every participant's slope budget.
        for (int i = 0; i < entities.Length; i++)
            if (sums[i] > budget) entities[i] = entities[i].WithAmplitude(budget / sums[i]);
    }

    private static void LimitLocalEvents(OceanHillEntity[] field, OceanHillEntity[] local, float budget)
    {
        Span<float> gains = stackalloc float[MaximumLocalEvents];
        for (int i = 0; i < local.Length; i++)
        {
            var e = local[i];
            if (e.Amplitude == 0f) continue;
            float residentBound = 0f, eventBound = 0f;
            foreach (var f in field)
                if (f.Amplitude != 0f) residentBound += Overlap(e, f, true) * f.MaximumGradient();
            foreach (var other in local)
                if (other.Amplitude != 0f) eventBound += Overlap(e, other, false) * other.MaximumGradient();
            gains[i] = Mathf.Clamp((budget - residentBound) / eventBound, 0f, 1f);
        }
        for (int i = 0; i < local.Length; i++)
            if (local[i].Amplitude != 0f) local[i] = local[i].WithAmplitude(gains[i]);
    }
}
