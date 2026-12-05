using Godot;
using System;

[GlobalClass]
public partial class AcousticPortal : Marker3D
{
    private const float NearMeters = 4;
    [Export] public PorchPressureDoor Door { get; set; }
    [Export] public AcousticRoom Room { get; set; } = AcousticRoom.Stone;
    [Export] public float ReachMeters { get; set; } = 14;

    public override void _Ready()
    {
        ArgumentNullException.ThrowIfNull(Door);
        if (!Enum.IsDefined(Room) || Room == AcousticRoom.OpenAir || !float.IsFinite(ReachMeters) || ReachMeters <= NearMeters)
            throw new InvalidOperationException($"Invalid room or reach for acoustic portal {GetPath()}.");
    }

    internal float Transmission(Vector3 listener, AcousticRoom room)
    {
        if (room != Room) return 0;
        float squaredDistance = GlobalPosition.DistanceSquaredTo(listener);
        float reach = ReachMeters;
        if (squaredDistance > reach * reach) return 0;
        return Mathf.Clamp(Door.Opening, 0, 1) * (1 - Mathf.SmoothStep(NearMeters, reach, Mathf.Sqrt(squaredDistance)));
    }
}
