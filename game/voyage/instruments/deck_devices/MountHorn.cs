using Godot;

internal sealed class MountHorn
{
    private const float TripTravel = 0.78f;
    private const float RearmTravel = 0.25f;
    private const float PullSeconds = 0.16f;
    private const float ReturnSeconds = 0.25f;
    private const float ShiverSeconds = 0.52f;
    private readonly Node3D _support, _trumpet;
    private readonly HornCord _cord;
    private readonly GpuParticles3D _mist;
    private float _pull, _shiverAge = ShiverSeconds;
    private bool _held, _fired;

    internal Marker3D Mouth { get; }
    internal Marker3D Grip => _cord.Grip;

    internal MountHorn(Node3D horn, Node3D support)
    {
        _trumpet = horn.GetNode<Node3D>("Trumpet");
        _mist = _trumpet.GetNode<GpuParticles3D>("Mouth/Mist");
        Mouth = _trumpet.GetNode<Marker3D>("Mouth");
        _support = support;
        _cord = new(support);
    }

    internal void SetHeld(bool held) => _held = held;

    internal KeeperHandContact Contact(KeeperHand hand)
    {
        var pose = Grip.GetGlobalTransformInterpolated();
        var wrist = KeeperArmSolver.SurfaceBasis(hand, pose.Basis.Z, -pose.Basis.Y);
        return new(new(wrist, pose.Origin), KeeperGrip.Cylinder, _cord.GripRadius, 0);
    }

    internal bool Advance(float delta, Vector3 apparentGravity)
    {
        if (delta == 0) return false;
        _pull = Mathf.MoveToward(_pull, _held ? 1 : 0, delta / (_held ? PullSeconds : ReturnSeconds));
        if (!_held && _pull <= RearmTravel) _fired = false;
        var localGravity = _support.GlobalBasis.Transposed() * apparentGravity;
        _cord.Advance(delta, localGravity, _pull);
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

    private void PresentShiver(float delta)
    {
        if (_shiverAge >= ShiverSeconds) return;
        _shiverAge = Mathf.Min(ShiverSeconds, _shiverAge + delta);
        float remaining = 1 - _shiverAge / ShiverSeconds;
        _trumpet.Rotation = new(Mathf.Sin(_shiverAge * 25f * Mathf.Tau) * 0.024f * remaining, 0, 0);
    }
}
