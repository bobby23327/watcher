using Godot;
using System;
using System.Collections.Generic;

internal readonly struct StructurePart(StructureMesh mesh, List<StructureCollisionPiece> collision, Transform3D frame)
{
    internal StructurePart At(Vector3 origin, Basis? basis = null)
        => new(mesh, collision, frame * new Transform3D(basis ?? Basis.Identity, origin));

    internal void Box(Vector3 center, Vector3 size, StructureFinish finish, bool solid = true)
    {
        if (size.X <= 0f || size.Y <= 0f || size.Z <= 0f)
            throw new ArgumentOutOfRangeException(nameof(size), size, "Structure boxes require positive dimensions.");
        if (mesh != null)
        {
            Vector3 half = size / 2f;
            Loft(Rectangle(center - Vector3.Up * half.Y, half.X, half.Z, 0f),
                Rectangle(center + Vector3.Up * half.Y, half.X, half.Z, 0f), finish, false);
        }
        if (collision != null && solid) Shape(new BoxShape3D { Size = size }, new(Basis.Identity, center));
    }

    internal void Beam(Vector3 a, Vector3 b, float width, float depth, StructureFinish finish, bool solid = true)
    {
        float length = a.DistanceTo(b);
        var local = At((a + b) / 2f, AlignY(b - a));
        local.Box(Vector3.Zero, new Vector3(width, length, depth), finish, solid);
    }

    internal void Tube(Vector3 a, Vector3 b, float radius, int sides, StructureFinish finish, bool solid = true)
    {
        var local = At(a, AlignY(b - a));
        float length = a.DistanceTo(b);
        if (mesh != null) local.Cylinder(length, radius, sides, finish);
        if (collision != null && solid)
            local.Shape(new CylinderShape3D { Height = length, Radius = radius },
                new(Basis.Identity, Vector3.Up * length / 2f));
    }

    internal void Block(Vector3 center, Vector3 size, float bevel, StructureFinish finish, bool solid = true)
    {
        Vector3 half = size / 2f;
        Loft(Rectangle(center - Vector3.Up * half.Y, half.X, half.Z, bevel),
            Rectangle(center + Vector3.Up * half.Y, half.X, half.Z, bevel), finish, solid);
    }

    internal void Loft(Vector3[] first, Vector3[] second, StructureFinish finish, bool solid = true, bool caps = true)
    {
        if (first.Length != second.Length || first.Length < 3)
            throw new ArgumentException("Loft sections require matching closed polygons.");
        if (mesh != null) LoftFaces(first, second, finish, caps);
        if (collision != null && solid)
        {
            var points = new Vector3[first.Length + second.Length];
            first.CopyTo(points, 0);
            second.CopyTo(points, first.Length);
            Hull(points);
        }
    }

    internal void Hull(Vector3[] points)
    {
        if (collision != null) Shape(new ConvexPolygonShape3D { Points = points }, Transform3D.Identity);
    }

    internal void Face(ReadOnlySpan<Vector3> face, Vector3 outward, StructureFinish finish)
    {
        if (mesh == null) return;
        Span<Vector3> transformed = stackalloc Vector3[face.Length];
        for (int i = 0; i < face.Length; i++) transformed[i] = frame * face[i];
        mesh.Face(transformed, frame.Basis * outward, finish);
    }

    internal static Vector3[] Rectangle(Vector3 center, float x, float z, float bevel)
    {
        if (bevel == 0f)
            return [center + new Vector3(-x, 0, -z), center + new Vector3(x, 0, -z),
                center + new Vector3(x, 0, z), center + new Vector3(-x, 0, z)];
        return [
            center + new Vector3(-x + bevel, 0, -z), center + new Vector3(x - bevel, 0, -z),
            center + new Vector3(x, 0, -z + bevel), center + new Vector3(x, 0, z - bevel),
            center + new Vector3(x - bevel, 0, z), center + new Vector3(-x + bevel, 0, z),
            center + new Vector3(-x, 0, z - bevel), center + new Vector3(-x, 0, -z + bevel),
        ];
    }

    internal static Vector3[] Ring(Vector3 center, float radius, int sides)
    {
        var ring = new Vector3[sides];
        for (int i = 0; i < sides; i++)
        {
            float angle = (i + 0.5f) * Mathf.Tau / sides;
            ring[i] = center + new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
        }
        return ring;
    }

    private void LoftFaces(Vector3[] first, Vector3[] second, StructureFinish finish, bool caps)
    {
        Vector3 start = Centroid(first);
        Vector3 end = Centroid(second);
        Vector3 center = (start + end) / 2f;
        if (caps)
        {
            Face(first, start - end, finish);
            Face(second, end - start, finish);
        }
        Span<Vector3> face = stackalloc Vector3[4];
        for (int i = 0; i < first.Length; i++)
        {
            int j = (i + 1) % first.Length;
            face[0] = first[i];
            face[1] = first[j];
            face[2] = second[j];
            face[3] = second[i];
            Vector3 outward = (face[0] + face[1] + face[2] + face[3]) / 4f - center;
            Face(face, outward, finish);
        }
    }

    private void Cylinder(float height, float radius, int sides, StructureFinish finish)
    {
        Vector3[] ring = Ring(Vector3.Zero, radius, sides);
        Vector3 axis = Vector3.Up * height;
        Span<Vector3> quad = stackalloc Vector3[4];
        for (int i = 0; i < sides; i++)
        {
            Vector3 a = ring[i];
            Vector3 b = ring[(i + 1) % sides];
            quad[0] = frame * a;
            quad[1] = frame * b;
            quad[2] = frame * (b + axis);
            quad[3] = frame * (a + axis);
            mesh.SmoothQuad(quad, frame.Basis * a.Normalized(), frame.Basis * b.Normalized(), finish);
        }
        Face(ring, Vector3.Down, finish);
        for (int i = 0; i < sides; i++) ring[i] += axis;
        Face(ring, Vector3.Up, finish);
    }

    private static Vector3 Centroid(Vector3[] points)
    {
        Vector3 total = Vector3.Zero;
        foreach (Vector3 point in points) total += point;
        return total / points.Length;
    }

    private static Basis AlignY(Vector3 direction)
    {
        Vector3 y = direction.Normalized();
        Vector3 reference = Mathf.Abs(y.Dot(Vector3.Up)) > 0.94f ? Vector3.Back : Vector3.Up;
        Vector3 x = y.Cross(reference).Normalized();
        return new Basis(x, y, x.Cross(y));
    }

    private void Shape(Shape3D shape, Transform3D local)
        => collision.Add(new(shape, frame * local));
}
