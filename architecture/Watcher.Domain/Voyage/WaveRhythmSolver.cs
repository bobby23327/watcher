using System;

namespace Watcher.Domain.Voyage;

public struct WaveRhythmSolver
{
    private float _surfMomentum;
    private float _cutSmooth;
    private float _slamSmooth;
    private float _broachSmooth;

    public float SurfMomentum => _surfMomentum;
    public float QuarteringCut => _cutSmooth;
    public float HeadSlamPenalty => _slamSmooth;
    public float BeamBroach => _broachSmooth;

    public void Reset()
    {
        _surfMomentum = 0f;
        _cutSmooth = 0f;
        _slamSmooth = 0f;
        _broachSmooth = 0f;
    }

    public WaveRhythmOutput Step(in WaveRhythmSettings settings, in WaveRhythmInput input)
    {
        if (!float.IsFinite(input.DeltaSeconds) || input.DeltaSeconds < 0f)
            throw new ArgumentOutOfRangeException(nameof(input));
        if (!settings.Enabled || input.DeltaSeconds == 0f)
            return default;

        float dt = MathF.Min(input.DeltaSeconds, 0.1f);
        float slopeMag = MathF.Sqrt(input.ForwardWaterSlope * input.ForwardWaterSlope
            + input.SideWaterSlope * input.SideWaterSlope);
        float headAlign = slopeMag > 1e-4f ? input.ForwardWaterSlope / slopeMag : 0f;

        var (headSlamRaw, cutRaw) = EvaluateHeadAndQuartering(in settings, in input, slopeMag, headAlign);
        float surfSignal = EvaluateSurfSignal(in settings, in input, headAlign);
        var (broachRaw, rollTorque, yawTorque) = EvaluateBeamBroach(in settings, in input);

        AdvanceState(in settings, dt, surfSignal, cutRaw, headSlamRaw, broachRaw);

        float speedRoom = 1f - SmoothStep(settings.MaxSurfSpeedMetersPerSecond - 2.6f,
            settings.MaxSurfSpeedMetersPerSecond, input.AheadSpeedMps);
        float forwardBoost = _surfMomentum * settings.SurfAccelerationMetersPerSecondSquared * speedRoom
            * Math.Clamp(input.PropellerGrip, 0.25f, 1f);
        float headDrag = _slamSmooth * settings.HeadSlamDragMetersPerSecondSquared * Math.Clamp(input.AheadSpeedMps / 10f, 0f, 1.3f);
        float cutRelief = _cutSmooth * settings.ObliqueDragReliefFraction;
        float surfRelief = _surfMomentum * settings.SurfDragReductionFraction;
        float totalRelief = Math.Clamp(MathF.Max(cutRelief, surfRelief), 0f, 0.72f);

        float forwardAccel = forwardBoost - headDrag * (1f - cutRelief);
        float fovOffset = _surfMomentum * settings.MaxSurfFovDegrees * Math.Clamp((input.AheadSpeedMps - 7f) / 7f, 0f, 1f);
        float sprayBoost = Math.Clamp(_slamSmooth * 0.85f + _broachSmooth * 0.90f + _surfMomentum * 0.45f, 0f, 1f);
        float helmKick = Math.Clamp(_broachSmooth * 0.78f + _slamSmooth * 0.55f, 0f, 1f);

        return new WaveRhythmOutput(
            DeterminePhase(),
            forwardAccel,
            totalRelief,
            rollTorque,
            yawTorque,
            _surfMomentum,
            _cutSmooth,
            _slamSmooth,
            _broachSmooth,
            fovOffset,
            sprayBoost,
            helmKick);
    }

    private static (float HeadSlam, float QuarteringCut) EvaluateHeadAndQuartering(
        in WaveRhythmSettings s, in WaveRhythmInput input, float slopeMag, float headAlign)
    {
        if (input.ForwardWaterSlope <= 0f) return (0f, 0f);
        float climbingGate = SmoothStep(0.15f, 0.42f, headAlign);
        float steepness = MathF.Max(
            SmoothStep(s.HeadClimbSlopeThreshold, s.HeadClimbFullSlope, slopeMag) * climbingGate,
            Math.Clamp(input.BowWaveLoad * 0.85f, 0f, 1f) * SmoothStep(0.03f, 0.12f, input.ForwardWaterSlope));
        float movingForward = SmoothStep(2.5f, 8.5f, input.AheadSpeedMps);
        if (steepness <= 0f || movingForward <= 0f) return (0f, 0f);

        float headOn = SmoothStep(s.HeadOnAlignmentStart, s.HeadOnAlignmentFull, headAlign);
        float overThrottle = SmoothStep(s.HeadOnThrottleThreshold, 1f, MathF.Max(0f, input.Throttle));
        float slam = steepness * headOn * overThrottle * movingForward * (1f + 0.45f * input.RogueCrestFactor);

        // Reward a generous quartering sweet spot (~28-55 deg) where the bow slices the face cleanly.
        float cutUp = SmoothStep(s.ObliqueCutMinAlignment, s.ObliqueCutPeakAlignment, headAlign);
        float cutDown = 1f - SmoothStep(s.ObliqueCutPeakAlignment + 0.14f, s.ObliqueCutMaxAlignment, headAlign);
        float oblique = cutUp * cutDown;
        float cut = steepness * oblique * movingForward * (0.45f + 0.55f * SmoothStep(0.15f, 0.85f, input.Throttle));
        return (Math.Clamp(slam, 0f, 1f), Math.Clamp(cut, 0f, 1f));
    }

