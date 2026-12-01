using Godot;
using System;

public partial class LegacyLandingBody : StaticBody3D
{
    [Export] public Godot.Collections.Array<Shape3D> Shapes { get; set; } = [];
    [Export] public Godot.Collections.Array<Transform3D> ShapePoses { get; set; } = [];

    public override void _Ready()
    {
        if (Shapes.Count == 0 || Shapes.Count != ShapePoses.Count)
            throw new InvalidOperationException($"{Name} needs one landing pose per collision shape.");
        for (int i = 0; i < Shapes.Count; i++)
        {
            var shape = Shapes[i];
            var pose = ShapePoses[i];
            if (shape == null || !pose.IsFinite())
                throw new InvalidOperationException($"{Name} has an invalid landing collision at index {i}.");
            uint owner = CreateShapeOwner(this);
            ShapeOwnerSetTransform(owner, pose);
            ShapeOwnerAddShape(owner, shape);
        }
    }
}
