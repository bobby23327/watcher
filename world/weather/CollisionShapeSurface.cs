using Godot;
using System;

internal static class CollisionShapeSurface
{
    private const int CylinderSides = 12;

    internal static Vector3[] Faces(Shape3D shape)
    {
        if (shape is ConcavePolygonShape3D concave) return concave.GetFaces();
        using Mesh mesh = shape switch
        {
            BoxShape3D box => new BoxMesh { Size = box.Size },
            CylinderShape3D cylinder => new CylinderMesh
            {
                TopRadius = cylinder.Radius, BottomRadius = cylinder.Radius,
                Height = cylinder.Height, RadialSegments = CylinderSides, Rings = 0
            },
            ConvexPolygonShape3D convex => ConvexHull(convex),
            _ => throw new NotSupportedException($"A coastal waterline cannot be extracted from {shape.GetClass()}.")
        };
        return mesh.GetFaces();
    }

    internal static ArrayMesh ConvexHull(ConvexPolygonShape3D convex)
    {
        // Use the engine's solid hull independently of the collider's debug display settings.
        using var solid = new ConvexPolygonShape3D { Points = convex.Points };
        using var boundary = solid.GetDebugMesh();
        var mesh = new ArrayMesh();
        for (int i = 0; i < boundary.GetSurfaceCount(); i++)
        {
            if (boundary.SurfaceGetPrimitiveType(i) != Mesh.PrimitiveType.Triangles) continue;
            using var arrays = boundary.SurfaceGetArrays(i);
            mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        }
        if (mesh.GetSurfaceCount() == 0) throw new InvalidOperationException("A convex hull must enclose finite volume.");
        return mesh;
    }
}
