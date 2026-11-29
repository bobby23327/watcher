using Godot;
using System;

internal readonly record struct HelmIntent(float Steering, float LeverRate, float? LeverTarget = null)
{
    internal bool LeversReleased => Mathf.IsZeroApprox(LeverRate) && !LeverTarget.HasValue;

    internal void Validate()
    {
        if (!float.IsFinite(Steering) || Mathf.Abs(Steering) > 1f) throw new ArgumentOutOfRangeException(nameof(Steering));
        if (!float.IsFinite(LeverRate) || Mathf.Abs(LeverRate) > 1f) throw new ArgumentOutOfRangeException(nameof(LeverRate));
        if (LeverTarget is float target && (!float.IsFinite(target) || Mathf.Abs(target) > 1f))
            throw new ArgumentOutOfRangeException(nameof(LeverTarget));
    }
}

internal sealed class BoatHelm
{
    internal static readonly float WheelLockRadians = Mathf.DegToRad(108f);
    private const float StationaryMetersPerSecond = 0.28f;
    private const float NormalSteeringHz = 2.8f;
    private const float MaximumCenteringHz = 3.4f;
    private const float CenteringDamping = 0.82f;
    private const float KickbackDecay = 16f;
    private const float WheelSettlingDistance = 0.0008f;
    private const float WheelSettlingSpeed = 0.016f;
    private static readonly float MaximumKick = Mathf.DegToRad(3.0f) / WheelLockRadians;

    private readonly BoatThrottle _throttle = new();
    private BoatSpring _wheel;
    private float _kickback;

    internal BoatEngine Engine { get; } = new();
    internal float LeverPosition => _throttle.Position;
    internal float LeverDemand => _throttle.Demand;
    internal BoatGear Gear => _throttle.Gear;
    internal float Throttle => _throttle.Effective;
    internal bool Shifted => _throttle.Shifted;
    internal float Steering => Mathf.Clamp(_wheel.Position + _kickback, -1f, 1f);

    internal void Step(HelmIntent intent, bool permitThrust, float aheadSpeed, float delta, bool leverPreview = false)
    {
        intent.Validate();
        _throttle.Step(intent, permitThrust && Engine.Mode == BoatEngineMode.Running, leverPreview, delta);
        TurnWheel(intent.Steering, Mathf.Abs(aheadSpeed), delta);
    }

    private void TurnWheel(float steering, float speed, float delta)
    {
        bool released = Mathf.IsZeroApprox(steering);
        float target = released && speed < StationaryMetersPerSecond ? _wheel.Position : steering;
        float frequency = released
            ? Mathf.Lerp(1.8f, MaximumCenteringHz, Mathf.SmoothStep(StationaryMetersPerSecond, 12f, speed))
            : NormalSteeringHz;
        _wheel.Step(target, frequency, released ? CenteringDamping : 1f, delta);
        _wheel.Limit(1f);
        if (Mathf.Abs(_wheel.Position - target) < WheelSettlingDistance && Mathf.Abs(_wheel.Velocity) < WheelSettlingSpeed)
            _wheel.Reset(target);
        _kickback *= Mathf.Exp(-KickbackDecay * delta);
    }

    internal float KickWheel(float signedLoad)
    {
        _kickback = Mathf.Clamp(_kickback + signedLoad * MaximumKick, -MaximumKick, MaximumKick);
        return Mathf.Abs(signedLoad);
    }

    internal bool ToggleEngine()
    {
        _throttle.Disengage();
        return Engine.Toggle();
    }

    internal void Reset()
    {
        _throttle.Reset();
        _wheel.Reset();
        _kickback = 0f;
    }
}
