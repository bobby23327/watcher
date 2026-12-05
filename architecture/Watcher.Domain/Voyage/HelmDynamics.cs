using System;

namespace Watcher.Domain.Voyage;

public struct HelmDynamics
{
    internal const float MaxStep = .05f;
    internal const float MinimumHandPulse = .80f;
    private const float MinimumStep = 1e-5f;
    private const float InputDeadzone = .01f;
    private const float ReferenceSpeed = 12f;
    private const float RetainEnter = .28f / ReferenceSpeed;
    private const float RetainExit = .36f / ReferenceSpeed;
    private const float MidVibrationRate = 18.5f;
    private const float HighVibrationRate = 41.5f;

    private readonly HelmSettings _settings;
    private readonly bool _initialized;
    private float _linkage, _engagedSide;
    private float _pullPhase, _midPhase, _highPhase;
    private float _previousRoll;
    private bool _hasRoll, _retain;

    public float WheelAngle { get; private set; }
    public float WheelVelocity { get; private set; }
    public float RudderAngle { get; private set; }
    public float WheelVisualDeg => WheelAngle * _settings.MaxWheelDegrees + VisualJitterDeg;
    public float VisualJitterDeg { get; private set; }
    public float SteerDemand { get; private set; }
    public float Effort01 { get; private set; }
    public float KickImpulse01 { get; private set; }
    public float SlackClunk01 { get; private set; }

    private HelmDynamics(in HelmSettings settings)
    {
        _settings = settings;
        _initialized = true;
    }

    public static HelmDynamics CreateDefault() => Create(HelmSettings.Default);

    public static HelmDynamics Create(in HelmSettings settings)
    {
        settings.Validate();
        return new(settings);
    }

    public void Reset(float initialAngle = 0f)
    {
        RequireInitialized();
        if (!float.IsFinite(initialAngle) || MathF.Abs(initialAngle) > 1f)
            throw new ArgumentOutOfRangeException(nameof(initialAngle));
        this = new HelmDynamics(_settings)
        {
            WheelAngle = initialAngle,
            RudderAngle = initialAngle,
            _linkage = (1f - _settings.SlackHalfWidth) * initialAngle
        };
    }

    public void ResetRollSample()
    {
        RequireInitialized();
        _hasRoll = false;
        _previousRoll = 0f;
    }

    public bool Step(in HelmInput input)
    {
        RequireInitialized();
        input.Validate();
        if (input.Dt <= MinimumStep) return false;

        float step = MathF.Min(input.Dt, MaxStep);
        double rollAcceleration = ObserveRoll(input.HullRollVel, input.Dt);
        if (input.SpeedNorm <= RetainEnter) _retain = true;
        else if (input.SpeedNorm >= RetainExit) _retain = false;

        float speedSquared = input.SpeedNorm * input.SpeedNorm;
        float stiffness = _settings.BaseReturnStiffness + speedSquared * _settings.WaterResistance;
        float water = -stiffness * WheelAngle;
        bool hasAxis = MathF.Abs(input.SteerInput) > InputDeadzone;
        bool tracking = input.HasWheelTarget && !hasAxis;
        float player = PlayerTorque(input, step, water, tracking, hasAxis);
        float kick = KickTorque(rollAcceleration, speedSquared, input.SeaState, input.Tension);
        float damping = Damping(stiffness, input.Tension, tracking, hasAxis);
        float engagementSpeed = Integrate((double)player + water + kick, damping, step, _retain && !tracking && !hasAxis);
        FollowTransmission(step, engagementSpeed);
        PresentSignals(step, speedSquared, water, kick, input.SeaState, input.Tension);
        return true;
    }

    private double ObserveRoll(float roll, float elapsed)
    {
        double acceleration = _hasRoll ? ((double)roll - _previousRoll) / elapsed : 0d;
        _previousRoll = roll;
        _hasRoll = true;
        return acceleration;
    }