    private static float EvaluateSurfSignal(in WaveRhythmSettings s, in WaveRhythmInput input, float headAlign)
    {
        if (input.Throttle < s.SurfMinThrottle || input.AheadSpeedMps < s.SurfMinSpeedMetersPerSecond)
            return 0f;
        float downSlope = MathF.Max(0f, -input.ForwardWaterSlope);
        float slopeWeight = SmoothStep(s.SurfSlopeThreshold, s.SurfFullSlope, downSlope);
        float alignWeight = SmoothStep(0.42f, 0.88f, -headAlign);
        float throttleWeight = SmoothStep(s.SurfMinThrottle, 0.88f, input.Throttle);
        float gripWeight = SmoothStep(0.28f, 0.72f, input.PropellerGrip);
        float baseSurf = slopeWeight * alignWeight * throttleWeight * gripWeight;
        float rogueSurf = input.RogueBackSlopeFactor * throttleWeight * gripWeight * s.RogueBackSurfBonus;
        return Math.Clamp(baseSurf + rogueSurf, 0f, 1f);
    }

    private static (float Broach, float RollTorque, float YawTorque) EvaluateBeamBroach(
        in WaveRhythmSettings s, in WaveRhythmInput input)
    {
        float sideMag = MathF.Abs(input.SideWaterSlope);
        float sideWave = SmoothStep(s.BeamSlopeThreshold, s.BeamFullSlope, sideMag);
        float rogueSide = input.RogueCrestFactor * input.RogueBroadsideAlignment;
        float broach = Math.Clamp(MathF.Max(sideWave * 0.78f, rogueSide * 1.05f), 0f, 1f);
        if (broach <= 0.001f) return (0f, 0f, 0f);

        float sign = sideMag > 1e-4f ? MathF.Sign(input.SideWaterSlope) : 1f;
        // Fade roll torque out safely before the configured roll ceiling so the boat never capsizes into a softlock.
        float maxRollRad = s.MaxSafeRollDegrees * (MathF.PI / 180f);
        float rollSafety = 1f - SmoothStep(maxRollRad * 0.62f, maxRollRad, MathF.Abs(input.HullRollRadians));
        float sameDirection = MathF.Sign(input.HullRollRadians) == sign ? rollSafety : 1f;
        float rollTorque = sign * broach * s.BeamRollTorqueScale * sameDirection;
        float speedFactor = SmoothStep(1.2f, 7.5f, MathF.Abs(input.AheadSpeedMps));
        float yawTorque = -sign * broach * s.BeamYawTorqueScale * (0.35f + 0.65f * speedFactor);
        return (broach, rollTorque, yawTorque);
    }

    private void AdvanceState(in WaveRhythmSettings s, float dt, float surfSignal, float cutRaw, float slamRaw, float broachRaw)
    {
        if (surfSignal > _surfMomentum)
            _surfMomentum = MathF.Min(surfSignal, _surfMomentum + s.SurfChargeRatePerSecond * dt);
        else
            _surfMomentum = MathF.Max(surfSignal, _surfMomentum - s.SurfDecayRatePerSecond * dt);

        float rise = 1f - MathF.Exp(-7.5f * dt);
        float fall = 1f - MathF.Exp(-3.2f * dt);
        _cutSmooth += (cutRaw - _cutSmooth) * (cutRaw > _cutSmooth ? rise : fall);
        _slamSmooth += (slamRaw - _slamSmooth) * (slamRaw > _slamSmooth ? rise : fall);
        _broachSmooth += (broachRaw - _broachSmooth) * (broachRaw > _broachSmooth ? rise : fall);
    }

    private WaveRhythmPhase DeterminePhase()
    {
        if (_broachSmooth >= 0.35f && _broachSmooth >= _slamSmooth) return WaveRhythmPhase.BeamBroach;
        if (_slamSmooth >= 0.25f) return WaveRhythmPhase.HeadSlam;
        if (_surfMomentum >= 0.22f) return WaveRhythmPhase.Surfing;
        if (_cutSmooth >= 0.22f) return WaveRhythmPhase.QuarteringCut;
        return WaveRhythmPhase.Neutral;
    }

    private static float SmoothStep(float edge0, float edge1, float x)
    {
        if (edge1 <= edge0) return x >= edge1 ? 1f : 0f;
        float t = Math.Clamp((x - edge0) / (edge1 - edge0), 0f, 1f);
        return t * t * (3f - 2f * t);
    }
}
