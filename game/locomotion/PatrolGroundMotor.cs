using Godot;
using System;

internal sealed class PatrolGroundMotor : IDisposable
{
    private const float GradeResponse = 5f;
    private const float GradeNoiseFloor = 0.12f;
    private const float FlatNormalTolerance = 0.025f;
    private const float PostureSnap = 0.002f;
    private readonly PatrolPlayer _owner;
    private readonly PatrolGroundProfile _profile;
    private readonly CollisionShape3D _collider;
    private readonly CapsuleShape3D _capsule;
    private readonly PatrolStepProbe _steps;
    private readonly ShapeCast3D _headroom;
    private readonly PhysicsShapeQueryParameters3D _standingQuery;
    private readonly float _standingHeight;
    private readonly float _eyeInset;
    private readonly float _footOffset;
    private bool _lowered;
    private Vector2 _surfaceSpeed;
    public float UphillGrade { get; private set; }

    public PatrolGroundMotor(PatrolPlayer owner, CollisionShape3D collider, PatrolGroundProfile profile)
    {
        _owner = owner ?? throw new ArgumentNullException(nameof(owner));
        _collider = collider ?? throw new ArgumentNullException(nameof(collider));
        _profile = profile ?? throw new ArgumentNullException(nameof(profile));
        _capsule = collider.Shape as CapsuleShape3D ?? throw new ArgumentException("Patrol movement requires a capsule.", nameof(collider));
        profile.Validate(_capsule);
        _standingHeight = _capsule.Height;
        _footOffset = collider.Position.Y - _standingHeight * 0.5f;
        _eyeInset = _footOffset + _standingHeight - SurveyWalker.EyeHeight;
        // Landing resets posture, so its overlap probe needs the standing geometry while the live capsule can shrink.
        _standingQuery = new()
        {
            Shape = (CapsuleShape3D)_capsule.Duplicate(),
            Exclude = new Godot.Collections.Array<Rid> { owner.GetRid() },
        };
        _steps = new PatrolStepProbe(owner, _capsule, profile);
        _headroom = PatrolStepProbe.CreateCast(owner, "StandingHeadroom", new SphereShape3D { Radius = _capsule.Radius });
    }

    public bool Crouched => _lowered || _capsule.Height < _standingHeight - PostureSnap;
    public float EyeLevel => _footOffset + _capsule.Height - _eyeInset;

    public bool HasStandingRoom(Vector3 feet)
    {
        _standingQuery.Transform = new Transform3D(Basis.Identity, feet + CapsuleCenter(_standingHeight));
        _standingQuery.CollisionMask = _owner.CollisionMask;
        using var overlaps = (Godot.Collections.Array)_owner.GetWorld3D().DirectSpaceState.IntersectShape(_standingQuery, 1);
        return overlaps.Count == 0;
    }

    public void SetCrouch(bool held, float delta)
    {
        if (!_owner.IsOnFloor()) _steps.ReleaseSupport();
        _lowered = held || (_capsule.Height < _standingHeight && !CanStand());
        float target = _lowered ? _profile.CrouchHeight : _standingHeight;
        if (_capsule.Height == target) return;
        float height = Mathf.Lerp(_capsule.Height, target, 1f - Mathf.Exp(-_profile.PostureResponse * delta));
        Resize(Mathf.Abs(target - height) < PostureSnap ? target : height);
    }

    private bool CanStand()
    {
        _headroom.Position = _collider.Position + Vector3.Up * (_capsule.Height * 0.5f - _capsule.Radius);
        _headroom.TargetPosition = Vector3.Up * (_standingHeight - _capsule.Height);
        _headroom.CollisionMask = _owner.CollisionMask;
        _headroom.ForceShapecastUpdate();
        for (int i = 0; i < _headroom.GetCollisionCount(); i++)
            if (_headroom.GetCollisionNormal(i).Y < 0) return false;
        return true;
    }

    private void Resize(float height)
    {
        _capsule.Height = height;
        _collider.Position = CapsuleCenter(height);
    }

    private Vector3 CapsuleCenter(float height) => _collider.Position with { Y = _footOffset + height * 0.5f };

    public Vector3 GroundVelocity(Vector3 current, Vector3 target, bool grounded, float delta)
    {
        if (Crouched) target = target.LimitLength(_profile.CrouchSpeed);
        if (!grounded)
        {
            UphillGrade = 0;
            return current.MoveToward(target, SurveyWalker.AirAcceleration * delta);
        }
        float grade = target.IsZeroApprox() ? 0f : SurfaceGrade(target.Normalized());
        UphillGrade = Mathf.Max(grade, 0f);
        target *= 1f - grade * (grade > 0f ? _profile.UphillLoss : _profile.DownhillGain);
        float rate = PlanarRate(current, target);
        if (!float.IsFinite(rate) || rate <= 0) throw new InvalidOperationException("A ground motion curve produced an invalid rate.");
        return current.MoveToward(target, rate * delta);
    }

    public void ObserveTravel(Vector3 realGroundTravel, bool supported, float delta)
    {
        if (!float.IsFinite(delta) || delta <= 0) throw new ArgumentOutOfRangeException(nameof(delta));
        float run = realGroundTravel.Slide(Vector3.Up).Length();
        var speed = supported && run > 0 ? new Vector2(run, realGroundTravel.Y) / delta : Vector2.Zero;
        _surfaceSpeed = _surfaceSpeed.Lerp(speed, 1f - Mathf.Exp(-GradeResponse * delta));
    }

    private float SurfaceGrade(Vector3 direction)
    {
        float normalGrade = -_owner.GetFloorNormal().Dot(direction);
        if (Mathf.Abs(normalGrade) > FlatNormalTolerance) return normalGrade;
        // A tread is locally horizontal, so its grade comes from recent rise over run.
        float travel = _surfaceSpeed.Length();
        return travel < GradeNoiseFloor ? 0f : _surfaceSpeed.Y / travel;
    }

    private float PlanarRate(Vector3 current, Vector3 target)
    {
        float speed = Mathf.Clamp(current.Length() / _owner.FastWalkingSpeed, 0f, 1f);
        if (target.IsZeroApprox()) return _profile.Braking.Sample(speed);
        float rate = target.LengthSquared() >= current.LengthSquared()
            ? _profile.Acceleration.Sample(speed) : _profile.Braking.Sample(speed);
        if (current.IsZeroApprox()) return rate;
        float turn = current.AngleTo(target) / Mathf.Pi;
        return Mathf.Lerp(rate, _profile.Turning.Sample(turn), turn);
    }

    public void TryStep(Vector3 planarMotion) => _steps.TryLift(planarMotion);

    public void Reset()
    {
        _lowered = false;
        _surfaceSpeed = Vector2.Zero;
        UphillGrade = 0;
        _steps.ReleaseSupport();
        Resize(_standingHeight);
    }

    public void Dispose()
    {
        _standingQuery.Dispose();
        _steps.Dispose();
        _headroom.Free();
    }
}
