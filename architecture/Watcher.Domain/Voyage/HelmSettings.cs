using System;

namespace Watcher.Domain.Voyage;

public readonly record struct HelmSettings(
    float MaxWheelDegrees, float Inertia, float PlayerStrength, float BaseDamping,
    float TensionDampingDrop, float BaseReturnStiffness, float WaterResistance,
    float ReturnDampingRatio, float ReturnDampingDrop, float RescueAssistMultiplier,
    float MouseTargetStiffness, float MouseTargetDamping, float RudderLagRate,
    float SlackHalfWidth, float ClunkFullSpeed, float RollAccelDeadzone, float KickGain,
    float MaxKick, float MaxVisualJitterDeg, float BaseEffortFloor, float EffortTorqueScale)
{
    public static HelmSettings Default { get; } = new(
        MaxWheelDegrees: 108f, Inertia: 1.2f, PlayerStrength: 4.8f, BaseDamping: 2.45f,
        TensionDampingDrop: .22f, BaseReturnStiffness: .90f, WaterResistance: 2.35f,
        ReturnDampingRatio: .81f, ReturnDampingDrop: .09f, RescueAssistMultiplier: 1.25f,
        MouseTargetStiffness: 6.50f, MouseTargetDamping: 2.35f, RudderLagRate: 4.60f,
        SlackHalfWidth: .015f, ClunkFullSpeed: .60f, RollAccelDeadzone: .15f, KickGain: 1.20f,
        MaxKick: 3.50f, MaxVisualJitterDeg: 4f, BaseEffortFloor: .25f, EffortTorqueScale: .18f);

    internal void Validate()
    {
        Require(MaxWheelDegrees == 108f, nameof(MaxWheelDegrees));
        ValidateSteering();
        ValidateFeedback();
        ValidateStability();
    }

    private void ValidateSteering()
    {
        Positive(Inertia, nameof(Inertia));
        Positive(PlayerStrength, nameof(PlayerStrength));
        Positive(BaseDamping, nameof(BaseDamping));
        Positive(BaseReturnStiffness, nameof(BaseReturnStiffness));
        Positive(MouseTargetStiffness, nameof(MouseTargetStiffness));
        Positive(RudderLagRate, nameof(RudderLagRate));
        Nonnegative(WaterResistance, nameof(WaterResistance));
        Nonnegative(MouseTargetDamping, nameof(MouseTargetDamping));
        Require(TensionDampingDrop is >= 0f and < .5f, nameof(TensionDampingDrop));
        Require(ReturnDampingRatio > 0f && ReturnDampingRatio <= 1f, nameof(ReturnDampingRatio));
        Require(ReturnDampingDrop >= 0f && ReturnDampingDrop < ReturnDampingRatio, nameof(ReturnDampingDrop));
        Require(float.IsFinite(RescueAssistMultiplier) && RescueAssistMultiplier >= 1f, nameof(RescueAssistMultiplier));
        Require(SlackHalfWidth is >= 0f and <= .015f, nameof(SlackHalfWidth));
    }

    private void ValidateFeedback()
    {
        Positive(ClunkFullSpeed, nameof(ClunkFullSpeed));
        Positive(RollAccelDeadzone, nameof(RollAccelDeadzone));
        Positive(MaxKick, nameof(MaxKick));
        Nonnegative(KickGain, nameof(KickGain));
        Nonnegative(EffortTorqueScale, nameof(EffortTorqueScale));
        Require(MaxVisualJitterDeg is >= 0f and <= 4f, nameof(MaxVisualJitterDeg));
        Require(BaseEffortFloor is >= .25f and <= 1f, nameof(BaseEffortFloor));
    }

    private void ValidateStability()
    {
        float fullStiffness = BaseReturnStiffness + WaterResistance;
        Require(fullStiffness + .40f < HelmDynamics.MinimumHandPulse * PlayerStrength, nameof(PlayerStrength));
        Require(float.IsFinite(PlayerStrength * RescueAssistMultiplier), nameof(RescueAssistMultiplier));
        float stiffness = MathF.Max(fullStiffness, MouseTargetStiffness);
        float damping = MathF.Max(BaseDamping + MouseTargetDamping,
            2f * ReturnDampingRatio * MathF.Sqrt(Inertia * fullStiffness));
        float step = HelmDynamics.MaxStep;
        float stability = (2f * step * damping + step * step * stiffness) / Inertia;
        Require(stability < 4f, nameof(Inertia));
    }

    private static void Positive(float value, string name) => Require(float.IsFinite(value) && value > 0f, name);
    private static void Nonnegative(float value, string name) => Require(float.IsFinite(value) && value >= 0f, name);

    private static void Require(bool valid, string name)
    {
        if (!valid) throw new ArgumentOutOfRangeException(name);
    }
}
