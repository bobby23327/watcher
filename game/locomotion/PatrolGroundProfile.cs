using Godot;
using System;

[GlobalClass]
public partial class PatrolGroundProfile : Resource
{
    [ExportGroup("Stopping and steering")]
    [Export] public Curve Acceleration { get; set; }
    [Export] public Curve Braking { get; set; }
    [Export] public Curve Turning { get; set; }

    [ExportGroup("Stairs")]
    [Export(PropertyHint.Range, "0.05,0.45,0.01,suffix:m")] public float StepHeight { get; set; } = 0.26f;
    [Export(PropertyHint.Range, "0.04,0.4,0.01,suffix:m")] public float TreadDepth { get; set; } = 0.12f;
    [Export(PropertyHint.Range, "0,0.5,0.01")] public float UphillLoss { get; set; } = 0.12f;
    [Export(PropertyHint.Range, "0,0.3,0.01")] public float DownhillGain { get; set; } = 0.06f;

    [ExportGroup("Crouch")]
    [Export(PropertyHint.Range, "0.55,1.6,0.01,suffix:m")] public float CrouchHeight { get; set; } = 1.12f;
    [Export(PropertyHint.Range, "0.1,2,0.01,suffix:m/s")] public float CrouchSpeed { get; set; } = 1.1f;
    [Export(PropertyHint.Range, "1,50,0.5")] public float PostureResponse { get; set; } = 22f;

    internal void Validate(CapsuleShape3D capsule)
    {
        ValidateRate(Acceleration, nameof(Acceleration));
        ValidateRate(Braking, nameof(Braking));
        ValidateRate(Turning, nameof(Turning));
        if (!(StepHeight > 0 && TreadDepth > 0 && CrouchSpeed > 0 && PostureResponse > 0))
            throw new ArgumentOutOfRangeException(nameof(StepHeight), "Step geometry, crouch speed and response must be positive.");
        if (!(CrouchHeight >= capsule.Radius * 2f && CrouchHeight < capsule.Height))
            throw new ArgumentOutOfRangeException(nameof(CrouchHeight), "Crouched height must fit the capsule diameter and standing height.");
        if (!(UphillLoss >= 0 && UphillLoss < 1 && DownhillGain >= 0))
            throw new ArgumentOutOfRangeException(nameof(UphillLoss), "Slope speed multipliers must preserve forward motion.");
    }

    private static void ValidateRate(Curve rate, string name)
    {
        ArgumentNullException.ThrowIfNull(rate, name);
        if (rate.PointCount < 2 || rate.MinDomain > 0 || rate.MaxDomain < 1)
            throw new ArgumentException("A motion rate needs a normalized speed or turning-angle domain.", name);
        for (int i = 0; i < rate.PointCount; i++)
            if (!(rate.GetPointPosition(i).Y > 0))
                throw new ArgumentOutOfRangeException(name, "Motion rates must be positive.");
    }
}
