using System;

namespace Watcher.Domain.Magnetic;

// Continuous smooth spring-damped brass bezel ring (resets naturally on load; never persisted).
public struct CompassBezelState
{
    private const float NaturalFrequency = 15.5f;
    private const float DampingRatio = 0.68f; // Slight springy overshoot and clean settle
    private const float MaxSubstepSeconds = 1f / 60f;
    private const float MaxTotalStepSeconds = 0.25f;

    private float _targetAngle;
    private float _angle;
    private float _velocity;

    public readonly float AngleRadians => MagneticAngles.WrapPositive(_angle);
    public readonly float AngularSpeedRadiansPerSecond => MathF.Abs(_velocity);

    public void Nudge(float deltaRadians)
    {
        MagneticValidation.RequireFinite(deltaRadians, nameof(deltaRadians));
        _targetAngle += deltaRadians;
    }

    public float Step(float deltaSeconds)
    {
        if (!float.IsFinite(deltaSeconds) || deltaSeconds < 0f)
            throw new ArgumentOutOfRangeException(nameof(deltaSeconds));
        if (deltaSeconds == 0f) return AngleRadians;

        float clamped = MathF.Min(deltaSeconds, MaxTotalStepSeconds);
        int steps = Math.Max(1, (int)MathF.Ceiling(clamped / MaxSubstepSeconds));
        float dt = clamped / steps;
        for (int i = 0; i < steps; i++)
        {
            float error = _targetAngle - _angle;
            float accel = NaturalFrequency * NaturalFrequency * error
                - 2f * DampingRatio * NaturalFrequency * _velocity;
            _velocity += accel * dt;
            _angle += _velocity * dt;
        }
        return AngleRadians;
    }

    public void Reset() => _targetAngle = _angle = _velocity = 0f;
}
