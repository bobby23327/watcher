using Godot;
using System;

internal readonly record struct WindscreenSplash(float Strength, float FlightSeconds, Vector2 Center, float Radius)
{
    private const float MaximumFlightSeconds = 0.72f;
    private const float GravityMetersPerSecondSquared = 9.81f;
    private const float MinimumSplashRadius = 0.11f;
    private const float MaximumSplashRadius = 0.35f;

    internal static bool TryHit(Transform3D paneFromWorld, Vector3 worldOrigin, Vector3 relativeVelocity,
        float strength, Vector2 halfSize, out WindscreenSplash hit)
    {
        if (!worldOrigin.IsFinite()) throw new ArgumentOutOfRangeException(nameof(worldOrigin));
        if (!relativeVelocity.IsFinite()) throw new ArgumentOutOfRangeException(nameof(relativeVelocity));
        if (!(strength >= 0f && strength <= 1f)) throw new ArgumentOutOfRangeException(nameof(strength));
        hit = default;
        var origin = paneFromWorld * worldOrigin;
        var velocity = paneFromWorld.Basis * relativeVelocity;
        var gravity = paneFromWorld.Basis * (Vector3.Down * GravityMetersPerSecondSquared);
        if (strength == 0f || origin.Z >= 0f || !TryCrossing(origin.Z, velocity.Z, gravity.Z, out float time)) return false;

        var point = origin + velocity * time + gravity * (0.5f * time * time);
        var centre = new Vector2(point.X, point.Y);
        var clipped = centre.Clamp(-halfSize, halfSize);
        float radius = Mathf.Lerp(MinimumSplashRadius, MaximumSplashRadius, Mathf.Sqrt(strength));
        float deposited = strength * (1f - Mathf.SmoothStep(0f, radius, clipped.DistanceTo(centre)));
        if (deposited <= 0f) return false;
        hit = new(deposited, time, clipped, radius);
        return true;
    }

    private static bool TryCrossing(float origin, float speed, float gravity, out float time)
    {
        time = 0f;
        float discriminant = speed * speed - 2f * gravity * origin;
        if (discriminant <= 0f) return false;
        float crossing = speed + Mathf.Sqrt(discriminant);
        if (crossing <= 0f) return false;
        time = -2f * origin / crossing;
        return time <= MaximumFlightSeconds;
    }
}
