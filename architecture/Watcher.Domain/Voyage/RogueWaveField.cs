using System;

namespace Watcher.Domain.Voyage;

public readonly record struct RogueWaveSlot(
    ulong Id,
    RogueWaveTier Tier,
    float ChartX,
    float ChartZ,
    float DirX,
    float DirZ,
    float HalfLength,
    float HalfThickness,
    float Height,
    float TroughDepth,
    float Strength,
    float Phase,
    float SeedFraction,
    float Steepness,
    float SpeedMps,
    float FoamIntensity,
    float SprayIntensity,
    float ChopIntensity,
    float WaveBoost,
    float HazardSeverity,
    float AudioRangeMeters)
{
    public const float MaxFoamIntensity = 4f;
    public const float MaxSprayIntensity = 4f;
    public const float MaxChopIntensity = 3f;

    public void Validate()
    {
        if (!Enum.IsDefined(Tier)) throw new ArgumentOutOfRangeException(nameof(Tier));
        Finite(ChartX, nameof(ChartX));
        Finite(ChartZ, nameof(ChartZ));
        Finite(DirX, nameof(DirX));
        Finite(DirZ, nameof(DirZ));
        float dirLenSq = DirX * DirX + DirZ * DirZ;
        Require(dirLenSq is >= 0.98f and <= 1.02f, nameof(DirX));
        Require(float.IsFinite(HalfLength) && HalfLength > 0f, nameof(HalfLength));
        Require(float.IsFinite(HalfThickness) && HalfThickness > 0f, nameof(HalfThickness));
        Require(float.IsFinite(Height) && Height >= 0f, nameof(Height));
        Require(float.IsFinite(TroughDepth) && TroughDepth >= 0f, nameof(TroughDepth));
        Require(Strength is >= 0f and <= 1f, nameof(Strength));
        Finite(Phase, nameof(Phase));
        Require(SeedFraction is >= 0f and < 1f, nameof(SeedFraction));
        Require(Steepness is >= 0f and <= 1f, nameof(Steepness));
        Require(float.IsFinite(SpeedMps) && SpeedMps >= 0f, nameof(SpeedMps));
        Require(FoamIntensity is >= 0f and <= MaxFoamIntensity, nameof(FoamIntensity));
        Require(SprayIntensity is >= 0f and <= MaxSprayIntensity, nameof(SprayIntensity));
        Require(ChopIntensity is >= 0f and <= MaxChopIntensity, nameof(ChopIntensity));
        Require(WaveBoost is >= 0f and <= 1.5f, nameof(WaveBoost));
        Require(HazardSeverity is >= 0f and <= 3f, nameof(HazardSeverity));
        Require(float.IsFinite(AudioRangeMeters) && AudioRangeMeters >= 0f, nameof(AudioRangeMeters));
    }

    private static void Finite(float value, string name) => Require(float.IsFinite(value), name);
    private static void Require(bool valid, string name)
    {
        if (!valid) throw new ArgumentOutOfRangeException(name);
    }
}

public readonly record struct RogueWaveSurfaceSample(
    float Height,
    float GradientX,
    float GradientZ,
    float AmbientWaveGain,
    float CrestFactor);

public readonly record struct RogueWaveFlowSample(
    float VelocityX,
    float VelocityZ,
    float CrestFactor,
    float FrontFaceFactor,
    float BackSlopeFactor,
    float DirX,
    float DirZ,
    float HazardSeverity,
    ulong DominantId,
    RogueWaveTier DominantTier);

public static class RogueWaveField
{
    public const float MaxSupportU = 2.40f;
    public const float WindowStartU = 1.45f;
    public const float MaxMeanderMeters = 9.5f;
    public const float MeanderThicknessRatio = 0.34f;
    public const float CrestDecayRate = 2.25f;
    public const float TroughCenterU = 0.78f;
    public const float TroughWidthU = 0.54f;
    public const float ChopAmplitudeFraction = 0.22f;
    public const float ChopRidgeSoftness = 0.045f;
    public const float Tau = MathF.PI * 2f;
    private const float LobeGain = 0.40f;
    private const float PhaseBaseRate = 1.25f;
    private const float PhaseSpeedGain = 0.08f;

