using System;
using System.Numerics;

namespace Watcher.Domain.Locomotion;

public readonly record struct LocomotionInput
{
    public static LocomotionInput Neutral => default;
    public Vector2 Horizontal { get; }
    public bool Fast { get; }
    public bool Jump { get; }
    public float Lift { get; }

    public LocomotionInput(Vector2 horizontal, bool fast, bool jump, float lift)
    {
        if (!float.IsFinite(horizontal.X) || !float.IsFinite(horizontal.Y))
            throw new ArgumentOutOfRangeException(nameof(horizontal));
        if (!float.IsFinite(lift) || Math.Abs(lift) > 1) throw new ArgumentOutOfRangeException(nameof(lift));
        Horizontal = horizontal.LengthSquared() > 1 ? Vector2.Normalize(horizontal) : horizontal;
        Fast = fast;
        Jump = jump;
        Lift = lift;
    }
}
