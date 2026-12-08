using System;
using System.Numerics;

namespace Watcher.Domain.Magnetic;

public readonly record struct CompassGimbalReading(float PitchRadians, float RollRadians, float StopImpactSpeed);

// Two-axis weighted brass gimbal for the launch binnacle.
// Swings smoothly around its raked mounting frame to counter wave pitch/roll, reporting stop impacts.
public struct CompassGimbalState
{
    private const float NaturalFrequency = 5.4f;
    private const float DampingRatio = 0.68f;
    private const float MinGravitySquared = 0.04f;
    private const float MaxSubstepSeconds = 1f / 60f;
    private const float MaxTotalStepSeconds = 0.25f;
    private const float MaxTorqueAngleRadians = 1.15f;
    public const float DefaultLimitRadians = 0.314f; // ~18 deg mechanical ring stop

    private float _pitch;
    private float _pitchVelocity;
    private float _roll;
    private float _rollVelocity;
    private bool _pitchOnStop;
    private bool _rollOnStop;
    private bool _initialized;

    public readonly float PitchRadians => _pitch;
    public readonly float RollRadians => _roll;

    public CompassGimbalReading Step(Vector3 apparentGravityBoatLocal, float deltaSeconds, float limitRadians = DefaultLimitRadians)
    {
        MagneticValidation.RequireFinite(apparentGravityBoatLocal, nameof(apparentGravityBoatLocal));
        if (!float.IsFinite(deltaSeconds) || deltaSeconds < 0f)
            throw new ArgumentOutOfRangeException(nameof(deltaSeconds));
        if (!float.IsFinite(limitRadians) || limitRadians <= 0f || limitRadians > MathF.PI * 0.45f)
            throw new ArgumentOutOfRangeException(nameof(limitRadians));

        var (targetPitch, targetRoll) = ComputeTargetAngles(apparentGravityBoatLocal, deltaSeconds == 0f);
        if (!_initialized || deltaSeconds == 0f)
        {
            _pitch = Math.Clamp(targetPitch, -limitRadians, limitRadians);
            _roll = Math.Clamp(targetRoll, -limitRadians, limitRadians);
            _pitchVelocity = _rollVelocity = 0f;
            _pitchOnStop = MathF.Abs(_pitch) >= limitRadians;
            _rollOnStop = MathF.Abs(_roll) >= limitRadians;
            _initialized = true;
            return new(_pitch, _roll, 0f);
        }

        float clampedDelta = MathF.Min(deltaSeconds, MaxTotalStepSeconds);
        int steps = Math.Max(1, (int)MathF.Ceiling(clampedDelta / MaxSubstepSeconds));
        float dt = clampedDelta / steps;
        float impact = 0f;
        for (int i = 0; i < steps; i++)
        {
            impact = MathF.Max(impact, StepAxis(ref _pitch, ref _pitchVelocity, ref _pitchOnStop, targetPitch, limitRadians, dt));
            impact = MathF.Max(impact, StepAxis(ref _roll, ref _rollVelocity, ref _rollOnStop, targetRoll, limitRadians, dt));
        }
        return new(_pitch, _roll, impact);
    }

    private readonly (float Pitch, float Roll) ComputeTargetAngles(Vector3 gravity, bool zeroIfFreefall)
    {
        if (gravity.LengthSquared() < MinGravitySquared)
            return zeroIfFreefall ? (0f, 0f) : (_pitch, _roll);
        float pitch = Math.Clamp(MathF.Atan2(-gravity.Z, -gravity.Y), -MaxTorqueAngleRadians, MaxTorqueAngleRadians);
        float roll = Math.Clamp(MathF.Atan2(gravity.X, -gravity.Y), -MaxTorqueAngleRadians, MaxTorqueAngleRadians);
        return (pitch, roll);
    }

    private static float StepAxis(ref float angle, ref float velocity, ref bool onStop, float target, float limit, float dt)
    {
        float accel = NaturalFrequency * NaturalFrequency * (target - angle)
            - 2f * DampingRatio * NaturalFrequency * velocity;
        velocity += accel * dt;
        angle += velocity * dt;

        if (MathF.Abs(angle) < limit)
        {
            onStop = false;
            return 0f;
        }
        float impact = onStop ? 0f : MathF.Abs(velocity);
        angle = Math.Clamp(angle, -limit, limit);
        velocity = 0f;
        onStop = true;
        return impact;
    }
}
