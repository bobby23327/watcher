using Godot;

using System;

internal static class StructureRoof
{
    internal static Cover From(Action<StructurePart> build)
    {
        var mesh = new StructureMesh();
        build(new(mesh, null, Transform3D.Identity));
        return mesh.RainCover();
    }

    internal sealed class Cover(Vector3[] vertices, int[] indices, Aabb bounds)
    {
        private const float MinimumRiseMeters = 0.1f;

        internal bool Blocks(Vector3 origin, Vector3 rainward)
        {
            float last = bounds.End.Y - origin.Y;
            if (last <= MinimumRiseMeters) return false;
            Vector3 from = origin + rainward * Mathf.Max(MinimumRiseMeters, bounds.Position.Y - origin.Y);
            Vector3 to = origin + rainward * last;
            Vector3 low = from.Min(to), high = from.Max(to);
            if (high.X < bounds.Position.X || low.X > bounds.End.X ||
                high.Z < bounds.Position.Z || low.Z > bounds.End.Z) return false;
            for (int i = 0; i < indices.Length; i += 3)
                if (Intersects(origin, rainward, vertices[indices[i]], vertices[indices[i + 1]], vertices[indices[i + 2]]))
                    return true;
            return false;
        }

        private static bool Intersects(Vector3 origin, Vector3 direction, Vector3 a, Vector3 b, Vector3 c)
        {
            Vector3 edge = b - a, other = c - a;
            Vector3 cross = direction.Cross(other);
            float determinant = edge.Dot(cross);
            if (Mathf.IsZeroApprox(determinant)) return false;
            Vector3 offset = origin - a;
            float u = offset.Dot(cross) / determinant;
            Vector3 perpendicular = offset.Cross(edge);
            float v = direction.Dot(perpendicular) / determinant;
            return u >= 0f && v >= 0f && u + v <= 1f && other.Dot(perpendicular) / determinant > MinimumRiseMeters;
        }
    }

    internal static bool Contains(Vector2 point, Vector2 center, Vector2 half, float bevel)
    {
        Vector2 inset = half - (point - center).Abs();
        return inset.X >= 0f && inset.Y >= 0f && inset.X + inset.Y >= bevel;
    }

    internal static bool TryTilted(Vector2 point, Vector3 position, Basis basis, float y, Vector2 half,
        out float height)
    {
        Vector3 center = position + basis.Y * y;
        Vector2 delta = point - new Vector2(center.X, center.Z);
        Vector2 x = new(basis.X.X, basis.X.Z);
        Vector2 z = new(basis.Z.X, basis.Z.Z);
        float determinant = x.Cross(z);
        Vector2 local = new(delta.Cross(z) / determinant, x.Cross(delta) / determinant);
        height = center.Y + local.X * basis.X.Y + local.Y * basis.Z.Y;
        return Contains(local, Vector2.Zero, half, 2.5f);
    }
}
