using Godot;

internal readonly record struct BoatDriveStep(Vector2 Velocity, Vector2 PropulsionDelta, Vector2 SideGripDelta);

internal static class BoatDrive
{
    internal const float CruiseMetersPerSecond = 6.25f;
    internal const float ReverseMetersPerSecond = 2.0f;
    private const float EngineAcceleration = 1.6f;
    private const float ReverseAcceleration = 1.1f;
    private const float NeutralBraking = 0.85f;
    private const float CounterThrustBraking = 2.3f;
    private const float SideGrip = 2.85f;
    private const float WindFactor = 0.024f;
    private const float MaximumDriftSpeed = 0.65f;
    private const float RudderDegreesPerSecond = 37f;
    private const float MinimumSteeringSpeed = 0.16f;
    private const float PropWashSteering = 0.33f;

    internal static Vector2 Forward(float yaw) => new(-Mathf.Sin(yaw), -Mathf.Cos(yaw));

    internal static Vector2 Across(Vector2 forward) => new(-forward.Y, forward.X);

    internal static Vector2 Drift(BoatWater water) => (water.Flow + water.Wind * WindFactor).LimitLength(MaximumDriftSpeed);

    internal static BoatDriveStep Advance(Vector2 velocity, Vector2 forward, Vector2 drift,
        float throttle, float propellerGrip, float delta, float engineAuthority = 1f)
    {
        var lateral = Across(forward);
        var relative = velocity - drift;
        float ahead = relative.Dot(forward);
        float target = throttle * (throttle >= 0 ? CruiseMetersPerSecond : ReverseMetersPerSecond);
        bool propelling = throttle * (target - ahead) > 0f;
        float acceleration = Acceleration(ahead, throttle) * (propelling ? propellerGrip : 1f);
        float poweredSpeed = Mathf.MoveToward(ahead, target, acceleration * delta);
        float forwardSpeed = poweredSpeed;
        if (engineAuthority < 1f)
        {
            float coastSpeed = Mathf.MoveToward(ahead, 0f, NeutralBraking * delta);
            forwardSpeed = Mathf.Lerp(coastSpeed, poweredSpeed, engineAuthority);
        }
        float across = relative.Dot(lateral);
        float lateralSpeed = across * Mathf.Exp(-SideGrip * delta);
        Vector2 propulsionDelta = propelling ? forward * ((poweredSpeed - ahead) * engineAuthority) : Vector2.Zero;
        Vector2 gripDelta = lateral * (lateralSpeed - across);
        return new(forward * forwardSpeed + lateral * lateralSpeed + drift, propulsionDelta, gripDelta);
    }

    private static float Acceleration(float ahead, float throttle)
    {
        if (Mathf.IsZeroApprox(throttle)) return NeutralBraking;
        if (ahead * throttle < 0) return CounterThrustBraking;
        return throttle > 0 ? EngineAcceleration : ReverseAcceleration;
    }

    internal static float Turn(float yaw, Vector2 velocity, Vector2 drift, Vector2 input, float propellerGrip, float delta)
    {
        float ahead = (velocity - drift).Dot(Forward(yaw));
        if (Mathf.Abs(ahead) < MinimumSteeringSpeed && Mathf.IsZeroApprox(input.Y)) return yaw;
        float direction = Mathf.Sign(Mathf.Abs(ahead) >= MinimumSteeringSpeed ? ahead : input.Y);
        float propellerSteerage = Mathf.Abs(input.Y) * PropWashSteering * propellerGrip;
        float steerage = Mathf.Max(Mathf.Abs(ahead) / CruiseMetersPerSecond, propellerSteerage);
        float turnRate = Mathf.DegToRad(RudderDegreesPerSecond) * Mathf.Min(steerage, 1f);
        return Mathf.Wrap(yaw - input.X * turnRate * direction * delta, -Mathf.Pi, Mathf.Pi);
    }
}