    private float PlayerTorque(in HelmInput input, float step, float water, bool tracking, bool hasAxis)
    {
        float axis = hasAxis ? input.SteerInput : 0f;
        float direction = tracking ? input.WheelTarget - WheelAngle : axis;
        double requested = tracking ? (double)_settings.MouseTargetStiffness * direction - water : 0d;
        SteerDemand = tracking ? (float)Math.Clamp(requested / _settings.PlayerStrength, -1d, 1d) : axis;
        if (MathF.Abs(direction) > InputDeadzone)
            _pullPhase = AdvancePhase(_pullPhase, (4.5f + 2.5f * input.Tension) * step);
        float capacity = _settings.PlayerStrength * (.90f + .10f * MathF.Sin(_pullPhase));
        if (direction * WheelAngle < 0f) capacity *= _settings.RescueAssistMultiplier;
        return tracking ? (float)Math.Clamp(requested, -capacity, capacity) : axis * capacity;
    }

    private float KickTorque(double acceleration, float speedSquared, float seaState, float tension)
    {
        if (_retain || _settings.KickGain == 0f) return 0f;
        double excess = Math.Max(0d, Math.Abs(acceleration) - _settings.RollAccelDeadzone);
        double edge = Math.Min(1d, excess / _settings.RollAccelDeadzone);
        double filtered = Math.CopySign(excess * edge * edge * (3d - 2d * edge), acceleration);
        double torque = -filtered * _settings.KickGain * (.25f + seaState)
            * (.35f + .65f * speedSquared) * (1f + .15f * tension);
        return (float)Math.Clamp(torque, -_settings.MaxKick, _settings.MaxKick);
    }

    private float Damping(float stiffness, float tension, bool tracking, bool hasAxis)
    {
        float active = _settings.BaseDamping * (1f - tension * _settings.TensionDampingDrop);
        if (tracking) return active + _settings.MouseTargetDamping;
        if (hasAxis) return active;
        float dampingRatio = _settings.ReturnDampingRatio - tension * _settings.ReturnDampingDrop;
        return 2f * dampingRatio * MathF.Sqrt(_settings.Inertia * stiffness);
    }

    private float Integrate(double drive, float damping, float step, bool retain)
    {
        if (retain)
        {
            WheelVelocity = 0f;
            return 0f;
        }
        double velocity = WheelVelocity + (drive - WheelVelocity * (double)damping) * step / _settings.Inertia;
        double angle = WheelAngle + velocity * step;
        WheelAngle = (float)Math.Clamp(angle, -1d, 1d);
        WheelVelocity = MathF.Abs(WheelAngle) == 1f && angle * velocity > 0d ? 0f : (float)velocity;
        return (float)Math.Abs(velocity);
    }

    private void FollowTransmission(float step, float engagementSpeed)
    {
        float slack = _settings.SlackHalfWidth;
        SlackClunk01 = 0f;
        float gap = WheelAngle - _linkage;
        if (slack == 0f) _linkage = WheelAngle;
        else if (MathF.Abs(gap) > slack)
        {
            float side = MathF.CopySign(1f, gap);
            _linkage = WheelAngle - side * slack;
            if (_engagedSide != 0f && side != _engagedSide)
                SlackClunk01 = Math.Min(1f, engagementSpeed / _settings.ClunkFullSpeed);
            _engagedSide = side;
        }
        float target = Math.Clamp(_linkage / (1f - slack), -1f, 1f);
        RudderAngle += (target - RudderAngle) * (1f - MathF.Exp(-_settings.RudderLagRate * step));
    }

    private void PresentSignals(float step, float speedSquared, float water, float kick, float seaState, float tension)
    {
        _midPhase = AdvancePhase(_midPhase, MidVibrationRate * step);
        _highPhase = AdvancePhase(_highPhase, HighVibrationRate * step);
        float amplitude = Math.Min(_settings.MaxVisualJitterDeg, _settings.MaxWheelDegrees *
            (.0015f + .016f * seaState + .009f * tension + .015f * MathF.Abs(RudderAngle) * speedSquared));
        VisualJitterDeg = amplitude * (.60f * MathF.Sin(_midPhase) + .40f * MathF.Sin(_highPhase));
        Effort01 = (float)Math.Min(1d, MathF.Abs(SteerDemand) *
            (_settings.BaseEffortFloor + MathF.Abs(water) * (double)_settings.EffortTorqueScale));
        KickImpulse01 = MathF.Abs(kick) / _settings.MaxKick;
    }

    private static float AdvancePhase(float phase, float delta)
    {
        phase += delta;
        return phase >= MathF.Tau ? phase - MathF.Tau : phase;
    }

    private readonly void RequireInitialized()
    {
        if (!_initialized) throw new InvalidOperationException("Create a configured helm before stepping or resetting it.");
    }
}
