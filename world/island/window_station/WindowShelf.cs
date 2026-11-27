using Godot;
using System;

public partial class WindowShelf : MeshInstance3D
{
    public override void _EnterTree()
    {
        if (Mesh == null) throw new InvalidOperationException("The walkable shelf requires the station's surveyed sediment mesh.");
        GetNode<CollisionShape3D>("WalkableBed/Bathymetry").Shape ??= Mesh.CreateTrimeshShape();
    }
}
