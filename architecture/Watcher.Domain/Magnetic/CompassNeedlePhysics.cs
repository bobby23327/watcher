using System;
using System.Numerics;

namespace Watcher.Domain.Magnetic;

public readonly record struct CompassNeedleProfile(
    float YawNaturalFrequency,
    float YawDampingRatio,
    float DipNaturalFrequency,
    float DipDampingRatio,
    float MaxDipRadians,
    float JitterAmplitudeRadians,
    float DipJitterAmplitudeRadians,
    float JitterFrequencyScale,
    float DirectJitterFraction,
    float TurbulenceSpinGain,
    float ScrapeImpactThreshold)
{
    // Heavy oil-damped marine binnacle needle: calm over waves, still visibly shivers under anomalies.
    public static CompassNeedleProfile BoatLiquid => new(
        YawNaturalFrequency: 4.1f,
        YawDampingRatio: 0.86f,
        DipNaturalFrequency: 4.8f,
        DipDampingRatio: 0.88f,
        MaxDipRadians: 0.244f,            // ~14 deg
        JitterAmplitudeRadians: 0.105f,   // ~6.0 deg at full anomaly
        DipJitterAmplitudeRadians: 0.055f,
        JitterFrequencyScale: 0.68f,
        DirectJitterFraction: 0.42f,
        TurbulenceSpinGain: 4.8f,
        ScrapeImpactThreshold: 1.35f);

    // Light dry-pivot pocket needle: crisp, agile, highly expressive on subtle anomalies & nearby relics.
    public static CompassNeedleProfile HandheldDry => new(
        YawNaturalFrequency: 9.2f,
        YawDampingRatio: 0.48f,
        DipNaturalFrequency: 10.5f,
        DipDampingRatio: 0.52f,
        MaxDipRadians: 0.279f,            // ~16 deg
        JitterAmplitudeRadians: 0.215f,   // ~12.3 deg at full anomaly
        DipJitterAmplitudeRadians: 0.095f,
        JitterFrequencyScale: 1.0f,
        DirectJitterFraction: 0.52f,
        TurbulenceSpinGain: 8.2f,
        ScrapeImpactThreshold: 0.95f);
}

public readonly record struct CompassNeedleOutput(
    float YawRadians,
    float DipRadians,
    float GlassContactImpulse,
    float AnomalyIntensity);

// 2-DOF magnetic needle simulator (clockwise yaw from casing 12-o'clock + vertical magnetic dip)
// with mandatory aperiodic high-frequency micro-jitter whenever any magnetic anomaly is active.
public struct CompassNeedleState
{
    private const float AnomalyJitterThreshold = 0.015f;
    private const float MaxSubstepSeconds = 1f / 60f;
    private const float MaxTotalStepSeconds = 0.25f;
    private const float TurbulenceSpinOnset = 0.52f;
    private const float MaxAngularSpeed = 28f;

    private float _yaw;
    private float _yawVelocity;
    private float _dip;
    private float _dipVelocity;
    private double _jitterClock;
    private bool _initialized;

    public readonly float YawRadians => _yaw;
    public readonly float DipRadians => _dip;

    public CompassNeedleOutput Step(
        in MagneticSample sample,
        Vector3 dialRightWorld,
        Vector3 dialForwardWorld,
        in CompassNeedleProfile profile,
        float deltaSeconds,
        float seedOffset = 0f)
    {
        sample.Validate();
        MagneticValidation.RequireFinite(dialRightWorld, nameof(dialRightWorld));
        MagneticValidation.RequireFinite(dialForwardWorld, nameof(dialForwardWorld));
        if (!float.IsFinite(deltaSeconds) || deltaSeconds < 0f)
            throw new ArgumentOutOfRangeException(nameof(deltaSeconds));

        float targetYaw = TargetNeedleYaw(sample.FieldVector, dialRightWorld, dialForwardWorld, _yaw);
        float targetDip = Math.Clamp(sample.DipRadians, -profile.MaxDipRadians, profile.MaxDipRadians);
        if (!_initialized || deltaSeconds == 0f)
            return Snap(targetYaw, targetDip, sample.AnomalyIntensity);

        float clampedDelta = MathF.Min(deltaSeconds, MaxTotalStepSeconds);
        _jitterClock += clampedDelta;
        float impact = IntegrateSteps(targetYaw, targetDip, sample, profile, clampedDelta, seedOffset);
        var (directYaw, directDip) = DirectMicroJitter(sample.AnomalyIntensity, _jitterClock + seedOffset, profile);
        float presentedYaw = MagneticAngles.WrapPositive(_yaw + directYaw);
        float presentedDip = Math.Clamp(_dip + directDip, -profile.MaxDipRadians, profile.MaxDipRadians);
        return new(presentedYaw, presentedDip, impact, sample.AnomalyIntensity);
    }

