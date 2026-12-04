using System;

namespace Watcher.Domain.Voyage;

public readonly record struct WhirlpoolSlot(
    ulong Id,
    WhirlpoolTier Tier,
    float ChartX,
    float ChartZ,
    float OuterRadius,
    float CoreRatio,
    float Depth,
    float RimHeight,
    float Strength,
    float Phase,
    float EllipseCos,
    float EllipseSin,
    float InvAspect,
    int ArmCount,
    float SeedFraction,
    float SignedSwirlSpeed,
    float RadialSpeed,
    float FoamIntensity,
    float WaveDamping,
    float MistIntensity,
    float AudioRangeMeters,
    float HazardSeverity)
{
    public float CoreRadius => OuterRadius * CoreRatio;
    public float SpinSign => SignedSwirlSpeed < 0f ? -1f : 1f;
    public float SwirlSpeed => MathF.Abs(SignedSwirlSpeed);
    public float PackedSeedArms => ArmCount + SeedFraction;

    public void Validate()
    {
        if (!Enum.IsDefined(Tier)) throw new ArgumentOutOfRangeException(nameof(Tier));
        Finite(ChartX, nameof(ChartX));
        Finite(ChartZ, nameof(ChartZ));
        Require(float.IsFinite(OuterRadius) && OuterRadius > 0f, nameof(OuterRadius));
        Require(CoreRatio is >= 0.10f and <= 0.40f, nameof(CoreRatio));
        Require(float.IsFinite(Depth) && Depth >= 0f, nameof(Depth));
        Require(float.IsFinite(RimHeight) && RimHeight >= 0f, nameof(RimHeight));
        Require(Strength is >= 0f and <= 1f, nameof(Strength));
        Finite(Phase, nameof(Phase));
        Finite(EllipseCos, nameof(EllipseCos));
        Finite(EllipseSin, nameof(EllipseSin));
        Require(InvAspect is >= 1f and <= 1.35f, nameof(InvAspect));
        Require(ArmCount is >= 2 and <= 6, nameof(ArmCount));
        Require(SeedFraction is >= 0f and < 1f, nameof(SeedFraction));
        Finite(SignedSwirlSpeed, nameof(SignedSwirlSpeed));
        Require(float.IsFinite(RadialSpeed) && RadialSpeed >= 0f, nameof(RadialSpeed));
        Require(FoamIntensity is >= 0f and <= 3f, nameof(FoamIntensity));
        Require(WaveDamping is >= 0f and <= 0.95f, nameof(WaveDamping));
        Require(MistIntensity is >= 0f and <= 3f, nameof(MistIntensity));
        Require(float.IsFinite(AudioRangeMeters) && AudioRangeMeters >= 0f, nameof(AudioRangeMeters));
        Require(HazardSeverity is >= 0f and <= 3f, nameof(HazardSeverity));
    }

    private static void Finite(float value, string name) => Require(float.IsFinite(value), name);
    private static void Require(bool valid, string name)
    {
        if (!valid) throw new ArgumentOutOfRangeException(name);
    }
}

public readonly record struct WhirlpoolSurfaceSample(
    float Height,
    float GradientX,
    float GradientZ,
    float AmbientWaveGain);

public readonly record struct WhirlpoolFlowSample(
    float VelocityX,
    float VelocityZ,
    float UndertowSpeed,
    float YawShear,
    float CoreFactor,
    float RimFactor,
    float HazardSeverity,
    ulong DominantId,
    WhirlpoolTier DominantTier);

public static class WhirlpoolField
{
    public const float TipRadiusRatio = 0.17f;
    public const float MinTipRadius = 0.036f;
    public const float MaxEffectiveTipRadius = 0.34f;
    public const float FunnelPower = 3.05f;
    public const float RimStart = 0.26f;
    public const float RimSpan = 0.74f;
    public const float SpiralTwistGain = 5.4f;
    public const float SpiralLogOffset = 0.14f;
    public const float RimWaveModulation = 0.42f;
    public const float FlowWindowStart = 0.62f;
    public const float WaveDampInner = 0.16f;
    public const float WaveDampOuter = 0.90f;

    public static float LifecycleEnvelope(float ageSeconds, float spinUpSeconds, float sustainSeconds, float spinDownSeconds)
    {
        if (ageSeconds <= 0f) return 0f;
        if (ageSeconds < spinUpSeconds) return SmoothStep(0f, spinUpSeconds, ageSeconds);
        float decayStart = spinUpSeconds + sustainSeconds;
        if (ageSeconds <= decayStart) return 1f;
        float total = decayStart + spinDownSeconds;
        if (ageSeconds >= total) return 0f;
        return 1f - SmoothStep(decayStart, total, ageSeconds);
    }

    public static float AngularSpeedRadPerSecond(in WhirlpoolSlot slot)
    {
        float core = MathF.Max(slot.CoreRadius, 1.5f);
        return Math.Clamp(slot.SwirlSpeed / (core * 1.15f), 0.36f, 2.25f);
    }

