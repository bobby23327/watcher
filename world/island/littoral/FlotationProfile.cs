using Godot;
using System;

[GlobalClass]
public partial class FlotationProfile : Resource
{
    [Export] public float FullLiftToWeight { get; set; } = 1.75f;
    [Export] public float DragPerSecond { get; set; } = 3;
    [Export] public float AngularDamping { get; set; } = 1.6f;
    [Export] public bool DistributedLift { get; set; } = true;
    [Export] public float BoxVolumeFraction { get; set; } = 0.8f;

    internal void Validate()
    {
        if (!(FullLiftToWeight > 0 && float.IsFinite(FullLiftToWeight) && DragPerSecond > 0 && float.IsFinite(DragPerSecond)
            && AngularDamping >= 0 && float.IsFinite(AngularDamping) && BoxVolumeFraction > 0 && BoxVolumeFraction <= 1))
            throw new InvalidOperationException($"Invalid flotation parameters in {ResourcePath}.");
    }
}
