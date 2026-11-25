using Godot;
using System;

internal sealed class PatrolStepProbe : IDisposable
{
    private const float ToeHeight = 0.035f;
    private const float ContactGap = 0.006f;
    private const float TreadEdgeInset = 0.025f;
    private const float TreadSeamTolerance = 0.018f;
    private const float LevelNormalY = 0.9999f;
    private readonly PatrolPlayer _owner;
    private readonly PatrolGroundProfile _profile;
    private const float ShoeRadius = 0.018f;
    private readonly ShapeCast3D _toe;
    private readonly CollisionShape3D _shoe;
    private readonly float _capsuleRadius;
    private readonly KinematicCollision3D _floorHit = new();
    private bool _lowerTread;
    private Vector3 _plant;
    private Vector3 _approach;
    private readonly PhysicsRayQueryParameters3D _treadRay = new();

    public PatrolStepProbe(PatrolPlayer owner, CapsuleShape3D capsule, PatrolGroundProfile profile)
    {
        _owner = owner;
        _profile = profile;
        _capsuleRadius = capsule.Radius;
        _shoe = new CollisionShape3D { Name = "TreadSupport", Shape = new SphereShape3D { Radius = ShoeRadius }, Disabled = true };
        owner.AddChild(_shoe);
        _toe = CreateCast(owner, "StairToe", new CylinderShape3D { Radius = capsule.Radius, Height = ToeHeight });
        _toe.Position = Vector3.Up * (ToeHeight * 0.5f + ContactGap);
        _treadRay.Exclude = new Godot.Collections.Array<Rid> { owner.GetRid() };
    }

    internal static ShapeCast3D CreateCast(PatrolPlayer owner, string name, Shape3D shape)
    {
        var cast = new ShapeCast3D { Name = name, Shape = shape, CollisionMask = owner.CollisionMask, Enabled = false };
        owner.AddChild(cast);
        cast.AddException(owner);
        return cast;
    }

    public void TryLift(Vector3 motion)
    {
        if (_lowerTread) ReleaseSupport();
        else UpdateSupport();
        if (motion.IsZeroApprox()) return;
        Vector3 direction = motion.Normalized();
        if (!FindRiser(motion, direction, out Vector3 edge))
        {
            if (_shoe.Disabled) TryDescend(motion, direction);
            return;
        }
        if (!FindTread(edge, direction, out float height)) return;
        float rise = height - _owner.GlobalPosition.Y + ContactGap;
        if (_owner.TestMove(_owner.GlobalTransform, Vector3.Up * rise)) return;
        Transform3D raised = _owner.GlobalTransform.Translated(Vector3.Up * rise);
        if (_owner.TestMove(raised, motion)) return;
        _owner.GlobalPosition += Vector3.Up * rise;
        _approach = direction;
        _plant = (edge + direction * TreadEdgeInset) with { Y = height };
        _shoe.Position = _owner.ToLocal(_plant) with { Y = ShoeRadius };
        _shoe.Disabled = false;
    }

    public void ReleaseSupport()
    {
        _lowerTread = false;
        _shoe.Disabled = true;
    }

    private void TryDescend(Vector3 motion, Vector3 direction)
    {
        float feet = _owner.GlobalPosition.Y;
        var near = _owner.GlobalPosition + motion + direction * TreadEdgeInset;
        if (!SampleTread(near, feet + ContactGap, feet - _profile.StepHeight, out var tread, out var normal)) return;
        float drop = feet - tread.Y;
        if (drop <= ToeHeight || drop > _profile.StepHeight || IsContinuousSlope(tread, normal, direction)) return;
        var far = near + direction * _profile.TreadDepth;
        if (!SampleTread(far, feet + ContactGap, feet - _profile.StepHeight, out var end, out _)) return;
        if (Mathf.Abs((end - tread).Dot(normal)) > TreadSeamTolerance) return;
        ReleaseSupport();
        Vector3 down = Vector3.Down * drop;
        if (_owner.TestMove(_owner.GlobalTransform, down, _floorHit)) down = _floorHit.GetTravel();
        float sweep = Mathf.Clamp(-down.Y - ContactGap, 0f, drop);
        _owner.GlobalPosition += Vector3.Down * sweep;
        // Heel contact on the upper lip can be too steep to count as a floor. The leading foot can already reach the next tread.
        Vector3 foot = tread.Lerp(end, TreadEdgeInset / _profile.TreadDepth);
        _shoe.Position = _owner.ToLocal(foot + Vector3.Up * ShoeRadius);
        _lowerTread = true;
        _shoe.Disabled = false;
    }

