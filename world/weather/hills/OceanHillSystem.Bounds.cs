using Godot;
using System;

internal sealed partial class OceanHillSystem
{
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

    private static void LimitOverlaps(Span<OceanHillEntity> entities, float budget)
    {
        Span<float> sums = stackalloc float[entities.Length];
        for (int i = 0; i < entities.Length; i++) sums[i] = entities[i].MaximumGradient();
        for (int i = 0; i < entities.Length; i++)
        for (int j = i + 1; j < entities.Length; j++)
        {
            var slopes = OverlappingSlopes(entities[i], entities[j], true);
            sums[i] += slopes.Y;
            sums[j] += slopes.X;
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
            float residentBound = 0f, eventBound = e.MaximumGradient();
            foreach (var f in field)
                if (f.Amplitude != 0f) residentBound += OverlappingSlopes(e, f, true).Y;
            for (int j = 0; j < local.Length; j++)
                if (j != i && local[j].Amplitude != 0f) eventBound += OverlappingSlopes(e, local[j], false).Y;
            gains[i] = Mathf.Clamp((budget - residentBound) / eventBound, 0f, 1f);
        }
        for (int i = 0; i < local.Length; i++)
            if (local[i].Amplitude != 0f) local[i] = local[i].WithAmplitude(gains[i]);
    }
}
