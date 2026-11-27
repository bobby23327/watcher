using Godot;
using System;

public enum KeeperHolster { Chest, Belt }

[GlobalClass]
public partial class HeldItemRigProfile : Resource
{
    [Export] public KeeperGrip Grip { get; set; } = KeeperGrip.Cylinder;
    [Export(PropertyHint.Range, "0.001,0.08,0.001,suffix:m")] public float GripRadius { get; set; } = .018f;
    [Export] public KeeperHolster Holster { get; set; } = KeeperHolster.Chest;
    [Export(PropertyHint.Range, "0.5,12,0.1,suffix:Hz")] public float Frequency { get; set; } = 4;
    [Export(PropertyHint.Range, "0.15,1.8,0.01")] public float DampingRatio { get; set; } = .8f;
    [Export(PropertyHint.Range, "-1,1,0.01")] public float Response { get; set; } = .1f;
    [Export(PropertyHint.Range, "0,75,1,degrees")] public float SwingLimitDegrees { get; set; }
    [Export(PropertyHint.Range, "0.05,1.5,0.01,suffix:m")] public float PendulumLength { get; set; } = .22f;
    [Export(PropertyHint.Range, "0,0.06,0.001")] public float WindDrag { get; set; } = .012f;

    internal void Validate()
    {
        if (!Enum.IsDefined(Grip) || !Enum.IsDefined(Holster))
            throw new InvalidOperationException("A held item needs a known grip and body mount.");
        RequireRange(GripRadius, .001f, .08f, nameof(GripRadius));
        RequireRange(Frequency, .5f, 12, nameof(Frequency));
        RequireRange(DampingRatio, .15f, 1.8f, nameof(DampingRatio));
        RequireRange(Response, -1, 1, nameof(Response));
        RequireRange(SwingLimitDegrees, 0, 75, nameof(SwingLimitDegrees));
        RequireRange(PendulumLength, .05f, 1.5f, nameof(PendulumLength));
        RequireRange(WindDrag, 0, .06f, nameof(WindDrag));
    }

    private static void RequireRange(float value, float low, float high, string field)
    {
        if (!float.IsFinite(value) || value < low || value > high)
            throw new ArgumentOutOfRangeException(field, value, $"Expected {low} to {high}.");
    }
}
