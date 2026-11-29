using Godot;
using System;

public enum AcousticRoom { OpenAir, Stone, Wood, Glass, Wheelhouse, Cave }

[GlobalClass]
public partial class AcousticZone : Node3D
{
    [Export] public AcousticRoom Room { get; set; } = AcousticRoom.Stone;
    [Export] public Vector3 HalfExtents { get; set; } = Vector3.One;
    [Export] public int Priority { get; set; }
    [Export] public bool Cylindrical { get; set; }

    public override void _Ready()
    {
        if (!Enum.IsDefined(Room) || Room == AcousticRoom.OpenAir || !HalfExtents.IsFinite() ||
            HalfExtents.X <= 0 || HalfExtents.Y <= 0 || HalfExtents.Z <= 0)
            throw new InvalidOperationException($"Invalid acoustic zone at {GetPath()}.");
    }

    internal bool Encloses(Vector3 point)
    {
        var unit = ToLocal(point) / HalfExtents;
        if (Mathf.Abs(unit.Y) > 1) return false;
        return Cylindrical
            ? unit.X * unit.X + unit.Z * unit.Z <= 1
            : Mathf.Abs(unit.X) <= 1 && Mathf.Abs(unit.Z) <= 1;
    }
}
