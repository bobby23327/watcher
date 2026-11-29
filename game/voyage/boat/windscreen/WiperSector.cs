using Godot;
using System;

internal readonly record struct WiperSector
{
    internal Vector2 Pivot { get; }
    internal float InnerRadius { get; }
    internal float OuterRadius { get; }
    internal float RightAngle { get; }
    internal float ParkAngle { get; }
    internal Vector4 SweepBounds => new(RightAngle, ParkAngle, InnerRadius, OuterRadius);

    internal WiperSector(Vector2 pivot, float innerRadius, float outerRadius, float rightAngle, float parkAngle)
    {
        if (!pivot.IsFinite()) throw new ArgumentOutOfRangeException(nameof(pivot));
        if (!(innerRadius > 0f && innerRadius < outerRadius && float.IsFinite(outerRadius)))
            throw new ArgumentOutOfRangeException(nameof(outerRadius));
        if (!(rightAngle >= -Mathf.Pi && rightAngle < Mathf.Pi && parkAngle > rightAngle && parkAngle - rightAngle < Mathf.Tau))
            throw new ArgumentOutOfRangeException(nameof(parkAngle));
        (Pivot, InnerRadius, OuterRadius, RightAngle, ParkAngle) = (pivot, innerRadius, outerRadius, rightAngle, parkAngle);
    }

    internal float AngleAt(float fraction) => Mathf.Lerp(RightAngle, ParkAngle, fraction);
    internal float SweepAngle(float phase, bool towardRight) =>
        AngleAt(0.5f - 0.5f * Mathf.Cos(Mathf.Pi * (towardRight ? 1f - phase : phase)));

    internal float SweepFraction(Vector2 point)
    {
        var offset = point - Pivot;
        float radius = offset.Length();
        if (radius < InnerRadius || radius > OuterRadius) return -1f;
        float angle = RightAngle + Mathf.PosMod(offset.Angle() - RightAngle, Mathf.Tau);
        return angle <= ParkAngle ? Mathf.InverseLerp(RightAngle, ParkAngle, angle) : -1f;
    }
}
