using System;

namespace Watcher.Domain.Voyage;

// Keep the surface equations in sync with world/weather/ring_wave/ring_wave_surface.gdshaderinc.
public static class RingWaveField
{
    private const float CenterFadeStartMeters = 1f;
    private const float CenterFadeEndMeters = 6f;
    private const float ImpactRadiusMeters = 28f;
    private const float CraterRadiusMeters = 14f;
    private const float ImpactReboundHeightMeters = 3.5f;
    private const float ReboundPeakNormalization = 6.75f;
    private const float MaxMeanderMeters = 10f;
    private const float MeanderThicknessRatio = 0.28f;
    private const float LobeAmplitude = 0.32f;
    private const float TroughCenter = 0.78f;
    private const float TroughHalfWidth = 0.50f;
    private const float TailCenter = -1.65f;
    private const float TailHalfWidth = 0.50f;
    private const float TailHeightRatio = 0.28f;
    private const float FrontSupport = TroughCenter + TroughHalfWidth;
    private const float BackSupport = TailCenter - TailHalfWidth;
    private const float DecayTaperStart = 0.72f;

    private static readonly RingWaveSurfaceSample FlatSurface = new(0f, 0f, 0f, 1f, 0f);

    private readonly record struct RingShape(float Offset, float OffsetSlope, float Lobe, float LobeSlope);
    private readonly record struct RingPoint(float U, float DirX, float DirZ, RingShape Shape);

    public static void ComputeBounds(in RingWaveSlot slot, out float minX, out float minZ, out float maxX, out float maxZ)
    {
        float extent = MathF.Max(ImpactRadiusMeters, slot.RadiusMeters + MaxMeander(slot.HalfThicknessMeters)
            + FrontSupport * slot.HalfThicknessMeters);
        minX = slot.ChartX - extent;
        minZ = slot.ChartZ - extent;
        maxX = slot.ChartX + extent;
        maxZ = slot.ChartZ + extent;
    }

    public static RingWaveSurfaceSample SampleSurface(ReadOnlySpan<RingWaveSlot> slots, float chartX, float chartZ, float gridSpan)
    {
        if (slots.IsEmpty) return FlatSurface;
        float height = 0f, gradientX = 0f, gradientZ = 0f, gain = 1f, crest = 0f;
        foreach (ref readonly var slot in slots)
        {
            var sample = SampleSlotSurface(in slot, chartX, chartZ, gridSpan);
            height += sample.Height;
            gradientX += sample.GradientX;
            gradientZ += sample.GradientZ;
            gain = MathF.Max(gain, sample.AmbientWaveGain);
            crest = MathF.Max(crest, sample.CrestFactor);
        }
        return new(height, gradientX, gradientZ, gain, crest);
    }

    public static RingWaveSurfaceSample SampleSlotSurface(in RingWaveSlot slot, float chartX, float chartZ, float gridSpan)
    {
        if (slot.Strength <= 0f) return FlatSurface;
        float dx = chartX - slot.ChartX;
        float dz = chartZ - slot.ChartZ;
        float radiusSquared = dx * dx + dz * dz;
        var impact = SampleImpact(in slot, dx, dz, radiusSquared);
        if (slot.Height <= 0f && slot.TroughDepth <= 0f) return impact;

        float radius = MathF.Sqrt(radiusSquared);
        if (!TrySampleRingPoint(in slot, dx, dz, radius, gridSpan, out var point)) return impact;
        var ring = SampleRing(in slot, in point, radius, gridSpan);
        return new(ring.Height + impact.Height, ring.GradientX + impact.GradientX, ring.GradientZ + impact.GradientZ,
            ring.AmbientWaveGain, ring.CrestFactor);
    }

    public static (float RadiusOffset, float Lobe) SampleCrestRing(in RingWaveSlot slot, float angleRadians)
    {
        var (dirZ, dirX) = MathF.SinCos(angleRadians);
        var shape = EvaluateRingShape(in slot, dirX, dirZ, 0f);
        return (shape.Offset, shape.Lobe);
    }

    public static RingWaveFlowSample SampleFlow(ReadOnlySpan<RingWaveSlot> slots, float chartX, float chartZ)
    {
        if (slots.IsEmpty) return default;
        float velocityX = 0f, velocityZ = 0f, crest = 0f, front = 0f, back = 0f, dominantActivity = 0f;
        RingWaveFlowSample dominant = default;
        foreach (ref readonly var slot in slots)
        {
            var flow = SampleSlotFlow(in slot, chartX, chartZ, out float activity);
            velocityX += flow.VelocityX;
            velocityZ += flow.VelocityZ;
            crest = MathF.Max(crest, flow.CrestFactor);
            front = MathF.Max(front, flow.FrontFaceFactor);
            back = MathF.Max(back, flow.BackSlopeFactor);
            if (flow.HazardSeverity > dominant.HazardSeverity
                || (flow.HazardSeverity == dominant.HazardSeverity && activity > dominantActivity))
            {
                dominant = flow;
                dominantActivity = activity;
            }
        }
        return new(velocityX, velocityZ, crest, front, back, dominant.OutwardDirX, dominant.OutwardDirZ,
            dominant.HazardSeverity, dominant.DominantId);
    }