    public static float LifecycleEnvelope(float ageSeconds, float spinUpSeconds, float travelSeconds, float spinDownSeconds)
    {
        float decayStart = spinUpSeconds + travelSeconds;
        return HazardLifecycle.SampleEnvelope(ageSeconds, spinUpSeconds, decayStart, decayStart + spinDownSeconds);
    }

    // The surface and optics both scale this phase by fractional rates.
    public static float AdvancePhase(float phase, float seconds, float speedMps) =>
        phase + seconds * (PhaseBaseRate + PhaseSpeedGain * speedMps);

    public static void ComputeBounds(in RogueWaveSlot slot, out float minX, out float minZ, out float maxX, out float maxZ)
    {
        float halfLong = slot.HalfThickness * MaxSupportU + MathF.Min(slot.HalfThickness * MeanderThicknessRatio, MaxMeanderMeters) + 2f;
        float halfTrans = slot.HalfLength + 2f;
        float extX = MathF.Abs(slot.DirX) * halfLong + MathF.Abs(slot.DirZ) * halfTrans;
        float extZ = MathF.Abs(slot.DirZ) * halfLong + MathF.Abs(slot.DirX) * halfTrans;
        minX = slot.ChartX - extX;
        maxX = slot.ChartX + extX;
        minZ = slot.ChartZ - extZ;
        maxZ = slot.ChartZ + extZ;
    }

    public static float ComputeVerticalBound(ReadOnlySpan<RogueWaveSlot> slots, float ambientWaveBound)
    {
        float combinedHeight = 0f, maxAmbientBoost = 0f;
        foreach (ref readonly var slot in slots)
        {
            if (slot.Strength <= 0f || slot.Height <= 0f) continue;
            float chop = slot.Height * ChopAmplitudeFraction * slot.ChopIntensity;
            float crestOrTrough = MathF.Max(slot.Height * (1f + LobeGain), slot.TroughDepth);
            combinedHeight += slot.Strength * (crestOrTrough + chop);
            float maxCrest = MathF.Min(1f, (1f + LobeGain) * slot.Strength);
            maxAmbientBoost = MathF.Max(maxAmbientBoost, maxCrest * slot.WaveBoost);
        }
        return combinedHeight + maxAmbientBoost * ambientWaveBound;
    }

    public static RogueWaveSurfaceSample SampleSurface(ReadOnlySpan<RogueWaveSlot> slots, float chartX, float chartZ, float gridSpan)
    {
        float height = 0f, gx = 0f, gz = 0f, ambientGain = 1f, crest = 0f;
        for (int i = 0; i < slots.Length; i++)
        {
            ref readonly var slot = ref slots[i];
            if (slot.Strength <= 0f || slot.Height <= 0f) continue;
            var local = SampleSlotSurface(in slot, chartX, chartZ, gridSpan);
            height += local.Height;
            gx += local.GradientX;
            gz += local.GradientZ;
            ambientGain = MathF.Max(ambientGain, local.AmbientWaveGain);
            crest = MathF.Max(crest, local.CrestFactor);
        }
        return new(height, gx, gz, ambientGain, crest);
    }