    public void Reset()
    {
        _yaw = _yawVelocity = _dip = _dipVelocity = 0f;
        _jitterClock = 0d;
        _initialized = false;
    }

    private CompassNeedleOutput Snap(float targetYaw, float targetDip, float anomalyIntensity)
    {
        _yaw = MagneticAngles.WrapPositive(targetYaw);
        _dip = targetDip;
        _yawVelocity = 0f;
        _dipVelocity = 0f;
        _initialized = true;
        return new(_yaw, _dip, 0f, anomalyIntensity);
    }

    private float IntegrateSteps(float targetYaw, float targetDip, in MagneticSample sample,
        in CompassNeedleProfile profile, float totalDelta, float seedOffset)
    {
        int steps = Math.Max(1, (int)MathF.Ceiling(totalDelta / MaxSubstepSeconds));
        float dt = totalDelta / steps;
        float maxImpact = 0f;
        double baseTime = _jitterClock - totalDelta + seedOffset;

        for (int i = 0; i < steps; i++)
        {
            double t = baseTime + (i + 1) * dt;
            maxImpact = MathF.Max(maxImpact, IntegrateSubstep(targetYaw, targetDip, sample, profile, dt, t));
        }
        return maxImpact;
    }

    private float IntegrateSubstep(float targetYaw, float targetDip, in MagneticSample sample,
        in CompassNeedleProfile profile, float dt, double time)
    {
        float horizontal = Math.Clamp(sample.HorizontalStrength, 0f, 2f);
        float spinWildness = MagneticAngles.SmoothStep(TurbulenceSpinOnset, 1f, sample.Turbulence);
        float restoring = MathF.Max(0.08f, horizontal) * (1f - 0.82f * spinWildness);
        float omegaY = profile.YawNaturalFrequency;
        float errorY = MagneticAngles.ShortestDifference(_yaw, targetYaw);
        var (torqueJitterY, torqueJitterDip) = AnomalyTorque(sample, profile, time, spinWildness);

        float accelY = omegaY * omegaY * restoring * errorY
            - 2f * profile.YawDampingRatio * omegaY * _yawVelocity
            + torqueJitterY;
        _yawVelocity = Math.Clamp(_yawVelocity + accelY * dt, -MaxAngularSpeed, MaxAngularSpeed);
        _yaw = MagneticAngles.WrapPositive(_yaw + _yawVelocity * dt);

        return IntegrateDip(targetDip, profile, dt, torqueJitterDip, MathF.Abs(_yawVelocity));
    }

    private float IntegrateDip(float targetDip, in CompassNeedleProfile profile, float dt,
        float torqueJitterDip, float yawSpeed)
    {
        float omegaD = profile.DipNaturalFrequency;
        float accelD = omegaD * omegaD * (targetDip - _dip)
            - 2f * profile.DipDampingRatio * omegaD * _dipVelocity
            + torqueJitterDip;
        _dipVelocity += accelD * dt;
        _dip += _dipVelocity * dt;

        float impact = 0f;
        if (MathF.Abs(_dip) >= profile.MaxDipRadians)
        {
            float hitSpeed = MathF.Abs(_dipVelocity) + yawSpeed * 0.25f;
            if (hitSpeed >= profile.ScrapeImpactThreshold) impact = hitSpeed;
            _dip = Math.Clamp(_dip, -profile.MaxDipRadians, profile.MaxDipRadians);
            _dipVelocity *= -0.18f;
        }
        return impact;
    }

    private static (float YawTorque, float DipTorque) AnomalyTorque(
        in MagneticSample sample, in CompassNeedleProfile profile, double time, float spinWildness)
    {
        float strength = JitterEnvelope(sample.AnomalyIntensity);
        if (strength <= 0f && sample.SpinRateRadiansPerSecond == 0f) return (0f, 0f);

        float f = profile.JitterFrequencyScale;
        float burst = IrregularBurst(time);
        float yawNoise = IrregularWave(time * f, 0.31, 1.93, 4.17, 5.63);
        float dipNoise = IrregularWave(time * f, 2.11, 0.77, 3.41, 1.29);
        float omega = profile.YawNaturalFrequency;
        float yawTorque = omega * omega * profile.JitterAmplitudeRadians * (1f - profile.DirectJitterFraction)
            * strength * burst * yawNoise;

        float spinBias = sample.SpinRateRadiansPerSecond * omega * 1.4f;
        float wildSpin = spinWildness * profile.TurbulenceSpinGain * omega
            * (0.65f * MathF.Sin((float)(time * 1.9)) + 0.55f * MathF.Cos((float)(time * 5.3 + 1.2)));
        float dipTorque = profile.DipNaturalFrequency * profile.DipNaturalFrequency
            * profile.DipJitterAmplitudeRadians * (1f - profile.DirectJitterFraction) * strength * burst * dipNoise;
        return (yawTorque + spinBias + wildSpin, dipTorque);
    }

