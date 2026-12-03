using Godot;
using System;

internal sealed class KeeperRagdollView : IDisposable
{
    private const float MaxDrop = .95f, MaxDrift = .50f, DriftInfluence = .66f;
    private const float FollowResponse = 12f, MinimumSweep = .0005f;
    private const float Clearance = .008f;
    private static readonly float Pitch = Mathf.DegToRad(9f), Roll = Mathf.DegToRad(7f);
    private readonly Camera3D _lens;
    private readonly PhysicalBone3D _head;
    private readonly SphereShape3D _clearance = new();
    private readonly PhysicsShapeQueryParameters3D _sweep;
    private Transform3D _start, _eye;
    private Vector3 _startHead;

    internal KeeperRagdollView(Camera3D lens, Transform3D eye, PhysicalBone3D head, uint mask)
    {
        _lens = lens;
        _head = head;
        _startHead = head.GlobalPosition;
        _start = _eye = eye.Orthonormalized();
        _sweep = new() { Shape = _clearance, CollisionMask = mask, Margin = Clearance };
        _lens.GlobalTransform = _eye;
    }

    internal void Present(float dt, bool reducedMotion)
    {
        if (reducedMotion) return;
        FollowHead(dt);
        _lens.GlobalTransform = _eye;
    }

    internal void Shift(Vector3 displacement)
    {
        _startHead += displacement;
        _start.Origin += displacement;
        _eye.Origin += displacement;
        _lens.GlobalTransform = _eye;
    }

    private void FollowHead(float dt)
    {
        var travel = _head.GlobalPosition - _startHead;
        float drop = Mathf.Clamp(-travel.Y, 0f, MaxDrop);
        var drift = (travel.Slide(Vector3.Up) * DriftInfluence).LimitLength(MaxDrift);
        float weight = 1f - Mathf.Exp(-FollowResponse * dt);
        var goal = _start.Origin + drift + Vector3.Down * drop;
        _eye.Origin = ClearPath(_eye.Origin.Lerp(goal, weight));
        float fall = (_start.Origin.Y - _eye.Origin.Y) / MaxDrop;
        var tilt = Basis.FromEuler(new(-Pitch * fall, 0f, Roll * fall));
        _eye.Basis = _eye.Basis.Slerp(_start.Basis * tilt, weight);
    }

    private Vector3 ClearPath(Vector3 next)
    {
        var motion = next - _eye.Origin;
        if (motion.LengthSquared() < MinimumSweep * MinimumSweep) return _eye.Origin;
        _clearance.Radius = OrbitClearance.LensRadius(_lens);
        _sweep.Transform = new(Basis.Identity, _eye.Origin);
        _sweep.Motion = motion;
        float contact = _lens.GetWorld3D().DirectSpaceState.CastMotion(_sweep)[0];
        return _eye.Origin + motion * contact;
    }

    public void Dispose()
    {
        _sweep.Dispose();
        _clearance.Dispose();
    }
}
