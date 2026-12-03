using Godot;
using System;

internal sealed class KeeperRagdollView : IDisposable
{
    private const float FollowResponse = 12f, MinimumSweep = .0005f;
    private const float Clearance = .008f;
    private static readonly float MaximumTilt = Mathf.DegToRad(12f);
    private readonly Camera3D _lens;
    private readonly PhysicalBone3D _head;
    private readonly Transform3D _eyeInHead;
    private readonly Quaternion _initialOrientation;
    private readonly SphereShape3D _clearance = new();
    private readonly PhysicsShapeQueryParameters3D _sweep;
    private Transform3D _eye;

    internal KeeperRagdollView(Camera3D lens, Transform3D eye, PhysicalBone3D head, uint mask)
    {
        _lens = lens;
        _head = head;
        _eye = eye.Orthonormalized();
        _initialOrientation = _eye.Basis.GetRotationQuaternion();
        _eyeInHead = head.GlobalTransform.Orthonormalized().Inverse() * _eye;
        _sweep = new() { Shape = _clearance, CollisionMask = mask, Margin = Clearance };
        _lens.GlobalTransform = _eye;
    }

    internal void Present(float dt, bool reducedMotion)
    {
        FollowHead(dt, reducedMotion);
        _lens.GlobalTransform = _eye;
    }

    internal void Shift(Vector3 displacement)
    {
        _eye.Origin += displacement;
        _lens.GlobalTransform = _eye;
    }

    private void FollowHead(float dt, bool reducedMotion)
    {
        var goal = _head.GlobalTransform.Orthonormalized() * _eyeInHead;
        float weight = 1f - Mathf.Exp(-FollowResponse * dt);
        _eye.Origin = ClearPath(_eye.Origin.Lerp(goal.Origin, weight));
        _eye.Basis = reducedMotion ? new Basis(_initialOrientation) : _eye.Basis.Slerp(BoundedOrientation(goal.Basis), weight);
    }

    private Basis BoundedOrientation(Basis headEyeBasis)
    {
        var orientation = headEyeBasis.GetRotationQuaternion();
        float angle = _initialOrientation.AngleTo(orientation);
        return new(_initialOrientation.Slerp(orientation, angle > MaximumTilt ? MaximumTilt / angle : 1f));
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
