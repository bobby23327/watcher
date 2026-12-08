using Godot;

// Physics owns the queries. A bracing contact is stored on the struck object so a
// rolling rail can move between queries without the glove sliding off the rail.
internal sealed class KeeperHandSurroundings
{
    private const float BraceReach = .54f, BraceProbePeriod = .075f;
    private const float GloveRadius = .076f;
    private readonly CapsuleShape3D _envelope = new() { Radius = GloveRadius, Height = 2 * GloveRadius };
    private readonly ShapeCast3D _forward;
    private readonly RayCast3D _side;
    private readonly KeeperHand _hand;
    private readonly float _sign;
    private Node3D _surface;
    private Vector3 _point, _normal;
    private float _nextProbe;
    private bool _lowerRay;
    private ReachProbe? _reachProbe;
    private (PhysicsStep Step, Vector3 Shoulder)? _braceSample;
    private float _reachObstruction;
    internal float Obstruction { get; private set; }

    internal readonly record struct PhysicsStep(ulong Frame, Transform3D Body, uint Placement);
    private readonly record struct ReachProbe(PhysicsStep Step, Vector3 Position, Vector3 Travel, float Height);

    internal KeeperHandSurroundings(KeeperBody body, PatrolPlayer player, KeeperHand hand)
    {
        _hand = hand;
        _sign = hand == KeeperHand.Left ? -1 : 1;
        _forward = new ShapeCast3D { Name = hand + "ReachClearance", Enabled = false, MaxResults = 1,
            CollisionMask = player.CollisionMask, Shape = _envelope };
        _side = new RayCast3D { Name = hand + "RailProbe", Enabled = false, CollisionMask = player.CollisionMask };
        body.AddChild(_forward);
        body.AddChild(_side);
        _forward.AddException(player);
        _side.AddException(player);
    }

    internal void Sample(PhysicsStep step, float dt, float eyeHeight, bool onFoot, bool mayBrace, Vector3 reach, HeldItemRigProfile tool)
    {
        var shoulder = new Vector3(.19f * _sign, eyeHeight - .19f, .09f);
        Obstruction = onFoot ? SampleReach(step, shoulder, reach, tool) : 0;
        if (!onFoot || !mayBrace)
        {
            _surface = null;
            _nextProbe = 0;
            _braceSample = null;
            return;
        }
        var sample = (step, shoulder);
        if (_braceSample == sample) return;
        _braceSample = sample;
        _nextProbe -= dt;
        if (_nextProbe > 0) return;
        _nextProbe = BraceProbePeriod;
        ProbeRail(shoulder);
    }

    private float SampleReach(PhysicsStep step, Vector3 shoulder, Vector3 reach, HeldItemRigProfile tool)
    {
        float top = Mathf.Max(GloveRadius, tool?.AboveGrip ?? 0);
        float bottom = Mathf.Max(GloveRadius, tool?.BelowGrip ?? 0);
        var probe = new ReachProbe(step, shoulder + Vector3.Up * ((top - bottom) * .5f),
            (reach - shoulder).LimitLength(.65f), top + bottom);
        if (_reachProbe == probe) return _reachObstruction;
        if (_reachProbe?.Height != probe.Height && !Mathf.IsEqualApprox(_envelope.Height, probe.Height))
            _envelope.Height = probe.Height;
        if (_reachProbe?.Position != probe.Position) _forward.Position = probe.Position;
        if (_reachProbe?.Travel != probe.Travel) _forward.TargetPosition = probe.Travel;
        _forward.ForceShapecastUpdate();
        _reachProbe = probe;
        return _reachObstruction = _forward.IsColliding()
            ? 1 - Mathf.SmoothStep(.24f, 1, _forward.GetClosestCollisionSafeFraction()) : 0;
    }

    private void ProbeRail(Vector3 shoulder)
    {
        _side.Position = shoulder + new Vector3(0, _lowerRay ? -.27f : -.09f, -.07f);
        _side.TargetPosition = new(_sign * BraceReach, -.09f, -.10f);
        _side.ForceRaycastUpdate();
        if (!_side.IsColliding() || _side.GetCollider() is not Node3D surface)
        {
            _lowerRay = !_lowerRay;
            _surface = null;
            return;
        }
        _surface = surface;
        _point = surface.ToLocal(_side.GetCollisionPoint());
        _normal = (surface.GlobalBasis.Transposed() * _side.GetCollisionNormal()).Normalized();
    }

    internal bool TryBrace(out Transform3D palm)
    {
        palm = Transform3D.Identity;
        if (!GodotObject.IsInstanceValid(_surface) || !_surface.IsInsideTree() || _surface.IsQueuedForDeletion()) return false;
        var surface = _surface.GetGlobalTransformInterpolated();
        var normal = (surface.Basis.Inverse().Transposed() * _normal).Normalized();
        var up = Mathf.Abs(normal.Dot(Vector3.Up)) < .9f ? Vector3.Up : -_side.GlobalBasis.Z;
        palm = new(KeeperArmSolver.SurfaceBasis(_hand, normal, up), surface * _point + normal * .018f);
        return true;
    }
}