    public static float RadialAmplitudeDecay(float radiusMeters, float referenceRadiusMeters, float maxRadiusMeters)
    {
        if (!float.IsFinite(radiusMeters) || radiusMeters < 0f) throw new ArgumentOutOfRangeException(nameof(radiusMeters));
        if (!float.IsFinite(referenceRadiusMeters) || referenceRadiusMeters <= 0f)
            throw new ArgumentOutOfRangeException(nameof(referenceRadiusMeters));
        if (!float.IsFinite(maxRadiusMeters) || maxRadiusMeters <= referenceRadiusMeters)
            throw new ArgumentOutOfRangeException(nameof(maxRadiusMeters));
        if (radiusMeters <= referenceRadiusMeters) return 1f;
        if (radiusMeters >= maxRadiusMeters) return 0f;

        // Cylindrical spreading conserves energy around the growing circumference. Publish the resulting amplitude in the slot.
        float progress = (radiusMeters - referenceRadiusMeters) / (maxRadiusMeters - referenceRadiusMeters);
        return MathF.Sqrt(referenceRadiusMeters / radiusMeters) * (1f - SmoothStep(DecayTaperStart, 1f, progress));
    }

    private static RingWaveSurfaceSample SampleImpact(in RingWaveSlot slot, float dx, float dz, float radiusSquared)
    {
        const float impactRadiusSquared = ImpactRadiusMeters * ImpactRadiusMeters;
        const float craterRadiusSquared = CraterRadiusMeters * CraterRadiusMeters;
        if (radiusSquared >= impactRadiusSquared || (slot.ImpactCraterDepth <= 0f && slot.ImpactBoilStrength <= 0f)) return FlatSurface;

        // Using squared radius makes the center differentiable without an angle or unit vector.
        float q = radiusSquared / impactRadiusSquared;
        float rim = 1f - q;
        float crater = MathF.Max(0f, 1f - radiusSquared / craterRadiusSquared);
        float rebound = ImpactReboundHeightMeters * ReboundPeakNormalization * slot.ImpactBoilStrength;
        float height = slot.Strength * (rebound * q * rim * rim - slot.ImpactCraterDepth * crater * crater * crater);
        float derivative = rebound * rim * (1f - 3f * q) / impactRadiusSquared
            + 3f * slot.ImpactCraterDepth * crater * crater / craterRadiusSquared;
        float slope = 2f * slot.Strength * derivative;
        return new(height, slope * dx, slope * dz, 1f, 0f);
    }

    private static RingWaveSurfaceSample SampleRing(in RingWaveSlot slot, in RingPoint point, float radius, float gridSpan)
    {
        float u = point.U;
        var (crest, crestSlope) = EvaluateCrest(u, slot.Steepness, slot.HalfThicknessMeters, gridSpan);
        var (tail, tailSlope) = Bell(u, TailCenter, TailHalfWidth);
        var (trough, troughSlope) = Bell(u, TroughCenter, TroughHalfWidth);
        var shape = point.Shape;
        float crests = crest + TailHeightRatio * tail;
        float profile = slot.Height * shape.Lobe * crests - slot.TroughDepth * trough;
        float profileSlope = (slot.Height * shape.Lobe * (crestSlope + TailHeightRatio * tailSlope)
            - slot.TroughDepth * troughSlope) / slot.HalfThicknessMeters;

        var (fade, fadeSlope) = CenterFade(radius);
        float gain = slot.Strength * fade;
        float radial = gain * profileSlope + slot.Strength * fadeSlope * profile;
        float tangential = gain * (slot.Height * shape.LobeSlope * crests - profileSlope * shape.OffsetSlope) / radius;
        float crestFactor = slot.Height > 0f ? MathF.Min(1f, gain * crest * shape.Lobe) : 0f;
        float boostFilter = 1f - SmoothStep(0.25f, 0.75f, gridSpan / slot.HalfThicknessMeters);
        return new(gain * profile, radial * point.DirX - tangential * point.DirZ, radial * point.DirZ + tangential * point.DirX,
            1f + slot.WaveBoost * crestFactor * boostFilter, crestFactor);
    }

