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

    private const float BoundsRoundoff = 0.00001f;
    private Transform3D _boundedTransform;
    private Vector3 _boundedExtents;
    private Aabb _bounds;

    public override void _Ready()
    {
        if (!Enum.IsDefined(Room) || Room == AcousticRoom.OpenAir || !HalfExtents.IsFinite() ||
            HalfExtents.X <= 0 || HalfExtents.Y <= 0 || HalfExtents.Z <= 0)
            throw new InvalidOperationException($"Invalid acoustic zone at {GetPath()}.");
    }

    internal bool MayEnclose(Vector3 point)
    {
        var world = GlobalTransform;
        // Rebase and stream-in can change the world transform before notifications are flushed.
        if (world != _boundedTransform || HalfExtents != _boundedExtents)
        {
            _boundedTransform = world;
            _boundedExtents = HalfExtents;
            var half = world.Basis.X.Abs() * HalfExtents.X + world.Basis.Y.Abs() * HalfExtents.Y
                + world.Basis.Z.Abs() * HalfExtents.Z;
            half += (world.Origin.Abs() + half + Vector3.One) * BoundsRoundoff;
            _bounds = new(world.Origin - half, 2f * half);
        }
        return _bounds.HasPoint(point);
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
