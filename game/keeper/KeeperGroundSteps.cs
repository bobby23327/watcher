using Godot;
using Move = PatrolPlayer.Movement;

internal sealed class KeeperGroundSteps(PatrolPlayer player, KeeperMotionRig rig)
{
    private const float MovingSpeed = .10f, GatherDistance = .16f, GatherTime = .24f;
    private const float LaunchTime = .225f, WalkStepTime = .30f, SlowStepTime = .39f, LastRetarget = .82f;
    private const float WeightTransfer = 2 * (KeeperWalkAnimation.StanceEnd - .5f);

    private enum Step { None, Stride, Gather }

    private readonly record struct Plant(Node3D Surface, Transform3D Local)
    {
        internal bool Exists => GodotObject.IsInstanceValid(Surface) && Surface.IsInsideTree();
        internal Transform3D World => (Surface.GlobalTransform * Local).Orthonormalized();
    }

    private readonly record struct Feet(KeeperFootPose Left, KeeperFootPose Right)
    {
        internal KeeperFootPose For(KeeperHand hand) => hand == KeeperHand.Left ? Left : Right;
    }

    private Plant _left, _right, _landing;
    private Feet _previous, _current;
    private KeeperHand _swing = KeeperHand.Left;
    private Step _step;
    private Vector3 _velocity, _lastRoot;
    private float _elapsed, _duration, _pace;
    private bool _walking, _launch;

    internal bool Active { get; private set; }
    internal bool Settled => Active && _step == Step.None && !_walking && _velocity.LengthSquared() < MovingSpeed * MovingSpeed;
    internal float WalkWeight => Mathf.SmoothStep(0, 1, _pace);
    internal float ClipTime => KeeperWalkAnimation.Duration *
        ((_swing == KeeperHand.Left ? .5f : 0) + .5f * Progress);

    private float Progress => _step != Step.None ? Mathf.Clamp(_elapsed / _duration, 0, 1) : 0;

    internal KeeperFootPose Foot(KeeperHand hand, float fraction) =>
        _previous.For(hand).Blend(_current.For(hand), fraction);

    internal void Sample(float dt, bool reset)
    {
        var root = player.GlobalPosition;
        bool eligible = !player.Piloting && player.CurrentMedium == SurveyWalker.Medium.Land && player.HasCurrentFloor
            && player.CurrentMovement is Move.Standing or Move.Walking;
        if (!eligible) { Active = false; return; }
        if (reset || !Active || !_left.Exists || !_right.Exists || root.DistanceSquaredTo(_lastRoot) > .25f)
        {
            Initialize(root);
            if (!Active) return;
        }
        _velocity = (player.GetRealVelocity() - player.GetPlatformVelocity()).Slide(Vector3.Up);
        _walking = player.CurrentMovement == Move.Walking;
        float aim = Mathf.Clamp(_velocity.Length() / player.WalkingSpeed, 0, 1);
        _pace = Mathf.MoveToward(_pace, aim, dt * (aim >= _pace ? 5f : 3.4f));
        _lastRoot = root;
        _previous = _current;
        Advance(dt);
        _current = new(Pose(KeeperHand.Left), Pose(KeeperHand.Right));
    }

    private void Initialize(Vector3 root)
    {
        Active = TryPlant(Neutral(KeeperHand.Left), out _left) && TryPlant(Neutral(KeeperHand.Right), out _right);
        _lastRoot = root;
        _pace = 0;
        _step = Step.None;
        _launch = true;
        _swing = KeeperHand.Left;
        if (Active) _previous = _current = new(Pose(KeeperHand.Left), Pose(KeeperHand.Right));
    }

    private void Advance(float dt)
    {
        if (_step != Step.None && !_landing.Exists) _step = Step.None;
        if (_step != Step.None)
        {
            _elapsed += dt;
            if (_step == Step.Stride && Progress < LastRetarget) AimForLanding();
            if (Progress < 1) return;
            if (_swing == KeeperHand.Left) _left = _landing;
            else _right = _landing;
            _swing = Other(_swing);
            if (_step == Step.Stride) _launch = false;
            _step = Step.None;
        }
        if (_walking && _velocity.LengthSquared() >= MovingSpeed * MovingSpeed) BeginStride();
        else if (!_walking && _velocity.LengthSquared() < MovingSpeed * MovingSpeed)
        {
            _launch = true;
            BeginGather();
        }
    }

