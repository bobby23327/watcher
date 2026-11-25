using Godot;

public enum GullSupport { Rock, Rail }

[GlobalClass]
public partial class GullPerchSource : Node
{
    [Export] public CollisionShape3D Surface { get; set; }
    [Export] public GullSupport Support { get; set; }
}
