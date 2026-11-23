using Godot;

internal sealed class LandCover
{
    private const int SamplesPerEdge = 5;
    private const int MaxObstructionsToSkip = 3;
    private const float FrustumMargin = 0.07f;
    private const float MaximumGroundDistance = 13.0f;
    private const float MinimumDryElevation = 1.0f;
    private const float MinimumLookDown = 0.56f;
    private const float PositionToleranceMeters = 0.08f;
    private const float DirectionTolerance = 0.99985f;
    private const int StaticRefreshTicks = 30;
    private static readonly StringName GroundGroup = "island_walkable";
    private readonly PhysicsRayQueryParameters3D _ray = new();
    private readonly Godot.Collections.Array<Rid> _obstructions = new();
    private Camera3D _testedCamera;
    private Transform3D _testedTransform;
    private Vector2 _testedSize;
    private float _testedFov;
    private int _ticksSinceCheck;
    private bool _covered;

    public bool CoversView(Camera3D observer) => _covered && SameView(observer);

    public void Check(Camera3D observer)
    {
        if (!GodotObject.IsInstanceValid(observer) || observer.GlobalBasis.Z.Y < MinimumLookDown)
        {
            _covered = false;
            _testedCamera = null;
            return;
        }
        if (++_ticksSinceCheck < StaticRefreshTicks && SameView(observer)) return;
        _ticksSinceCheck = 0;
        _testedCamera = observer;
        _testedTransform = observer.GetCameraTransform();
        _testedSize = observer.GetViewport().GetVisibleRect().Size;
        _testedFov = observer.Fov;
        _covered = observer.Projection == Camera3D.ProjectionType.Perspective && GroundFillsFrustum(observer);
    }

    private bool SameView(Camera3D observer)
    {
        if (observer != _testedCamera || !GodotObject.IsInstanceValid(observer)) return false;
        var pose = observer.GetCameraTransform();
        return pose.Origin.DistanceSquaredTo(_testedTransform.Origin) < PositionToleranceMeters * PositionToleranceMeters
            && pose.Basis.Z.Dot(_testedTransform.Basis.Z) > DirectionTolerance
            && pose.Basis.Y.Dot(_testedTransform.Basis.Y) > DirectionTolerance
            && observer.GetViewport().GetVisibleRect().Size == _testedSize && observer.Fov == _testedFov;
    }

    private bool GroundFillsFrustum(Camera3D observer)
    {
        var space = observer.GetWorld3D().DirectSpaceState;
        _ray.From = _testedTransform.Origin;
        for (int row = 0; row < SamplesPerEdge; row++)
            for (int col = 0; col < SamplesPerEdge; col++)
            {
                var uv = new Vector2(col, row) / (SamplesPerEdge - 1);
                uv = uv * (1.0f + 2.0f * FrustumMargin) - Vector2.One * FrustumMargin;
                var direction = observer.ProjectRayNormal(uv * _testedSize);
                if (direction.Y >= 0.0f || !HitsDryGround(space, direction)) return false;
            }
        return true;
    }

    private bool HitsDryGround(PhysicsDirectSpaceState3D space, Vector3 direction)
    {
        _ray.To = _ray.From + direction * MaximumGroundDistance;
        if (_obstructions.Count > 0)
        {
            _obstructions.Clear();
            _ray.Exclude = _obstructions;
        }
        for (int skip = 0; skip <= MaxObstructionsToSkip; skip++)
        {
            var hit = space.IntersectRay(_ray);
            if (hit.Count == 0 || hit["position"].AsVector3().Y <= MinimumDryElevation) return false;
            if (hit["collider"].AsGodotObject() is StaticBody3D body && body.IsInGroup(GroundGroup)) return true;
            // A porch fitting can stand between the camera and solid basalt underneath.
            _obstructions.Add(hit["rid"].AsRid());
            _ray.Exclude = _obstructions;
        }
        return false;
    }
}