    public static WhirlpoolSurfaceSample SampleSurface(ReadOnlySpan<WhirlpoolSlot> slots, float chartX, float chartZ, float gridSpan)
    {
        float height = 0f, gx = 0f, gz = 0f, ambientGain = 1f;
        for (int i = 0; i < slots.Length; i++)
        {
            ref readonly var slot = ref slots[i];
            if (slot.Strength <= 0f) continue;
            var local = SampleSlotSurface(in slot, chartX, chartZ, gridSpan);
            height += local.Height;
            gx += local.GradientX;
            gz += local.GradientZ;
            ambientGain *= local.AmbientWaveGain;
        }
        return new(height, gx, gz, ambientGain);
    }

    public static WhirlpoolSurfaceSample SampleSlotSurface(in WhirlpoolSlot slot, float chartX, float chartZ, float gridSpan)
    {
        float dx = chartX - slot.ChartX;
        float dz = chartZ - slot.ChartZ;
        float radius = slot.OuterRadius;
        if (dx * dx + dz * dz >= radius * radius) return new(0f, 0f, 0f, 1f);

        float invRadius = 1f / radius;
        float ax = slot.EllipseCos, az = slot.EllipseSin;
        float bx = -az, bz = ax;
        float xe = (dx * ax + dz * az) * invRadius;
        float ye = (dx * bx + dz * bz) * (slot.InvAspect * invRadius);
        float rhoSq = xe * xe + ye * ye;
        if (rhoSq >= 1f) return new(0f, 0f, 0f, 1f);

        float rho = MathF.Sqrt(rhoSq);
        float core = slot.CoreRatio;
        float bowlFilter = 1f - SmoothStep(0.45f * slot.CoreRadius, 1.35f * slot.CoreRadius, gridSpan);
        float rimFilter = 1f - SmoothStep(0.14f * radius, 0.42f * radius, gridSpan);
        float ridgeFilter = 1f - SmoothStep(0.06f * radius, 0.22f * radius, gridSpan);
        float tip = EffectiveTipRadius(core, radius, gridSpan);

        var (bowlH, bowlDr) = EvaluateBowl(rho, tip, slot.Depth * slot.Strength * bowlFilter);
        float height = bowlH;
        float dXe = 0f, dYe = 0f;
        if (rho > 1e-5f)
        {
            float scale = bowlDr / rho;
            dXe += scale * xe;
            dYe += scale * ye;
        }

        if (rho > RimStart && slot.RimHeight > 0f && rimFilter > 0f)
        {
            AddRimContribution(in slot, xe, ye, rho, slot.RimHeight * slot.Strength * rimFilter, ridgeFilter,
                ref height, ref dXe, ref dYe);
        }

        float gx = (dXe * ax + dYe * slot.InvAspect * bx) * invRadius;
        float gz = (dXe * az + dYe * slot.InvAspect * bz) * invRadius;
        float damp = slot.WaveDamping * slot.Strength * (1f - SmoothStep(WaveDampInner, WaveDampOuter, rho));
        return new(height, gx, gz, 1f - damp);
    }

    public static WhirlpoolFlowSample SampleFlow(ReadOnlySpan<WhirlpoolSlot> slots, float chartX, float chartZ)
    {
        float vx = 0f, vz = 0f, undertow = 0f, yawShear = 0f;
        float maxCore = 0f, maxRim = 0f, maxHazard = 0f;
        ulong dominantId = 0;
        WhirlpoolTier dominantTier = WhirlpoolTier.Small;

        for (int i = 0; i < slots.Length; i++)
        {
            ref readonly var slot = ref slots[i];
            if (slot.Strength <= 0f) continue;
            AccumulateSlotFlow(in slot, chartX, chartZ, ref vx, ref vz, ref undertow, ref yawShear,
                ref maxCore, ref maxRim, ref maxHazard, ref dominantId, ref dominantTier);
        }
        return new(vx, vz, undertow, yawShear, maxCore, maxRim, maxHazard, dominantId, dominantTier);
    }

    public static bool OverlapsAny(ReadOnlySpan<WhirlpoolSlot> existing, float chartX, float chartZ, float radius, float separation)
    {
        for (int i = 0; i < existing.Length; i++)
        {
            float minDist = existing[i].OuterRadius + radius + separation;
            float dx = existing[i].ChartX - chartX;
            float dz = existing[i].ChartZ - chartZ;
            if (dx * dx + dz * dz < minDist * minDist) return true;
        }
        return false;
    }

    public static float EffectiveTipRadius(float coreRatio, float outerRadius, float gridSpan)
    {
        float baseTip = MathF.Max(MinTipRadius, coreRatio * TipRadiusRatio);
        float spanTip = outerRadius > 1e-4f ? 0.40f * gridSpan / outerRadius : baseTip;
        return Math.Clamp(MathF.Max(baseTip, spanTip), MinTipRadius, MaxEffectiveTipRadius);
    }

