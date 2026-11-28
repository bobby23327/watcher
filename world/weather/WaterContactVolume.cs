using Godot;
using System;

/// <summary>A closed displacement body with one occupied height interval per vertical ray.</summary>
[Tool]
public partial class WaterContactVolume : Node
{
    internal static readonly StringName Group = "water_contact_volume";
    [Export] public Node3D Geometry { get; set; }
    private ConvexPolygonShape3D _hull;
    private ArrayMesh _faces;

    public override void _EnterTree() => AddToGroup(Group);

    public override void _Ready()
    {
        if (Geometry == null || Geometry.GetViewport() != GetViewport())
            throw new InvalidOperationException("A water contact volume requires a solid mesh in its own viewport.");
        if (Geometry is not (MeshInstance3D { Mesh: not null } or CollisionShape3D { Shape: ConvexPolygonShape3D }))
            throw new InvalidOperationException("Water contact requires a closed mesh or a convex displacement shape.");
    }

    internal Transform3D CapturePose(bool rebased)
    {
        var pose = Geometry.GlobalTransform;
        if (rebased) return pose;
        // Buoys and animated solids follow the render-time wave clock. Only a stepping rigid body
        // interpolates its root, exactly as the hull cutout does between physics steps.
        for (Node ancestor = Geometry; ancestor is Node3D; ancestor = ancestor.GetParent())
        {
            if (ancestor is RigidBody3D { Freeze: false } rigid)
                return rigid.GetGlobalTransformInterpolated() * (rigid.GlobalTransform.AffineInverse() * pose);
            if (ancestor is PhysicsBody3D) break;
        }
        return pose;
    }

    internal Mesh SurfaceMesh()
    {
        if (Geometry is MeshInstance3D { Mesh: { } mesh }) return mesh;
        if (Geometry is not CollisionShape3D { Shape: ConvexPolygonShape3D convex })
            throw new InvalidOperationException("Water contact requires a closed mesh or a convex displacement shape.");
        if (_hull != convex)
        {
            ReleaseHull();
            _hull = convex;
            _hull.Changed += InvalidateFaces;
        }
        return _faces ??= Triangulate(_hull);
    }

    private static ArrayMesh Triangulate(ConvexPolygonShape3D convex)
    {
        // Godot exposes its convex-hull triangulation through Shape3D. The private shape uses solid fill
        // independently of the collider's authoring display, and the capture omits the debug wire outline.
        using var solid = new ConvexPolygonShape3D { Points = convex.Points };
        var boundary = solid.GetDebugMesh();
        var mesh = new ArrayMesh();
        for (int i = 0; i < boundary.GetSurfaceCount(); i++)
        {
            if (boundary.SurfaceGetPrimitiveType(i) != Mesh.PrimitiveType.Triangles) continue;
            using var arrays = boundary.SurfaceGetArrays(i);
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        }
        if (mesh.GetSurfaceCount() == 0) throw new InvalidOperationException("The displacement hull must enclose finite volume.");
        return mesh;
    }

    public override void _ExitTree() => ReleaseHull();
    private void InvalidateFaces() => _faces = null;

    private void ReleaseHull()
    {
        if (_hull != null) _hull.Changed -= InvalidateFaces;
        _hull = null;
        InvalidateFaces();
    }
}
