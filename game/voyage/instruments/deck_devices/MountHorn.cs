using Godot;

internal sealed class MountHorn
{
    private const float RestLength = 0.46f;
    private const float PullLength = 0.17f;
    private const float TripTravel = 0.78f;
    private const float RearmTravel = 0.25f;
    private const float PullSeconds = 0.16f;
    private const float ReturnSeconds = 0.25f;
    private const float ShiverSeconds = 0.52f;
    private const float WeightDamping = 3.2f;
    private const float MaxSwing = 0.58f;
    private const float GripRadius = 0.022f;

    private readonly Node3D _support, _hanging, _trumpet;
    private readonly MeshInstance3D _cord;
    private readonly GpuParticles3D _mist;
    private Vector2 _swing, _velocity;
    private float _pull, _shiverAge = ShiverSeconds;
    private bool _held, _fired;

    internal Marker3D Mouth { get; }
    internal Marker3D Grip { get; }

    internal MountHorn(Node3D horn, Node3D support)
    {
        _trumpet = horn.GetNode<Node3D>("Trumpet");
        _mist = _trumpet.GetNode<GpuParticles3D>("Mouth/Mist");
        Mouth = _trumpet.GetNode<Marker3D>("Mouth");
        _support = support;
        _hanging = support.GetNode<Node3D>("Hanging");
        _cord = _hanging.GetNode<MeshInstance3D>("Cord");
        Grip = _hanging.GetNode<Marker3D>("Grip");
        PresentRope();
    }

    internal void SetHeld(bool held) => _held = held;

    internal KeeperHandContact Contact(KeeperHand hand)
    {
        var pose = Grip.GetGlobalTransformInterpolated();
        var wrist = KeeperArmSolver.SurfaceBasis(hand, pose.Basis.Z, -pose.Basis.Y);
        return new(new(wrist, pose.Origin), KeeperGrip.Cylinder, GripRadius, 0);
    }

    internal bool Advance(float delta, Vector3 apparentGravity)
    {
        if (delta == 0) return false;
        _pull = Mathf.MoveToward(_pull, _held ? 1 : 0, delta / (_held ? PullSeconds : ReturnSeconds));
        if (!_held && _pull <= RearmTravel) _fired = false;
        var localGravity = _support.GlobalBasis.Transposed() * apparentGravity;
        StepWeight(delta, localGravity);
        PresentRope();
        bool blast = _held && !_fired && _pull >= TripTravel;
        if (blast) Fire();
        PresentShiver(delta);
        return blast;
    }

    private void Fire()
    {
        _fired = true;
        _shiverAge = 0;
        _mist.Restart();
        _mist.Emitting = true;
    }

    private void StepWeight(float delta, Vector3 gravity)
    {
        var acceleration = new Vector2(gravity.X, gravity.Z) / RestLength;
        float tension = Mathf.Max(0, -gravity.Y) / RestLength;
        // The moving eye sees gravity and hull acceleration together. The hand adds tension when it pulls.
        tension += 60f * _pull;
        int steps = Mathf.CeilToInt(delta * 120f);
        float step = delta / steps;
        for (int i = 0; i < steps; i++)
        {
            _velocity += (acceleration - _swing * tension - _velocity * WeightDamping) * step;
            _swing += _velocity * step;
            if (_swing.LengthSquared() <= MaxSwing * MaxSwing) continue;
            var outward = _swing.Normalized();
            _swing = outward * MaxSwing;
            _velocity -= outward * Mathf.Max(0, _velocity.Dot(outward));
        }
    }

    private void PresentRope()
    {
        float length = RestLength + _pull * PullLength;
        var down = new Vector3(_swing.X, -1f, _swing.Y).Normalized();
        _hanging.Quaternion = new Quaternion(Vector3.Down, down);
        _cord.Position = Vector3.Down * (length * 0.5f);
        _cord.Scale = new(1, length, 1);
        Grip.Position = Vector3.Down * length;
    }

    private void PresentShiver(float delta)
    {
        if (_shiverAge >= ShiverSeconds) return;
        _shiverAge = Mathf.Min(ShiverSeconds, _shiverAge + delta);
        float remaining = 1 - _shiverAge / ShiverSeconds;
        _trumpet.Rotation = new(Mathf.Sin(_shiverAge * 25f * Mathf.Tau) * 0.024f * remaining, 0, 0);
    }
}
