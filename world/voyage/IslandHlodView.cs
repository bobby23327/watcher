using Godot;
using System;

internal readonly record struct IslandHlodView(
    Vector3 Eye, Vector3 Direction, float Near, float PixelScale, bool Orthographic)
{
    private const float ProjectionToPixelRadius = 0.5f;

    internal readonly record struct CameraFrame(Transform3D Pose, Projection Projection, float PixelHeight);

    internal static bool TryCapture(Camera3D camera, out IslandHlodView view) => TryCapture(camera, out view, out _);

    internal static bool TryCapture(Camera3D camera, out IslandHlodView view, out CameraFrame frame)
    {
        view = default;
        frame = default;
        if (!GodotObject.IsInstanceValid(camera) || !camera.IsInsideTree()) return false;
        var viewport = camera.GetViewport();
        float height = viewport.GetVisibleRect().Size.Y * viewport.Scaling3DScale;
        if (!float.IsFinite(height) || height <= 0f) return false;
        var transform = camera.GetCameraTransform();
        var projection = camera.GetCameraProjection();
        float scale = MathF.Abs(projection.Y.Y) * height * ProjectionToPixelRadius;
        if (!transform.IsFinite() || !float.IsFinite(scale) || scale <= 0f) return false;
        view = new(transform.Origin, -transform.Basis.Z.Normalized(), camera.Near, scale,
            camera.Projection == Camera3D.ProjectionType.Orthogonal);
        frame = new(transform, projection, height);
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

    internal static bool IsInView(Aabb bounds, Godot.Collections.Array<Plane> frustum) =>
        IsInView(bounds, (Godot.Collections.Array)frustum);

    internal static bool IsInView(Aabb bounds, Godot.Collections.Array frustum)
    {
        var center = bounds.GetCenter();
        var extent = bounds.Size * ProjectionToPixelRadius;
        for (int i = 0; i < frustum.Count; i++)
        {
            var plane = frustum[i].AsPlane();
            if (plane.DistanceTo(center) > plane.Normal.Abs().Dot(extent)) return false;
        }
        return true;
    }

    private static float DistanceTo(Aabb bounds, Vector3 point) =>
        point.DistanceTo(point.Clamp(bounds.Position, bounds.End));
}
