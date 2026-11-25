using Godot;
using System;

public abstract partial class FootprintSurface : Node
{
    [Export] public MeshInstance3D SurfaceMesh { get; set; }
    internal PhysicsBody3D Support => GetParent() as PhysicsBody3D
        ?? throw new InvalidOperationException($"Attach {Name} directly to its supporting body.");
    internal ShaderMaterial Material => SurfaceMesh?.MaterialOverride is ShaderMaterial { ResourceLocalToScene: true } material
        ? material : throw new InvalidOperationException($"{Name} requires a mesh with a scene-local footprint shader.");
    internal abstract bool Tidal { get; }
    internal abstract bool TryProject(Vector3 sole, out Vector3 mark);
}