    private static RingWaveFlowSample SampleSlotFlow(in RingWaveSlot slot, float chartX, float chartZ, out float activity)
    {
        activity = 0f;
        if (slot.Strength <= 0f || slot.Height <= 0f) return default;
        float dx = chartX - slot.ChartX;
        float dz = chartZ - slot.ChartZ;
        float radius = MathF.Sqrt(dx * dx + dz * dz);
        if (!TrySampleRingPoint(in slot, dx, dz, radius, 0f, out var point)) return default;

        float u = point.U;
        float fade = CenterFade(radius).Value;
        float gain = slot.Strength * fade * point.Shape.Lobe;
        float crest = MathF.Min(1f, gain * EvaluateCrest(u, slot.Steepness, slot.HalfThicknessMeters, 0f).Value);
        float front = MathF.Min(1f, gain * SmoothStep(0f, 0.15f, u) * (1f - SmoothStep(0.34f, TroughCenter, u)));
        float back = MathF.Min(1f, gain * SmoothStep(-1.40f, -0.56f, u) * (1f - SmoothStep(-0.18f, 0f, u)));
        float tail = gain * TailHeightRatio * Bell(u, TailCenter, TailHalfWidth).Value;
        activity = MathF.Max(MathF.Max(crest, front), MathF.Max(back, tail));
        float surge = slot.SpeedMps * (0.39f * crest + 0.21f * front + 0.24f * back + 0.10f * tail);
        return new(point.DirX * surge, point.DirZ * surge, crest, front, back,
            point.DirX * fade, point.DirZ * fade, slot.HazardSeverity * MathF.Max(crest, front), slot.Id);
    }

    private static bool TrySampleRingPoint(in RingWaveSlot slot, float dx, float dz, float radius, float gridSpan, out RingPoint point)
    {
        point = default;
        float halfThickness = slot.HalfThicknessMeters;
        float maxMeander = MaxMeander(halfThickness);
        float radialOffset = radius - slot.RadiusMeters;
        if (radius <= CenterFadeStartMeters || radialOffset <= BackSupport * halfThickness - maxMeander
            || radialOffset >= FrontSupport * halfThickness + maxMeander) return false;

        float dirX = dx / radius;
        float dirZ = dz / radius;
        var shape = EvaluateRingShape(in slot, dirX, dirZ, gridSpan);
        float u = (radialOffset - shape.Offset) / halfThickness;
        if (u <= BackSupport || u >= FrontSupport) return false;
        point = new(u, dirX, dirZ, shape);
        return true;
    }

    private static RingShape EvaluateRingShape(in RingWaveSlot slot, float dirX, float dirZ, float gridSpan)
    {
        float seedPhase = MathF.Tau * slot.SeedFraction;
        var (phaseSin2, phaseCos2) = MathF.SinCos(seedPhase + 0.42f * slot.Phase);
        var (phaseSin3, phaseCos3) = MathF.SinCos(1.71f * seedPhase - 0.68f * slot.Phase);

        // Integer harmonics in the unit direction avoid an atan and give a seamless ring at the angle wrap.
        float x2 = dirX * dirX - dirZ * dirZ;
        float z2 = 2f * dirX * dirZ;
        float x3 = x2 * dirX - z2 * dirZ;
        float z3 = z2 * dirX + x2 * dirZ;
        float angularSpan = gridSpan / MathF.Max(slot.RadiusMeters, CenterFadeEndMeters);
        float band = 1f - SmoothStep(0.30f, 1.10f, gridSpan / slot.HalfThicknessMeters);
        float filter2 = band * (1f - SmoothStep(0.42f, 1.05f, angularSpan));
        float filter3 = band * (1f - SmoothStep(0.28f, 0.70f, angularSpan));
        float cos2 = filter2 * (x2 * phaseCos2 - z2 * phaseSin2);
        float sin2 = filter2 * (z2 * phaseCos2 + x2 * phaseSin2);
        float cos3 = filter3 * (x3 * phaseCos3 - z3 * phaseSin3);
        float sin3 = filter3 * (z3 * phaseCos3 + x3 * phaseSin3);
        float meander = MaxMeander(slot.HalfThicknessMeters);
        return new(meander * (0.67f * cos2 + 0.33f * sin3), meander * (-1.34f * sin2 + 0.99f * cos3),
            1f + LobeAmplitude * (0.57f * sin2 + 0.43f * cos3), LobeAmplitude * (1.14f * cos2 - 1.29f * sin3));
    }

    private static (float Value, float Slope) EvaluateCrest(float u, float steepness, float halfThickness, float gridSpan)
    {
        float footprint = SmoothStep(0.12f, 0.80f, gridSpan / halfThickness);
        float frontWidth = 0.62f - 0.22f * steepness + 0.12f * footprint;
        float backWidth = 1.38f + 0.13f * steepness + 0.10f * footprint;
        return Bell(u, 0f, u < 0f ? backWidth : frontWidth);
    }

    private static (float Value, float Slope) Bell(float u, float center, float width)
    {
        float x = (u - center) / width;
        float edge = MathF.Max(0f, 1f - x * x);
        float square = edge * edge;
        return (square * edge, -6f * x * square / width);
    }

    private static (float Value, float Slope) CenterFade(float radius)
    {
        const float width = CenterFadeEndMeters - CenterFadeStartMeters;
        float t = Math.Clamp((radius - CenterFadeStartMeters) / width, 0f, 1f);
        return (t * t * (3f - 2f * t), 6f * t * (1f - t) / width);
    }

    private static float MaxMeander(float halfThickness) => MathF.Min(MaxMeanderMeters, halfThickness * MeanderThicknessRatio);

    private static float SmoothStep(float start, float end, float value)
    {
        float t = Math.Clamp((value - start) / (end - start), 0f, 1f);
        return t * t * (3f - 2f * t);
    }
}
