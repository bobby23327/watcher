using Godot;
using System;

internal sealed class BoatBuoyancy
{
    private const float SeawaterDensity = 1025f;
    private const float CenterOfMassHeight = -0.19f;
    private const float LiftLimitHeight = 0.54f;
    private const float VerticalDragSeconds = 0.31f;
    private const float ReserveLiftGain = 1f;
    private const float ReserveDragSeconds = 0.08f;

    private readonly Vector4[] _probes;
    private readonly float _pressurePerMeter;
    internal float Mass { get; }
    internal Vector3 CenterOfMass { get; }
    internal float YawInertia { get; }

    internal BoatBuoyancy(Vector4[] probes, float gravity)
    {
        if (probes.Length == 0 || !float.IsFinite(gravity) || gravity <= 0f)
            throw new ArgumentException("The launch needs flotation probes and positive gravity.");
        float volume = 0f;
        float moment = 0f;
        float yawMoment = 0f;
        foreach (var probe in probes)
        {
            if (!probe.IsFinite() || probe.Y >= 0f || probe.W <= 0f)
                throw new ArgumentException("Flotation probes need a submerged base and a positive area.", nameof(probes));
            float displacement = -probe.Y * probe.W;
            volume += displacement;
            moment += displacement * probe.Z;
            yawMoment += displacement * (probe.X * probe.X + probe.Z * probe.Z);
        }
        _probes = probes;
        _pressurePerMeter = SeawaterDensity * gravity;
        Mass = volume * SeawaterDensity;
        CenterOfMass = new(0f, CenterOfMassHeight, moment / volume);
        YawInertia = SeawaterDensity * (yawMoment - moment * CenterOfMass.Z);
    }

    internal (Vector3 Force, Vector3 Torque) Evaluate(Transform3D pose, Vector3 velocity, Vector3 spin,
        Func<Vector2, float> surfaceHeight, float? sharedHeight)
    {
        float lift = 0f;
        Vector3 torque = Vector3.Zero;
        Vector3 center = pose.Basis * CenterOfMass;
        foreach (var probe in _probes)
        {
            var bottom = new Vector3(probe.X, probe.Y, probe.Z);
            var offset = pose.Basis * bottom;
            var point = pose.Origin + offset;
            float height = sharedHeight ?? surfaceHeight(new(point.X, point.Z));
            if (!float.IsFinite(height)) throw new InvalidOperationException("Flotation requires a finite water height.");
            float depth = Mathf.Clamp(height - point.Y, 0f, LiftLimitHeight - bottom.Y);
            if (depth <= 0f) continue;
            // Vertical forces act through the submerged column's center, relative to the rigid body's center of mass.
            var lever = offset + pose.Basis.Y * (depth * 0.5f) - center;
            float verticalSpeed = velocity.Y + spin.Cross(lever).Y;
            float designDraft = -bottom.Y;
            // Reserve buoyancy engages beyond the design draft, with added damping at deeper immersion.
            float reserve = Mathf.Max(0f, depth - designDraft);
            float immersion = depth / designDraft;
            float damping = VerticalDragSeconds * Mathf.Min(1f, immersion) + ReserveDragSeconds * Mathf.Clamp(immersion - 1f, 0f, 1f);
            float force = _pressurePerMeter * probe.W * Mathf.Max(0f, depth + ReserveLiftGain * reserve - verticalSpeed * damping);
            lift += force;
            torque += lever.Cross(Vector3.Up * force);
        }
        return (Vector3.Up * lift, torque);
    }
}
