using Godot;

internal static class LaunchRainCover
{
    private const float CockpitSoleMeters = 0.40f;
    private const float CheckRadiusSquared = 16f;
    internal static readonly Vector4 Roof = new(3.28f, -1.28f, 1.27f, 1.22f);
    internal static readonly Transform3D GlassFromHull = new Transform3D(new Basis(Vector3.Right, 0.2254f),
        new Vector3(-0.25f, 2.3505143f, -0.6985015f)).AffineInverse();

    internal static bool Encloses(Transform3D pose, Vector3 eye)
    {
        if (pose.Origin.DistanceSquaredTo(eye) > CheckRadiusSquared) return false;
        var point = pose.AffineInverse() * eye;
        return point.Y >= CockpitSoleMeters && point.Y < Roof.X && point.Z > Roof.Y && point.Z < Roof.Z
            && Mathf.Abs(point.X) < RoofHalfBeam(point.Z);
    }

    private static float RoofHalfBeam(float z)
    {
        // The hardtop stations match the moving rain occluder's tapered outline.
        if (z < -1.18f) return Mathf.Lerp(0.88f, 1.07f, (z - Roof.Y) / 0.10f);
        if (z < -0.89f) return Mathf.Lerp(1.07f, 1.16f, (z + 1.18f) / 0.29f);
        if (z < -0.58f) return Mathf.Lerp(1.16f, 1.20f, (z + 0.89f) / 0.31f);
        if (z < 0.68f) return Mathf.Lerp(1.20f, 1.215f, (z + 0.58f) / 1.26f);
        if (z < 1.15f) return Mathf.Lerp(1.215f, 1.185f, (z - 0.68f) / 0.47f);
        return Mathf.Lerp(1.185f, 1.08f, (z - 1.15f) / 0.12f);
    }
}
