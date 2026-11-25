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
    private readonly float _standing;
    private readonly float _eyeInset;
    private readonly float _foot;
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
        _standing = _capsule.Height;
        _foot = collider.Position.Y - _standing * 0.5f;
        _eyeInset = _foot + _standing - SurveyWalker.EyeHeight;
        _steps = new PatrolStepProbe(owner, _capsule, profile);
        _headroom = PatrolStepProbe.CreateCast(owner, "StandingHeadroom", new SphereShape3D { Radius = _capsule.Radius });
    }

    public bool Crouched => _lowered || _capsule.Height < _standing - PostureSnap;
    public float EyeLevel => _foot + _capsule.Height - _eyeInset;

    public void SetCrouch(bool held, float delta)
    {
        if (!_owner.IsOnFloor()) _steps.ReleaseSupport();
        _lowered = held || (_capsule.Height < _standing && !CanStand());
        float target = _lowered ? _profile.CrouchHeight : _standing;
        if (_capsule.Height == target) return;
        float height = Mathf.Lerp(_capsule.Height, target, 1f - Mathf.Exp(-_profile.PostureResponse * delta));
        Resize(Mathf.Abs(target - height) < PostureSnap ? target : height);
    }

    private bool CanStand()
    {
        _headroom.Position = _collider.Position + Vector3.Up * (_capsule.Height * 0.5f - _capsule.Radius);
        _headroom.TargetPosition = Vector3.Up * (_standing - _capsule.Height);
        _headroom.CollisionMask = _owner.CollisionMask;
        _headroom.ForceShapecastUpdate();
        for (int i = 0; i < _headroom.GetCollisionCount(); i++)
            if (_headroom.GetCollisionNormal(i).Y < 0) return false;
        return true;
    }

    private void Resize(float height)
    {
        _capsule.Height = height;
        _collider.Position = _collider.Position with { Y = _foot + height * 0.5f };
    }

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
        Resize(_standing);
    }

    public void Dispose()
    {
        _steps.Dispose();
        _headroom.Free();
    }
}