    public static RogueWaveSurfaceSample SampleSlotSurface(in RogueWaveSlot slot, float chartX, float chartZ, float gridSpan)
    {
        float dx = chartX - slot.ChartX;
        float dz = chartZ - slot.ChartZ;
        float s = dx * slot.DirX + dz * slot.DirZ;
        float t = -dx * slot.DirZ + dz * slot.DirX;

        float tn = t / slot.HalfLength;
        if (MathF.Abs(tn) >= 1f) return new(0f, 0f, 0f, 1f, 0f);

        float maxLong = slot.HalfThickness * MaxSupportU + MaxMeanderMeters;
        if (MathF.Abs(s) >= maxLong) return new(0f, 0f, 0f, 1f, 0f);

        float seedTau = slot.SeedFraction * Tau;
        var (bend, dBendDt) = EvaluateMeander(t, slot.HalfThickness, slot.Phase, seedTau, gridSpan);
        float sEff = s - bend;
        float invL = 1f / slot.HalfThickness;
        float u = sEff * invL;
        float absU = MathF.Abs(u);
        if (absU >= MaxSupportU) return new(0f, 0f, 0f, 1f, 0f);

        float w = 1f - tn * tn;
        float envT = w * w;
        float dEnvTDt = -4f * tn * w / slot.HalfLength;

        float winU = 1f - SmoothStep(WindowStartU, MaxSupportU, absU);
        float dWinUDu = -SmoothStepDerivative(WindowStartU, MaxSupportU, absU) * (u >= 0f ? 1f : -1f);

        var (lobe, dLobeDt) = EvaluateLobe(t, slot.HalfThickness, slot.Phase, seedTau, gridSpan);
        var (crest, dCrestDu) = EvaluateCrest(u, slot.Steepness, slot.HalfThickness, gridSpan);
        var (trough, dTroughDu) = EvaluateTrough(u);
        var (chop, dChopDs, dChopDtRaw, chopEnv, dChopEnvDu) = EvaluateChop(sEff, t, u, lobe, dLobeDt, slot.Phase, seedTau, gridSpan);

        float chopAmp = slot.Height * ChopAmplitudeFraction * slot.ChopIntensity;
        float mainH = slot.Height * lobe * crest - slot.TroughDepth * trough + chopAmp * chopEnv * chop;
        float scale = slot.Strength * envT * winU;
        float height = scale * mainH;

        float dProfileDu = slot.Height * lobe * dCrestDu - slot.TroughDepth * dTroughDu + chopAmp * dChopEnvDu * chop;
        float dMainDs = dProfileDu * invL + chopAmp * chopEnv * dChopDs;
        float dChopDt = dChopDtRaw - dChopDs * dBendDt;
        float dMainDt = slot.Height * dLobeDt * crest - dProfileDu * (dBendDt * invL) + chopAmp * chopEnv * dChopDt;

        float dScaleDs = slot.Strength * envT * (dWinUDu * invL);
        float dScaleDt = slot.Strength * (dEnvTDt * winU - envT * dWinUDu * (dBendDt * invL));

        float dHds = dScaleDs * mainH + scale * dMainDs;
        float dHdt = dScaleDt * mainH + scale * dMainDt;
        float gx = dHds * slot.DirX - dHdt * slot.DirZ;
        float gz = dHds * slot.DirZ + dHdt * slot.DirX;

        float crestFactor = Math.Clamp(scale * crest * lobe, 0f, 1.35f);
        float boostFilter = 1f - SmoothStep(0.25f * slot.HalfThickness, 0.75f * slot.HalfThickness, gridSpan);
        float ambientGain = 1f + slot.WaveBoost * MathF.Min(1f, crestFactor) * boostFilter;
        return new(height, gx, gz, ambientGain, MathF.Min(1f, crestFactor));
    }

    public static (float Bend, float Lobe) SampleCrestRibbon(in RogueWaveSlot slot, float transverseMeters)
    {
        float seedTau = slot.SeedFraction * Tau;
        var (bend, _) = EvaluateMeander(transverseMeters, slot.HalfThickness, slot.Phase, seedTau, 0.25f);
        var (lobe, _) = EvaluateLobe(transverseMeters, slot.HalfThickness, slot.Phase, seedTau, 0.25f);
        return (bend, lobe);
    }