    private static (float Height, float DerivativeRho) EvaluateBowl(float rho, float tip, float amplitude)
    {
        if (amplitude <= 0f) return (0f, 0f);
        float hypot = MathF.Sqrt(rho * rho + tip * tip);
        float sMax = MathF.Sqrt(1f + tip * tip) - tip;
        float u = Math.Clamp(1f - (hypot - tip) / sMax, 0f, 1f);
        float uPm1 = MathF.Pow(u, FunnelPower - 1f);
        float bowl = uPm1 * u;
        float dBowl = -FunnelPower * uPm1 * (rho / (sMax * hypot));
        return (-amplitude * bowl, -amplitude * dBowl);
    }

    private static void AddRimContribution(in WhirlpoolSlot slot, float xe, float ye, float rho,
        float amplitude, float ridgeFilter, ref float height, ref float dXe, ref float dYe)
    {
        float t = Math.Clamp((rho - RimStart) / RimSpan, 0f, 1f);
        float oneMinus = 1f - t;
        float bell = 16f * t * t * oneMinus * oneMinus;
        float dBellDrho = 32f * t * oneMinus * (1f - 2f * t) / RimSpan;

        float mod = 1f - RimWaveModulation;
        float spin = slot.SpinSign;
        float theta = MathF.Atan2(ye, xe);
        float psi = slot.ArmCount * (theta - spin * slot.Phase) + spin * SpiralTwistGain * MathF.Log(rho + SpiralLogOffset);
        float waveGain = RimWaveModulation * ridgeFilter;
        float wave = mod + waveGain * MathF.Cos(psi);
        height += amplitude * bell * wave;

        float radialBase = amplitude * dBellDrho * wave / rho;
        dXe += radialBase * xe;
        dYe += radialBase * ye;

        if (waveGain <= 0f) return;
        float dWaveDpsi = -amplitude * bell * waveGain * MathF.Sin(psi);
        float invRhoSq = 1f / (rho * rho);
        float dPsiDxe = slot.ArmCount * (-ye * invRhoSq) + spin * SpiralTwistGain * xe / (rho * (rho + SpiralLogOffset));
        float dPsiDye = slot.ArmCount * (xe * invRhoSq) + spin * SpiralTwistGain * ye / (rho * (rho + SpiralLogOffset));
        dXe += dWaveDpsi * dPsiDxe;
        dYe += dWaveDpsi * dPsiDye;
    }

    private static void AccumulateSlotFlow(in WhirlpoolSlot slot, float chartX, float chartZ,
        ref float vx, ref float vz, ref float undertow, ref float yawShear,
        ref float maxCore, ref float maxRim, ref float maxHazard, ref ulong dominantId, ref WhirlpoolTier dominantTier)
    {
        float dx = chartX - slot.ChartX;
        float dz = chartZ - slot.ChartZ;
        float radius = slot.OuterRadius;
        if (dx * dx + dz * dz >= radius * radius) return;

        float invRadius = 1f / radius;
        float ax = slot.EllipseCos, az = slot.EllipseSin;
        float bx = -az, bz = ax;
        float xe = (dx * ax + dz * az) * invRadius;
        float ye = (dx * bx + dz * bz) * (slot.InvAspect * invRadius);
        float rhoSq = xe * xe + ye * ye;
        if (rhoSq >= 1f) return;

        float rho = MathF.Sqrt(rhoSq);
        float outerFade = 1f - SmoothStep(FlowWindowStart, 1f, rho);
        float window = outerFade * outerFade;
        float q = rho / slot.CoreRatio;
        float tangential = slot.SwirlSpeed * slot.Strength * (2f * q / (1f + q * q)) * window;
        float radial = slot.RadialSpeed * slot.Strength * (2.15f * MathF.Pow(q, 1.15f) / (1f + MathF.Pow(q, 2.4f))) * window;

        if (rho > 1e-4f)
        {
            float rx = (xe * ax + ye * bx) / rho;
            float rz = (xe * az + ye * bz) / rho;
            float spin = slot.SpinSign;
            float tx = -spin * rz;
            float tz = spin * rx;
            vx += tx * tangential - rx * radial;
            vz += tz * tangential - rz * radial;
        }

        float core = slot.Strength * (1f - SmoothStep(0.08f, 0.34f, rho));
        float rim = slot.Strength * (1f - SmoothStep(0.75f, 1.0f, rho));
        if (core > 0f && slot.Depth > 1.2f)
            undertow += Math.Clamp(slot.Depth * 0.26f, 0.4f, 3.2f) * core;

        float vorticity = slot.Strength * (1f - SmoothStep(0.05f, 0.85f, rho)) * (slot.SwirlSpeed / MathF.Max(slot.CoreRadius, 2.5f));
        yawShear += slot.SpinSign * vorticity;

        float severity = rim * slot.HazardSeverity;
        if (severity > maxHazard || dominantId == 0)
        {
            maxHazard = MathF.Max(maxHazard, severity);
            dominantId = slot.Id;
            dominantTier = slot.Tier;
        }
        maxCore = MathF.Max(maxCore, core);
        maxRim = MathF.Max(maxRim, rim);
    }

    public static float SmoothStep(float edge0, float edge1, float x)
    {
        float t = Math.Clamp((x - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }
}
