using Godot;
using System;

[GlobalClass]
public partial class PatrolViewProfile : Resource
{
    [ExportGroup("Stride")]
    [Export] public Curve StepHeight { get; set; }
    [Export(PropertyHint.Range, "0,0.06,0.001,suffix:m")] public float UphillLean { get; set; } = 0.025f;
    [Export(PropertyHint.Range, "2,40,0.5")] public float StairResponse { get; set; } = 18f;
    [Export(PropertyHint.Range, "0,0.3,0.01,suffix:m")] public float MaxStairLag { get; set; } = 0.18f;
    [Export(PropertyHint.Range, "0,0.05,0.001,suffix:m")] public float WalkBob { get; set; } = 0.012f;
    [Export(PropertyHint.Range, "0,0.08,0.001,suffix:m")] public float RunBob { get; set; } = 0.021f;
    [Export(PropertyHint.Range, "0,4,0.05,degrees")] public float StrafeRollDegrees { get; set; } = 1.2f;
    [Export(PropertyHint.Range, "0.1,40,0.1,suffix:deg/s")] public float RollDegreesPerSecond { get; set; } = 12f;
    [Export(PropertyHint.Range, "0,10,0.1,degrees")] public float RunFovDegrees { get; set; } = 3f;
    [Export(PropertyHint.Range, "1,40,0.5")] public float MotionResponse { get; set; } = 14f;

    [ExportGroup("Gamepad")]
    [Export(PropertyHint.Range, "0,0.9,0.01")] public float LookDeadzone { get; set; } = 0.15f;
    [Export(PropertyHint.Range, "1,4,0.05")] public float LookExponent { get; set; } = 1.8f;
    [Export(PropertyHint.Range, "10,480,1,suffix:deg/s")] public float LookDegreesPerSecond { get; set; } = 170f;

    internal void Validate()
    {
        ArgumentNullException.ThrowIfNull(StepHeight);
        if (StepHeight.PointCount < 2)
            throw new InvalidOperationException("StepHeight must describe one stride from phase zero to one.");
        CheckRange(WalkBob, 0f, 0.05f, nameof(WalkBob));
        CheckRange(RunBob, 0f, 0.08f, nameof(RunBob));
        CheckRange(UphillLean, 0f, 0.06f, nameof(UphillLean));
        CheckRange(StairResponse, 2f, 40f, nameof(StairResponse));
        CheckRange(MaxStairLag, 0f, 0.3f, nameof(MaxStairLag));
        CheckRange(StrafeRollDegrees, 0f, 4f, nameof(StrafeRollDegrees));
        CheckRange(RollDegreesPerSecond, 0.1f, 40f, nameof(RollDegreesPerSecond));
        CheckRange(RunFovDegrees, 0f, 10f, nameof(RunFovDegrees));
        CheckRange(MotionResponse, 1f, 40f, nameof(MotionResponse));
        CheckRange(LookDeadzone, 0f, 0.9f, nameof(LookDeadzone));
        CheckRange(LookExponent, 1f, 4f, nameof(LookExponent));
        CheckRange(LookDegreesPerSecond, 10f, 480f, nameof(LookDegreesPerSecond));
    }

    private static void CheckRange(float value, float minimum, float maximum, string parameter)
    {
        if (!float.IsFinite(value) || value < minimum || value > maximum)
            throw new ArgumentOutOfRangeException(parameter, value, $"Expected [{minimum}, {maximum}].");
    }
}
