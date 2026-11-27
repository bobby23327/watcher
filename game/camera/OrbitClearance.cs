using Godot;

internal sealed class OrbitClearance
{
    private const float MaxArcStep = Mathf.Pi / 24f;
    private const float ContactGap = 0.004f;
    private readonly SphereShape3D _lens = new();
    private readonly PhysicsShapeQueryParameters3D _sweep = new();

    public OrbitClearance() => _sweep.Shape = _lens;

    public static float LensRadius(Camera3D camera)
    {
        var corner = camera.GetCameraProjection().GetViewportHalfExtents();
        return Mathf.Sqrt(camera.Near * camera.Near + corner.LengthSquared());
    }

    public Vector3 Sweep(Camera3D camera, Vector3 focus, float bearing, float pitch, float distance)
    {
        _lens.Radius = LensRadius(camera);
        var eye = camera.GlobalPosition;
        var initial = eye - focus;
        var yaw = Mathf.Atan2(initial.X, initial.Z);
        var tilt = Mathf.Asin(Mathf.Clamp(initial.Normalized().Y, -1f, 1f));
        var turn = Mathf.AngleDifference(yaw, bearing);
        var steps = Mathf.Max(1, Mathf.CeilToInt((Mathf.Abs(turn) + Mathf.Abs(pitch - tilt)) / MaxArcStep));
        var space = camera.GetWorld3D().DirectSpaceState;
        // The subject can itself be solid. Sweep from the last clear eye along the orbit arc.
        for (int i = 1; i <= steps; i++)
        {
            var t = (float)i / steps;
            var aim = Direction(yaw + turn * t, Mathf.Lerp(tilt, pitch, t));
            var next = focus + aim * Mathf.Lerp(initial.Length(), distance, t);
            var motion = next - eye;
            if (motion.IsZeroApprox()) continue;
            _sweep.Transform = new Transform3D(Basis.Identity, eye);
            _sweep.Motion = motion;
            var fraction = space.CastMotion(_sweep)[0];
            if (fraction < 1f)
                return eye + motion.Normalized() * Mathf.Max(0f, motion.Length() * fraction - ContactGap);
            eye = next;
        }
        return eye;
    }

    private static Vector3 Direction(float yaw, float tilt) =>
        new(Mathf.Sin(yaw) * Mathf.Cos(tilt), Mathf.Sin(tilt), Mathf.Cos(yaw) * Mathf.Cos(tilt));
}
