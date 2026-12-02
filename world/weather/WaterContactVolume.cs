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
    private Mesh _surfaceSource;
    private ContactSurface? _surface;
    internal readonly record struct ContactSurface(Vector3[] Faces, Aabb Bounds, bool PositiveWinding);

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

    internal ContactSurface CaptureSurface()
    {
        var mesh = SurfaceMesh();
        if (mesh != _surfaceSource)
        {
            ReleaseSurface();
            _surfaceSource = mesh;
            _surfaceSource.Changed += InvalidateSurface;
        }
        _surface ??= ReadSurface(mesh);
        return _surface.Value;
    }

    private static ContactSurface ReadSurface(Mesh mesh)
    {
        var faces = mesh.GetFaces();
        var bounds = mesh.GetAabb();
        var center = bounds.GetCenter();
        double volume = 0;
        for (int index = 0; index < faces.Length; index += 3)
            volume += (faces[index] - center).Dot((faces[index + 1] - center).Cross(faces[index + 2] - center));
        if (!double.IsFinite(volume) || volume == 0)
            throw new InvalidOperationException("A water contact mesh must bound an oriented solid.");
        return new(faces, bounds, volume > 0);
    }

    private Mesh SurfaceMesh()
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
        return _faces ??= CollisionShapeSurface.ConvexHull(_hull);
    }

    public override void _ExitTree()
    {
        ReleaseSurface();
        ReleaseHull();
    }

    private void InvalidateSurface() => _surface = null;
    private void ReleaseSurface()
    {
        if (_surfaceSource != null) _surfaceSource.Changed -= InvalidateSurface;
        _surfaceSource = null;
        InvalidateSurface();
    }

    private void InvalidateFaces() => _faces = null;

    private void ReleaseHull()
    {
        if (_hull != null) _hull.Changed -= InvalidateFaces;
        _hull = null;
        InvalidateFaces();
    }
}
