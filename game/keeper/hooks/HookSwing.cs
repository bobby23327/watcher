using Godot;
using System.Runtime.CompilerServices;

// Pendulum tuning for gear hung on a chest hook. The item's own rig profile sets the arm length; the rest is
// shared so every hook reads as the same restrained, well-damped hardware.
internal static class HookSwing
{
    internal const float Gravity = 9.81f;
    // Hung gear rests against the coat, so friction there absorbs part of each chest jolt before it reaches the swing.
    internal const float ChestCoupling = .55f;
    private const float MinLength = .06f, MaxLength = .30f, DampingRatio = .55f, LimitDegrees = 12f;
    private static readonly ConditionalWeakTable<HeldItemRigProfile, HeldItemRigProfile> Profiles = new();

    internal static HeldItemRigProfile ProfileFor(HeldItemRigProfile carried) =>
        Profiles.GetValue(carried, profile => new HeldItemRigProfile
        {
            PendulumLength = Mathf.Clamp(profile.BelowGrip, MinLength, MaxLength),
            DampingRatio = DampingRatio,
            SwingLimitDegrees = LimitDegrees,
            WindDrag = 0,
        });
}