    private void BeginStride()
    {
        float speed = _velocity.Length();
        _duration = _launch ? LaunchTime : Mathf.Lerp(SlowStepTime, WalkStepTime, Mathf.Clamp(speed / player.WalkingSpeed, 0, 1));
        _elapsed = 0;
        if (TryPlant(StrideLanding(), out _landing) || TryPlant(Neutral(_swing), out _landing))
            _step = Step.Stride;
    }

    private void AimForLanding()
    {
        if (TryPlant(StrideLanding(), out var landing)) _landing = landing;
    }

    private Vector3 StrideLanding()
    {
        var neutral = Neutral(_swing);
        float timeLeft = _duration - _elapsed;
        // Shorten the final swing toward the braking endpoint while the player still has inertia.
        if (!_walking) return neutral + _velocity * Mathf.Min(.065f, timeLeft);
        float advance = timeLeft + _duration * KeeperWalkAnimation.StanceEnd;
        return neutral + _velocity * advance - player.GlobalBasis.Z * (rig.StandPoint(_swing).Z * _pace);
    }

    private void BeginGather()
    {
        float left = Gap(KeeperHand.Left, _left);
        float right = Gap(KeeperHand.Right, _right);
        if (Mathf.Max(left, right) < GatherDistance * GatherDistance) return;
        _swing = left > right ? KeeperHand.Left : KeeperHand.Right;
        if (!TryPlant(Neutral(_swing), out _landing)) return;
        _duration = GatherTime;
        _elapsed = 0;
        _step = Step.Gather;
    }

    private float Gap(KeeperHand hand, Plant plant) =>
        (plant.World.Origin - Neutral(hand)).Slide(Vector3.Up).LengthSquared();

    private KeeperFootPose Pose(KeeperHand hand)
    {
        var planted = hand == KeeperHand.Left ? _left.World : _right.World;
        if (_step == Step.None) return new(planted, 0);
        bool swinging = hand == _swing;
        if (_step == Step.Gather) return swinging ? GatherPose(planted) : new(planted, 0);
        float phase = .5f * (Progress + (swinging ? 1 : 0));
        var authored = KeeperWalkAnimation.Foot(phase, hand == KeeperHand.Left ? -1 : 1);
        float pitch = authored.Pitch * _pace;
        if (!swinging || Progress <= WeightTransfer) return new(planted, pitch);
        float blend = (Progress - WeightTransfer) / (1 - WeightTransfer);
        return Travel(planted, blend, authored.Offset.Y * Mathf.Lerp(.45f, 1, _pace), pitch);
    }

    private KeeperFootPose GatherPose(Transform3D from)
    {
        float lift = Mathf.Sin(Mathf.Pi * Progress);
        return Travel(from, Progress, .047f * lift * lift, 0);
    }

    private KeeperFootPose Travel(Transform3D from, float progress, float lift, float pitch)
    {
        float distance = progress * progress * progress * (progress * (6 * progress - 15) + 10);
        var sole = from.InterpolateWith(_landing.World, distance);
        return new(sole.Translated(Vector3.Up * lift), pitch);
    }

    private Vector3 Neutral(KeeperHand hand) => player.GlobalTransform * rig.StandPoint(hand);

    private bool TryPlant(Vector3 sole, out Plant result)
    {
        result = default;
        if (!FootContacts.TryPlant(player, sole, out var ground) || ground.Collider is not Node3D surface) return false;
        var forward = (-player.GlobalBasis.Z).Slide(ground.Normal).Normalized();
        var world = new Transform3D(Basis.LookingAt(forward, ground.Normal), ground.Position);
        result = new(surface, surface.GlobalTransform.AffineInverse() * world);
        return true;
    }

    private static KeeperHand Other(KeeperHand hand) => hand == KeeperHand.Left ? KeeperHand.Right : KeeperHand.Left;
}