    private bool IsContinuousSlope(Vector3 tread, Vector3 normal, Vector3 direction)
    {
        if (normal.Y >= LevelNormalY) return false;
        var heel = _owner.GlobalPosition - direction * _capsuleRadius;
        float reach = _profile.StepHeight + _capsuleRadius;
        if (!SampleTread(heel, heel.Y + reach, heel.Y - reach, out var previous, out _)) return false;
        return Mathf.Abs((previous - tread).Dot(normal)) < TreadSeamTolerance;
    }

    private void UpdateSupport()
    {
        if (_shoe.Disabled) return;
        Vector3 reach = (_plant - _owner.GlobalPosition).Slide(Vector3.Up);
        if (reach.Dot(_approach) <= ShoeRadius || reach.Length() > _capsuleRadius + _profile.TreadDepth
            || Mathf.Abs(_owner.GlobalPosition.Y - _plant.Y) > ToeHeight)
        {
            ReleaseSupport();
            return;
        }
        // A planted toe supports the capsule until its rounded sole clears the riser.
        _shoe.Position = _owner.ToLocal(_plant) with { Y = ShoeRadius };
    }

    private bool FindRiser(Vector3 motion, Vector3 direction, out Vector3 edge)
    {
        _toe.CollisionMask = _owner.CollisionMask;
        _toe.TargetPosition = _owner.GlobalBasis.Inverse() * (motion + direction * ContactGap);
        _toe.ForceShapecastUpdate();
        float floorDot = Mathf.Cos(_owner.FloorMaxAngle);
        for (int i = 0; i < _toe.GetCollisionCount(); i++)
        {
            var normal = _toe.GetCollisionNormal(i);
            if (normal.Y >= floorDot || normal.Dot(direction) >= 0) continue;
            edge = _toe.GetCollisionPoint(i);
            return true;
        }
        edge = default;
        return false;
    }

    private bool FindTread(Vector3 edge, Vector3 direction, out float height)
    {
        Vector3 near = edge + direction * TreadEdgeInset;
        height = 0;
        float feet = _owner.GlobalPosition.Y;
        float top = feet + _profile.StepHeight + ContactGap;
        if (!SampleTread(near, top, feet, out Vector3 tread, out Vector3 normal)) return false;
        float rise = tread.Y - _owner.GlobalPosition.Y;
        if (rise < ContactGap || rise > _profile.StepHeight + ContactGap) return false;
        if (!SampleTread(near + direction * _profile.TreadDepth, top, feet, out Vector3 far, out _)) return false;
        if (Mathf.Abs((far - tread).Dot(normal)) > TreadSeamTolerance) return false;
        height = tread.Y;
        return true;
    }

    private bool SampleTread(Vector3 point, float top, float bottom, out Vector3 tread, out Vector3 normal)
    {
        _treadRay.CollisionMask = _owner.CollisionMask;
        _treadRay.From = point with { Y = top };
        _treadRay.To = point with { Y = bottom };
        var hit = _owner.GetWorld3D().DirectSpaceState.IntersectRay(_treadRay);
        tread = default;
        normal = default;
        if (hit.Count == 0) return false;
        normal = hit["normal"].AsVector3();
        tread = hit["position"].AsVector3();
        return normal.Y >= Mathf.Cos(_owner.FloorMaxAngle);
    }

    public void Dispose()
    {
        _floorHit.Dispose();
        _toe.Free();
        _shoe.Free();
        _treadRay.Dispose();
    }
}
