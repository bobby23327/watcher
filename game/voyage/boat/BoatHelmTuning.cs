using Godot;
using Watcher.Domain.Voyage;

[GlobalClass]
public partial class BoatHelmTuning : Resource
{
    private static readonly HelmSettings Default = HelmSettings.Default;

    [ExportGroup("Wheel")]
    [Export] public float Inertia { get; set; } = Default.Inertia;
    [Export] public float PlayerStrength { get; set; } = Default.PlayerStrength;
    [Export] public float BaseDamping { get; set; } = Default.BaseDamping;
    [Export] public float TensionDampingDrop { get; set; } = Default.TensionDampingDrop;
    [Export] public float BaseReturnStiffness { get; set; } = Default.BaseReturnStiffness;
    [Export] public float WaterResistance { get; set; } = Default.WaterResistance;
    [Export] public float ReturnDampingRatio { get; set; } = Default.ReturnDampingRatio;
    [Export] public float ReturnDampingDrop { get; set; } = Default.ReturnDampingDrop;
    [Export] public float RescueAssistMultiplier { get; set; } = Default.RescueAssistMultiplier;
    [Export] public float MouseTargetStiffness { get; set; } = Default.MouseTargetStiffness;
    [Export] public float MouseTargetDamping { get; set; } = Default.MouseTargetDamping;

    [ExportGroup("Rudder")]
    [Export] public float RudderLagRate { get; set; } = Default.RudderLagRate;
    [Export] public float SlackHalfWidth { get; set; } = Default.SlackHalfWidth;
    [Export] public float ClunkFullSpeed { get; set; } = Default.ClunkFullSpeed;

    [ExportGroup("Feedback")]
    [Export] public float RollAccelDeadzone { get; set; } = Default.RollAccelDeadzone;
    [Export] public float KickGain { get; set; } = Default.KickGain;
    [Export] public float MaxKick { get; set; } = Default.MaxKick;
    [Export] public float MaxVisualJitterDeg { get; set; } = Default.MaxVisualJitterDeg;
    [Export] public float BaseEffortFloor { get; set; } = Default.BaseEffortFloor;
    [Export] public float EffortTorqueScale { get; set; } = Default.EffortTorqueScale;

    internal HelmSettings Settings => new(Default.MaxWheelDegrees, Inertia, PlayerStrength, BaseDamping,
        TensionDampingDrop, BaseReturnStiffness, WaterResistance, ReturnDampingRatio, ReturnDampingDrop,
        RescueAssistMultiplier, MouseTargetStiffness, MouseTargetDamping, RudderLagRate, SlackHalfWidth,
        ClunkFullSpeed, RollAccelDeadzone, KickGain, MaxKick, MaxVisualJitterDeg, BaseEffortFloor, EffortTorqueScale);
}
