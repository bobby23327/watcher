using Godot;

internal readonly record struct VoyageStructureReflectionFrame(
    Transform3D MirrorPose, Transform3D ToMirror, Rect2 Aperture, float Tide)
{
    internal const float NearPlane = 0.08f;
    internal const float FadeStartsMeters = 700f;
    internal const float FadeEndsMeters = 950f;
    private const float WaveSlopeMargin = 0.18f;

    internal static VoyageStructureReflectionFrame FromObserver(Camera3D observer, Transform3D eye, float tide)
    {
        // Invert the reflected up axis to keep a right-handed camera while preserving the horizontal framing.
        var basis = new Basis(FlipY(eye.Basis.X), -FlipY(eye.Basis.Y), FlipY(eye.Basis.Z));
        var pose = new Transform3D(basis, FlipY(eye.Origin) + Vector3.Up * (2f * tide));
        var projection = observer.GetCameraProjection();
        var halfSlopes = new Vector2(1f / projection.X.X, 1f / projection.Y.Y);
        var center = halfSlopes * new Vector2(projection.Z.X, -projection.Z.Y);
        var aperture = new Rect2(center - halfSlopes, 2f * halfSlopes).Grow(WaveSlopeMargin);
        return new(pose, pose.AffineInverse(), aperture, tide);
    }

    internal float DistanceWeight(Aabb bounds)
    {
        var eye = MirrorPose.Origin;
        float x = eye.X - Mathf.Clamp(eye.X, bounds.Position.X, bounds.End.X);
        float z = eye.Z - Mathf.Clamp(eye.Z, bounds.Position.Z, bounds.End.Z);
        return 1f - Mathf.SmoothStep(FadeStartsMeters, FadeEndsMeters, new Vector2(x, z).Length());
    }

    internal bool TryProject(Aabb world, out Rect2 slopes)
    {
        slopes = default;
        if (world.End.Y <= Tide) return false;
        if (world.Position.Y < Tide)
        {
            var waterline = new Vector3(world.Position.X, Tide, world.Position.Z);
            world = new(waterline, world.End - waterline);
        }
        var view = ToMirror * world;
        float far = -view.Position.Z;
        if (far <= NearPlane) return false;
        float near = Mathf.Max(NearPlane, -view.End.Z);
        var min = new Vector2(view.Position.X, view.Position.Y);
        var max = new Vector2(view.End.X, view.End.Y);
        var lower = (min / near).Min(min / far);
        var upper = (max / near).Max(max / far);
        slopes = new Rect2(lower, upper - lower).Intersection(Aperture);
        return slopes.HasArea();
    }

    private static Vector3 FlipY(Vector3 point) => new(point.X, -point.Y, point.Z);
}
