using Godot;
using System;

internal readonly record struct IslandHlodView(
    Vector3 Eye, Vector3 Direction, float Near, float PixelScale, bool Orthographic)
{
    private const float ProjectionToPixelRadius = 0.5f;

    internal static bool TryCapture(Camera3D camera, out IslandHlodView view)
    {
        view = default;
        if (!GodotObject.IsInstanceValid(camera) || !camera.IsInsideTree()) return false;
        var viewport = camera.GetViewport();
        float height = viewport.GetVisibleRect().Size.Y * viewport.Scaling3DScale;
        if (!float.IsFinite(height) || height <= 0f) return false;
        var transform = camera.GetCameraTransform();
        float scale = MathF.Abs(camera.GetCameraProjection().Y.Y) * height * ProjectionToPixelRadius;
        if (!transform.IsFinite() || !float.IsFinite(scale) || scale <= 0f) return false;
        view = new(transform.Origin, -transform.Basis.Z.Normalized(), camera.Near, scale,
            camera.Projection == Camera3D.ProjectionType.Orthogonal);
        return true;
    }

    internal float ErrorPixels(Aabb bounds, float errorMeters)
    {
        if (Orthographic) return errorMeters * PixelScale;
        var center = bounds.GetCenter() - Eye;
        float radius = bounds.Size.Dot(Direction.Abs()) * ProjectionToPixelRadius;
        float depth = MathF.Max(Near, center.Dot(Direction) - radius);
        return errorMeters * PixelScale / depth;
    }

    internal float ForecastErrorPixels(Aabb bounds, Vector3 advance, float magnification, float errorMeters)
    {
        if (Orthographic) return errorMeters * PixelScale;
        float zoom = MathF.Max(1f, TelescopeItem.RaisedMagnification / magnification);
        float distance = MathF.Min(DistanceTo(bounds, Eye), DistanceTo(bounds, Eye + advance));
        return errorMeters * PixelScale * zoom / MathF.Max(Near, distance);
    }

    internal static bool IsInView(Aabb bounds, Godot.Collections.Array<Plane> frustum)
    {
        var center = bounds.GetCenter();
        var extent = bounds.Size * ProjectionToPixelRadius;
        foreach (var plane in frustum)
            if (plane.DistanceTo(center) > plane.Normal.Abs().Dot(extent)) return false;
        return true;
    }

    private static float DistanceTo(Aabb bounds, Vector3 point) =>
        point.DistanceTo(point.Clamp(bounds.Position, bounds.End));
}
