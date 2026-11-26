using Godot;
using System;

public partial class PatrolPlayer
{
    private const float HelmEyeHeight = 1.10f;
    private const float HelmAttitudeFollow = 0.65f;
    private const float PlacementClearance = 0.10f;
    private static readonly float HelmLookLimit = Mathf.DegToRad(115f);
    private Marker3D _helm;
    private float _boatLookYaw;

    internal bool Piloting => IsInstanceValid(_helm);
    internal float VoyageYaw => Piloting ? _helm.GlobalRotation.Y + _boatLookYaw : LookYaw;
    internal float VoyagePitch => _pitch;

    internal void TakeHelm(Marker3D helm, float yaw, float pitch)
    {
        ArgumentNullException.ThrowIfNull(helm);
        _helm = helm;
        _boatLookYaw = Mathf.Clamp(Mathf.AngleDifference(helm.GlobalRotation.Y, yaw), -HelmLookLimit, HelmLookLimit);
        _pitch = Mathf.Clamp(pitch, -PitchLimit, PitchLimit);
        _pendingYaw = 0f;
        Velocity = Vector3.Zero;
        SetLoadBearing(false);
        _collider.SetDeferred(CollisionShape3D.PropertyName.Disabled, true);
        FollowHelm();
        ResetPhysicsInterpolation();
    }

    internal void PlaceVoyager(Vector3 feet, float yaw, float pitch, Vector3 velocity)
    {
        _helm = null;
        _collider.SetDeferred(CollisionShape3D.PropertyName.Disabled, false);
        GlobalRotation = new Vector3(0, yaw, 0);
        _pendingYaw = 0f;
        _pitch = Mathf.Clamp(pitch, -PitchLimit, PitchLimit);
        PlaceEye(feet + Vector3.Up * EyeHeight);
        Velocity = velocity;
        SetLoadBearing(IsPhysicsProcessing());
    }

    internal bool HasStandingRoom(Vector3 feet)
    {
        var query = new PhysicsShapeQueryParameters3D
        {
            Shape = _capsule,
            Transform = new Transform3D(Basis.Identity, feet + _collider.Position + Vector3.Up * PlacementClearance),
            CollisionMask = CollisionMask,
            Exclude = new Godot.Collections.Array<Rid> { GetRid() },
        };
        return GetWorld3D().DirectSpaceState.IntersectShape(query, 1).Count == 0;
    }

    internal void ShiftVoyageFrame(Vector3 shift)
    {
        GlobalPosition += shift;
        Lens.GlobalPosition += shift;
        _lastEye += shift;
        _currentEye += shift;
        _lastCeiling += shift.Y;
        _currentCeiling += shift.Y;
        ResetPhysicsInterpolation();
    }

    private void FollowHelm()
    {
        GlobalPosition = _helm.GlobalPosition;
        GlobalRotation = new Vector3(0f, _helm.GlobalRotation.Y, 0f);
    }

    private void PresentHelm(float delta)
    {
        var pose = _helm.GetGlobalTransformInterpolated();
        var eye = pose.Origin + pose.Basis.Y * HelmEyeHeight;
        var level = new Basis(Vector3.Up, pose.Basis.GetEuler().Y);
        var seated = level.Slerp(pose.Basis, HelmAttitudeFollow);
        var aim = (seated * Basis.FromEuler(new Vector3(_pitch, _boatLookYaw, 0))).GetEuler();
        if (_storm != null) _storm.Present(delta, eye, aim, 0f);
        else
        {
            Lens.GlobalPosition = eye;
            Lens.GlobalRotation = aim;
        }
    }
}
