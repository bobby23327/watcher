using Godot;

internal static class StructureRoof
{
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