    public static RogueWaveFlowSample SampleFlow(ReadOnlySpan<RogueWaveSlot> slots, float chartX, float chartZ)
    {
        float vx = 0f, vz = 0f, maxCrest = 0f, maxFront = 0f, maxBack = 0f, maxHazard = 0f;
        float domDirX = 0f, domDirZ = 0f;
        ulong domId = 0;
        RogueWaveTier domTier = RogueWaveTier.CrossSwell;

        for (int i = 0; i < slots.Length; i++)
        {
            ref readonly var slot = ref slots[i];
            if (slot.Strength <= 0f || slot.Height <= 0f) continue;
            float dx = chartX - slot.ChartX;
            float dz = chartZ - slot.ChartZ;
            float s = dx * slot.DirX + dz * slot.DirZ;
            float t = -dx * slot.DirZ + dz * slot.DirX;
            float tn = t / slot.HalfLength;
            if (MathF.Abs(tn) >= 1f) continue;

            float seedTau = slot.SeedFraction * Tau;
            var (bend, _) = EvaluateMeander(t, slot.HalfThickness, slot.Phase, seedTau, 0.25f);
            float u = (s - bend) / slot.HalfThickness;
            float absU = MathF.Abs(u);
            if (absU >= MaxSupportU) continue;

            float w = 1f - tn * tn;
            float env = slot.Strength * w * w * (1f - SmoothStep(WindowStartU, MaxSupportU, absU));
            var (crest, _) = EvaluateCrest(u, slot.Steepness, slot.HalfThickness, 0.25f);
            var (trough, _) = EvaluateTrough(u);

            float surgeSpeed = slot.SpeedMps * env * (0.42f * crest - 0.14f * trough);
            vx += slot.DirX * surgeSpeed;
            vz += slot.DirZ * surgeSpeed;

            float crestF = Math.Clamp(env * crest, 0f, 1f);
            float frontF = Math.Clamp(env * SmoothStep(-0.10f, 0.14f, u) * (1f - SmoothStep(0.32f, 0.78f, u)), 0f, 1f);
            float backF = Math.Clamp(env * SmoothStep(-1.45f, -0.55f, u) * (1f - SmoothStep(-0.12f, 0.04f, u)), 0f, 1f);
            float severity = MathF.Max(crestF, frontF) * slot.HazardSeverity;
            if (severity > maxHazard || (domId == 0 && (crestF > 0.02f || backF > 0.02f)))
            {
                maxHazard = MathF.Max(maxHazard, severity);
                domDirX = slot.DirX;
                domDirZ = slot.DirZ;
                domId = slot.Id;
                domTier = slot.Tier;
            }
            maxCrest = MathF.Max(maxCrest, crestF);
            maxFront = MathF.Max(maxFront, frontF);
            maxBack = MathF.Max(maxBack, backF);
        }
        return new(vx, vz, maxCrest, maxFront, maxBack, domDirX, domDirZ, maxHazard, domId, domTier);
    }

    private static (float Bend, float Derivative) EvaluateMeander(float t, float halfThickness, float phase, float seedTau, float gridSpan)
    {
        float filter = 1f - SmoothStep(0.18f * halfThickness, 0.58f * halfThickness, gridSpan);
        if (filter <= 0f) return (0f, 0f);
        float amp = MathF.Min(halfThickness * MeanderThicknessRatio, MaxMeanderMeters) * filter;
        float a1 = t * 0.035f + seedTau * 1.13f;
        float a2 = t * 0.089f - phase * 0.52f + seedTau * 2.41f;
        float val = amp * (0.64f * MathF.Sin(a1) + 0.36f * MathF.Sin(a2));
        float deriv = amp * (0.64f * 0.035f * MathF.Cos(a1) + 0.36f * 0.089f * MathF.Cos(a2));
        return (val, deriv);
    }

