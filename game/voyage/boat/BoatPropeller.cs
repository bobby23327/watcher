using Godot;
using System;

internal readonly record struct BoatWakeInput(Vector3 PropellerPosition, Vector2 WaterRelativeVelocity, Vector2 Flow,
    Vector2 Wind, float Throttle, float PropellerGrip, float WashStrength);

internal sealed class BoatPropeller
{
    internal static readonly Vector3 DiscCenter = new(0f, -0.285f, 4.02f);
    private const float BladeTipRadius = 0.187f;
    private const float FullyVentilatedDepth = -0.08f;
    private const float VentilationSeconds = 0.08f;
    private const float RegripSeconds = 0.16f;
    private const float MinimumWashThrottle = 0.06f;
    private const float FullWashThrottle = 0.80f;

    internal float Grip { get; private set; } = 1f;
    internal Vector3 Position { get; private set; }

    internal float Load(float throttle) => Grip * BoatDrive.Power(throttle);

    internal void Observe(Transform3D pose, Func<Vector2, float> surfaceHeight, float delta)
    {
        Position = pose * DiscCenter;
        float height = surfaceHeight(new(Position.X, Position.Z));
        if (!float.IsFinite(height)) throw new InvalidOperationException("Propeller submergence requires a finite water height.");
        float immersed = Mathf.SmoothStep(FullyVentilatedDepth, BladeTipRadius, height - Position.Y);
        float seconds = immersed < Grip ? VentilationSeconds : RegripSeconds;
        Grip = Mathf.Lerp(Grip, immersed, 1f - Mathf.Exp(-delta / seconds));
    }

    internal Vector3 ThrustMoment(Vector3 force, Transform3D pose, Vector3 centerOfMass)
    {
        Vector3 lever = pose.Basis.Y * (DiscCenter.Y - centerOfMass.Y);
        return lever.Cross(force);
    }

    internal BoatWakeInput Wake(Vector2 velocity, BoatWater water, float throttle)
    {
        float wash = Grip * Mathf.SmoothStep(MinimumWashThrottle, FullWashThrottle, Mathf.Abs(throttle));
        return new(Position, velocity - water.Flow, water.Flow, water.Wind, throttle, Grip, wash);
    }

    internal void Reset()
    {
        Position = Vector3.Zero;
        Grip = 1f;
    }
}
