using Godot;
using System;

internal readonly record struct BoatDriveForces(Vector2 Net, Vector2 Thrust, Vector2 SideGrip);

internal static class BoatDrive
{
    internal const float CruiseMetersPerSecond = 12f;
    internal const float ReverseMetersPerSecond = 2f;
    private const float FullForwardThrustPerKilogram = 2.5956f;
    private const float FullReverseThrustPerKilogram = 1.10f;
    private const float ForwardLinearDrag = 0.0375f;
    private const float ForwardQuadraticDrag = 0.0149f;
    private const float DisplacementQuadraticFactor = 1.22f;
    private const float BowWaveDragPerSquareSpeed = 0.0875f;
    private const float ReverseLinearDrag = 0.25f;
    private const float ReverseQuadraticDrag = 0.15f;
    private const float LinearLeverPower = 0.30f;
    private const float QuadraticLeverPower = 0.70f;
    private const float SideGripPerSecond = 2.85f;
    private const float MaximumLateralAcceleration = 2.2f;
    private const float KelpDragPerKilogram = 0.25f;
    private const float FullKelpDragSpeed = 0.85f;
    private const float RudderDegreesPerSecond = 37f;
    private const float RudderReferenceSpeed = 6.25f;
    private const float MinimumSteeringSpeed = 0.16f;
    private const float PropWashSteering = 0.33f;

    internal static Vector2 Forward(float yaw) => new(-Mathf.Sin(yaw), -Mathf.Cos(yaw));

    internal static Vector2 Across(Vector2 forward) => new(-forward.Y, forward.X);

    internal static Vector2 Drift(BoatWater water) => water.Flow;

    internal static float Power(float throttle)
    {
        float lever = Mathf.Abs(throttle);
        return LinearLeverPower * lever + QuadraticLeverPower * lever * lever;
    }

    internal static BoatDriveForces Forces(Vector2 relative, Vector2 forward, float throttle, float shaftLoad,
        float planingBlend, float baseMass, float cruiseFraction, float kelpDensity)
    {
        float ahead = relative.Dot(forward);
        var across = Across(forward);
        float maximumThrust = throttle < 0f ? FullReverseThrustPerKilogram : FullForwardThrustPerKilogram;
        if (throttle > 0f && cruiseFraction < 1f)
        {
            // Match thrust to drag at reduced cruise speed without overriding the hull's velocity.
            float cruiseDrag = Resistance(CruiseMetersPerSecond * cruiseFraction, planingBlend);
            maximumThrust = Mathf.Min(maximumThrust, cruiseDrag);
        }
        var thrust = forward * (Mathf.Sign(throttle) * maximumThrust * shaftLoad * baseMass);
        float kelpDrag = kelpDensity > 0f
            ? KelpDragPerKilogram * kelpDensity * Mathf.Clamp(ahead / FullKelpDragSpeed, -1f, 1f) : 0f;
        var drag = forward * ((Resistance(ahead, planingBlend) + kelpDrag) * baseMass);
        float sideAcceleration = Mathf.Clamp(-relative.Dot(across) * SideGripPerSecond,
            -MaximumLateralAcceleration, MaximumLateralAcceleration);
        var sideGrip = across * (sideAcceleration * baseMass);
        return new(thrust - drag + sideGrip, thrust, sideGrip);
    }

    private static float Resistance(float ahead, float planingBlend)
    {
        if (ahead < 0f) return ahead * (ReverseLinearDrag - ReverseQuadraticDrag * ahead);
        float quadratic = ForwardQuadraticDrag * Mathf.Lerp(DisplacementQuadraticFactor, 1f, planingBlend);
        return ahead * (ForwardLinearDrag + quadratic * ahead);
    }

    internal static float BowWaveResistance(float ahead, float bowWaveLoad, float mass)
    {
        // The hull spends forward momentum climbing a steep, wetted face before it reaches the crest.
        float speed = Mathf.Max(0f, ahead);
        return BowWaveDragPerSquareSpeed * speed * speed * bowWaveLoad * mass;
    }

    // Steady still-water lever setting for route fixtures, with a submerged propeller.
    internal static float ThrottleForSpeed(float forwardSpeed)
    {
        if (!float.IsFinite(forwardSpeed)) throw new ArgumentOutOfRangeException(nameof(forwardSpeed));
        float maximumThrust = forwardSpeed < 0f ? FullReverseThrustPerKilogram : FullForwardThrustPerKilogram;
        float blend = forwardSpeed >= BoatPlaning.EngageSpeed ? 1f : 0f;
        float power = Mathf.Min(1f, Mathf.Abs(Resistance(forwardSpeed, blend)) / maximumThrust);
        float root = Mathf.Sqrt(LinearLeverPower * LinearLeverPower + 4f * QuadraticLeverPower * power);
        return Mathf.Sign(forwardSpeed) * (root - LinearLeverPower) / (2f * QuadraticLeverPower);
    }

    internal static float YawRate(float ahead, Vector2 input, float grip)
    {
        float speed = Mathf.Abs(ahead);
        if (speed < MinimumSteeringSpeed && Mathf.IsZeroApprox(input.Y)) return 0f;
        float direction = Mathf.Sign(speed >= MinimumSteeringSpeed ? ahead : input.Y);
        float steerage = Mathf.Max(speed / RudderReferenceSpeed, Mathf.Abs(input.Y) * PropWashSteering * grip);
        float rate = Mathf.DegToRad(RudderDegreesPerSecond) * Mathf.Min(steerage, 1f);
        float lateralLimit = MaximumLateralAcceleration / Mathf.Max(speed, MinimumSteeringSpeed);
        return -input.X * direction * Mathf.Min(rate, lateralLimit);
    }
}
