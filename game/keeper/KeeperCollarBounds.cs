using Godot;
using System;

internal static class KeeperCollarBounds
{
    internal const float LipHeight = 1.481f;
    private const float NearMargin = .003f;
    private static readonly float PitchMargin = Mathf.DegToRad(.5f);

    internal static Aabb Measure(Vector3[] vertices, Transform3D toChest)
    {
        var minimum = Vector3.One * float.PositiveInfinity;
        var maximum = Vector3.One * float.NegativeInfinity;
        foreach (var point in vertices)
        {
            if (point.Y <= LipHeight) continue;
            var local = toChest * point;
            minimum = minimum.Min(local);
            maximum = maximum.Max(local);
        }
        if (!minimum.IsFinite() || !maximum.IsFinite())
            throw new InvalidOperationException("The keeper uniform has no collar rim above the chest.");
        return new(minimum, maximum - minimum);
    }

    internal static float FitPitch(Aabb collar, Transform3D chest, Camera3D lens, Vector3 aim)
    {
        float near = lens.Near;
        var slopes = lens.GetCameraProjection().GetViewportHalfExtents() / near;
        var eye = lens.GetCameraTransform();
        var inView = eye.AffineInverse() * chest;
        if (OutsideView(collar, inView, slopes, near)) return aim.X;
        var forward = new Vector3(-Mathf.Sin(aim.Y), 0f, -Mathf.Cos(aim.Y));
        float vertical = slopes.Y * Mathf.Abs(Mathf.Cos(aim.Z)) + slopes.X * Mathf.Abs(Mathf.Sin(aim.Z));
        chest.Origin -= eye.Origin;
        return Mathf.Max(aim.X, -PitchClearance(collar, chest, forward, near - NearMargin, Mathf.Atan(vertical)) + PitchMargin);
    }

    private static bool OutsideView(Aabb collar, Transform3D inView, Vector2 slopes, float near) =>
        Farthest(collar, inView, Vector3.Forward) < near - NearMargin ||
        Farthest(collar, inView, new(0f, 1f, -slopes.Y)) < -NearMargin ||
        Farthest(collar, inView, new(0f, -1f, -slopes.Y)) < -NearMargin ||
        Farthest(collar, inView, new(1f, 0f, -slopes.X)) < -NearMargin ||
        Farthest(collar, inView, new(-1f, 0f, -slopes.X)) < -NearMargin;

    private static float Farthest(Aabb collar, Transform3D transform, Vector3 axis)
    {
        var local = transform.Basis.Transposed() * axis;
        return axis.Dot(transform * collar.GetCenter()) + local.Abs().Dot(collar.Size * .5f);
    }

    private static float PitchClearance(Aabb collar, Transform3D fromEye, Vector3 forward, float near, float halfFov)
    {
        float below = float.PositiveInfinity, behind = float.PositiveInfinity;
        for (int corner = 0; corner < 8; corner++)
        {
            var point = fromEye * collar.GetEndpoint(corner);
            float depth = point.Dot(forward);
            float drop = -point.Y;
            float bearing = Mathf.Atan2(drop, depth);
            if (depth < 0f && drop < 0f) bearing += Mathf.Tau;
            below = Mathf.Min(below, bearing - halfFov);
            float distance = Mathf.Sqrt(depth * depth + drop * drop);
            if (distance > near) behind = Mathf.Min(behind, bearing - Mathf.Acos(near / distance));
        }
        // Either the entire rim stays below the image or it stays between the eye and the near plane.
        return Mathf.Max(below, behind);
    }
}
