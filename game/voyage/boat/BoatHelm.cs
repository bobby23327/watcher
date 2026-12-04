using Godot;
using System;
using Watcher.Domain.Voyage;

internal readonly record struct HelmIntent(float Steering, float LeverRate, float? LeverTarget = null, float? WheelTarget = null)
{
    internal bool LeversReleased => Mathf.IsZeroApprox(LeverRate) && !LeverTarget.HasValue;

    internal void ValidateLevers()
    {
        if (!float.IsFinite(LeverRate) || Mathf.Abs(LeverRate) > 1f) throw new ArgumentOutOfRangeException(nameof(LeverRate));
        if (LeverTarget is float target && (!float.IsFinite(target) || Mathf.Abs(target) > 1f))
            throw new ArgumentOutOfRangeException(nameof(LeverTarget));
    }
}

internal sealed class BoatHelm
{
    private readonly BoatThrottle _throttle = new();
    private HelmDynamics _dynamics = HelmDynamics.CreateDefault();

    internal BoatEngine Engine { get; } = new();
    internal float LeverPosition => _throttle.Position;
    internal float LeverDemand => _throttle.Demand;
    internal BoatGear Gear => _throttle.Gear;
    internal float Throttle => _throttle.Effective;
    internal bool Shifted => _throttle.Shifted;
    internal ref readonly HelmDynamics Dynamics => ref _dynamics;

    internal void Configure(in HelmSettings settings) => _dynamics = HelmDynamics.Create(settings);

    internal bool Step(HelmIntent intent, bool permitThrust, float aheadSpeed, float delta, bool leverPreview = false,
        float seaState = 0f, float tension = 0f, float roll = 0f)
    {
        if (!float.IsFinite(aheadSpeed)) throw new ArgumentOutOfRangeException(nameof(aheadSpeed));
        intent.ValidateLevers();
        float speed = Math.Min(1f, MathF.Abs(aheadSpeed) / BoatDrive.CruiseMetersPerSecond);
        var input = new HelmInput(delta, intent.Steering, intent.WheelTarget.HasValue, intent.WheelTarget.GetValueOrDefault(),
            speed, seaState, tension, roll);
        if (!_dynamics.Step(input)) return false;
        _throttle.Step(intent, permitThrust && Engine.Mode == BoatEngineMode.Running, leverPreview, delta);
        return true;
    }

    internal bool ToggleEngine()
    {
        _throttle.Disengage();
        return Engine.Toggle();
    }

    internal void ResetRollSample() => _dynamics.ResetRollSample();

    internal void Reset()
    {
        _throttle.Reset();
        _dynamics.Reset();
    }
}