    private static (float DirectYaw, float DirectDip) DirectMicroJitter(
        float anomalyIntensity, double time, in CompassNeedleProfile profile)
    {
        float strength = JitterEnvelope(anomalyIntensity);
        if (strength <= 0f) return (0f, 0f);

        float f = profile.JitterFrequencyScale;
        float burst = IrregularBurst(time);
        float kick = SteppedTwitch(time * 23.0 * f);
        float yawWave = 0.76f * IrregularWave(time * f, 0.85, 2.41, 5.09, 3.71) + 0.24f * kick;
        float dipWave = IrregularWave(time * f, 1.73, 4.29, 0.59, 2.87);
        float yaw = profile.JitterAmplitudeRadians * profile.DirectJitterFraction * strength * burst * yawWave;
        float dip = profile.DipJitterAmplitudeRadians * profile.DirectJitterFraction * strength * burst * dipWave;
        return (yaw, dip);
    }

    private static float JitterEnvelope(float anomalyIntensity)
    {
        if (anomalyIntensity <= AnomalyJitterThreshold) return 0f;
        float normalized = Math.Clamp((anomalyIntensity - AnomalyJitterThreshold) / (1f - AnomalyJitterThreshold), 0f, 1f);
        return MathF.Pow(normalized, 0.58f);
    }

    private static float IrregularBurst(double t)
    {
        float raw = 0.50f
            + 0.26f * MathF.Sin((float)(t * 3.17))
            + 0.16f * MathF.Sin((float)(t * 7.43 + 1.1))
            + 0.13f * MathF.Cos((float)(t * 13.09 + 2.7));
        return 0.30f + 0.70f * Math.Clamp(raw, 0f, 1f);
    }

    private static float IrregularWave(double t, double p0, double p1, double p2, double p3) =>
        0.42f * MathF.Sin((float)(t * 71.0 + p0))
        + 0.31f * MathF.Sin((float)(t * 112.5 + p1))
        + 0.18f * MathF.Sin((float)(t * 167.8 + p2))
        + 0.09f * MathF.Sin((float)(t * 245.7 + p3));

    private static float SteppedTwitch(double steppedPhase)
    {
        long bucket = (long)Math.Floor(steppedPhase);
        uint h = unchecked((uint)(bucket * 747796405L + 2891336453L));
        h = ((h >> (int)((h >> 28) + 4)) ^ h) * 277803737u;
        h = (h >> 22) ^ h;
        return (h / (float)uint.MaxValue) * 2f - 1f;
    }

    // Computes clockwise needle bearing from the casing's 12-o'clock axis without foreshortening when tilted.
    public static float TargetNeedleYaw(Vector3 fieldWorld, Vector3 dialRightWorld, Vector3 dialForwardWorld, float fallbackYaw)
    {
        float fieldHorizontalSq = fieldWorld.X * fieldWorld.X + fieldWorld.Z * fieldWorld.Z;
        if (fieldHorizontalSq < 1e-6f) return fallbackYaw;

        float rightHorizontalSq = dialRightWorld.X * dialRightWorld.X + dialRightWorld.Z * dialRightWorld.Z;
        float rightX, rightZ, aheadX, aheadZ;
        if (rightHorizontalSq >= 0.04f)
        {
            float inv = 1f / MathF.Sqrt(rightHorizontalSq);
            rightX = dialRightWorld.X * inv;
            rightZ = dialRightWorld.Z * inv;
            aheadX = rightZ;
            aheadZ = -rightX;
        }
        else
        {
            float fwdHorizontalSq = dialForwardWorld.X * dialForwardWorld.X + dialForwardWorld.Z * dialForwardWorld.Z;
            if (fwdHorizontalSq < 1e-5f) return fallbackYaw;
            float inv = 1f / MathF.Sqrt(fwdHorizontalSq);
            aheadX = dialForwardWorld.X * inv;
            aheadZ = dialForwardWorld.Z * inv;
            rightX = -aheadZ;
            rightZ = aheadX;
        }

        float localRight = fieldWorld.X * rightX + fieldWorld.Z * rightZ;
        float localAhead = fieldWorld.X * aheadX + fieldWorld.Z * aheadZ;
        return MagneticAngles.WrapPositive(MathF.Atan2(localRight, localAhead));
    }
}
