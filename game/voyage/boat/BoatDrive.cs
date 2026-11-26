using Godot;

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

    internal static Vector2 Advance(Vector2 velocity, Vector2 forward, Vector2 drift, float throttle, float delta)
    {
        var lateral = Across(forward);
        var relative = velocity - drift;
        float ahead = relative.Dot(forward);
        float target = throttle * (throttle >= 0 ? CruiseMetersPerSecond : ReverseMetersPerSecond);
        float thrust = Acceleration(ahead, throttle);
        ahead = Mathf.MoveToward(ahead, target, thrust * delta);
        float slip = relative.Dot(lateral) * Mathf.Exp(-SideGrip * delta);
        return forward * ahead + lateral * slip + drift;
    }

    private static float Acceleration(float ahead, float throttle)
    {
        if (Mathf.IsZeroApprox(throttle)) return NeutralBraking;
        if (ahead * throttle < 0) return CounterThrustBraking;
        return throttle > 0 ? EngineAcceleration : ReverseAcceleration;
    }

    internal static float Turn(float yaw, Vector2 velocity, Vector2 drift, Vector2 input, float delta)
    {
        float ahead = (velocity - drift).Dot(Forward(yaw));
        if (Mathf.Abs(ahead) < MinimumSteeringSpeed && Mathf.IsZeroApprox(input.Y)) return yaw;
        float direction = Mathf.Sign(Mathf.Abs(ahead) >= MinimumSteeringSpeed ? ahead : input.Y);
        float steerage = Mathf.Max(Mathf.Abs(ahead) / CruiseMetersPerSecond, Mathf.Abs(input.Y) * PropWashSteering);
        float turnRate = Mathf.DegToRad(RudderDegreesPerSecond) * Mathf.Min(steerage, 1f);
        return Mathf.Wrap(yaw - input.X * turnRate * direction * delta, -Mathf.Pi, Mathf.Pi);
    }
}