    private static (float Lobe, float Derivative) EvaluateLobe(float t, float halfThickness, float phase, float seedTau, float gridSpan)
    {
        float filter = 1f - SmoothStep(0.14f * halfThickness, 0.48f * halfThickness, gridSpan);
        if (filter <= 0f) return (1f, 0f);
        float gain = LobeGain * filter;
        float b1 = t * 0.048f + phase * 0.42f + seedTau * 1.91f;
        float b2 = t * 0.123f - phase * 0.86f + seedTau * 0.67f;
        float val = 1f + gain * (0.58f * MathF.Sin(b1) + 0.42f * MathF.Cos(b2));
        float deriv = gain * (0.58f * 0.048f * MathF.Cos(b1) - 0.42f * 0.123f * MathF.Sin(b2));
        return (val, deriv);
    }

    private static (float Crest, float Derivative) EvaluateCrest(float u, float steepness, float halfThickness, float gridSpan)
    {
        float asym = 0.42f + 0.56f * steepness;
        float denom = MathF.Sqrt(u * u + 0.14f);
        float sig = 0.5f + 0.5f * (u / denom);
        float dSig = 0.5f * 0.14f / (denom * denom * denom);

        float k = (1.12f - 0.38f * asym) + 1.12f * asym * sig;
        float z = u * k;
        float dzDu = k + u * (1.12f * asym) * dSig;

        float baseTip = 0.055f + 0.045f * (1f - steepness);
        float tip = Math.Clamp(MathF.Max(baseTip, 0.52f * gridSpan / halfThickness), 0.04f, 0.45f);
        float hyp = MathF.Sqrt(z * z + tip * tip);
        float r = hyp - tip;
        float crest = MathF.Exp(-CrestDecayRate * r);
        float dCrestDu = (-CrestDecayRate * crest * (z / hyp)) * dzDu;
        return (crest, dCrestDu);
    }

    private static (float Trough, float Derivative) EvaluateTrough(float u)
    {
        if (u <= 0.06f) return (0f, 0f);
        float gate = SmoothStep(0.06f, 0.46f, u);
        float dGate = SmoothStepDerivative(0.06f, 0.46f, u);
        float uT = (u - TroughCenterU) / TroughWidthU;
        float bell = MathF.Exp(-uT * uT);
        float dBell = bell * (-2f * uT / TroughWidthU);
        return (gate * bell, dGate * bell + gate * dBell);
    }

    private static (float Sum, float Ds, float Dt, float Env, float DEnvDu) EvaluateChop(
        float sEff, float t, float u, float lobe, float dLobeDt, float phase, float seedTau, float gridSpan)
    {
        float filter = 1f - SmoothStep(0.9f, 4.2f, gridSpan);
        if (filter <= 0f) return (0f, 0f, 0f, 0f, 0f);
        float uC = (u - 0.08f) / 0.62f;
        float env = MathF.Exp(-uC * uC) * filter;
        if (env <= 1e-5f) return (0f, 0f, 0f, 0f, 0f);
        float dEnvDu = env * (-2f * uC / 0.62f);

        // Single sharp ridge warped by the already-evaluated organic lobe curve (no crossing-wave checkerboard).
        var (r, dr) = SharpRidge(sEff * 0.24f + t * 0.11f + (lobe - 1f) * 2.4f - phase * 1.65f + seedTau * 1.3f);
        return (r, dr * 0.24f, dr * (0.11f + 2.4f * dLobeDt), env, dEnvDu);
    }

    private static (float Value, float Derivative) SharpRidge(float phase)
    {
        float s = MathF.Sin(phase);
        float c = MathF.Cos(phase);
        float rad = MathF.Sqrt(s * s + ChopRidgeSoftness);
        return ((1f - rad) * 1.48f - 0.52f, -1.48f * (s * c / rad));
    }

    public static float SmoothStep(float edge0, float edge1, float x)
    {
        float t = Math.Clamp((x - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }

    private static float SmoothStepDerivative(float edge0, float edge1, float x)
    {
        if (x <= edge0 || x >= edge1) return 0f;
        float t = (x - edge0) / (edge1 - edge0);
        return 6f * t * (1f - t) / (edge1 - edge0);
    }
}
