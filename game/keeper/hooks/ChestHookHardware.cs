using Godot;

// Spring gate and webbing tab of one chest hook. Released, the gate snaps shut and bounces a little off the nose;
// the tab sways slightly with chest acceleration. Hung items read Acceleration to drive their own swing.
public partial class ChestHookHardware : Node3D
{
    private const float GateOpenAngle = .65f, GateHz = 4.2f, GateClosingDamping = .32f, GateOpeningDamping = 1f;
    // Share of closing speed the gate keeps when it strikes the nose; the rest is lost in the latch.
    private const float GateNoseRestitution = .22f, GateRestAngle = 1e-4f, GateRestSpeed = 1e-3f;
    private const float WebbingHz = 1.8f, WebbingDamping = .45f, WebbingRadPerAcceleration = .010f, WebbingLimit = .06f;
    // The controller changes velocity in steps no torso produces; capping and smoothing keeps hung gear from slamming its stop.
    private const float AccelerationResponse = 6f, AccelerationLimit = 3.5f, MaxStep = 1f / 30f;
    private Node3D _gate, _webbing;
    private Transform3D _webbingRest;
    private float _gateAngle, _gateVelocity, _sway, _swayVelocity;
    private Vector3 _lastPosition, _lastVelocity;
    private bool _sampled, _open;

    internal float GateAngle => _gateAngle;
    internal float WebbingSway => _sway;
    internal Vector3 Acceleration { get; private set; }

    public override void _Ready()
    {
        _gate = GetNode<Node3D>("Hardware/Hinge");
        _webbing = GetNode<Node3D>("Hardware/Webbing");
        _webbingRest = _webbing.Transform;
    }

    internal void HoldOpen(bool open) => _open = open;

    public override void _Process(double elapsed)
    {
        float delta = Mathf.Min((float)elapsed, MaxStep);
        if (delta <= 0) return;
        SampleAcceleration(delta);
        StepGate(delta);
        StepWebbing(delta);
    }

    private void SampleAcceleration(float delta)
    {
        var position = GetGlobalTransformInterpolated().Origin;
        var velocity = _sampled ? (position - _lastPosition) / delta : Vector3.Zero;
        var raw = _sampled ? ((velocity - _lastVelocity) / delta).LimitLength(AccelerationLimit) : Vector3.Zero;
        Acceleration = Acceleration.Lerp(raw, 1 - Mathf.Exp(-AccelerationResponse * delta));
        (_lastPosition, _lastVelocity, _sampled) = (position, velocity, true);
    }

    private void StepGate(float delta)
    {
        float target = _open ? GateOpenAngle : 0;
        float damping = _open ? GateOpeningDamping : GateClosingDamping;
        _gateVelocity += Spring(target - _gateAngle, _gateVelocity, GateHz, damping) * delta;
        _gateAngle += _gateVelocity * delta;
        if (_gateAngle < 0)
        {
            _gateAngle = 0;
            _gateVelocity = -_gateVelocity * GateNoseRestitution;
        }
        if (!_open && _gateAngle < GateRestAngle && Mathf.Abs(_gateVelocity) < GateRestSpeed) _gateAngle = _gateVelocity = 0;
        _gate.Rotation = new(0, 0, _gateAngle);
    }

    private void StepWebbing(float delta)
    {
        float drive = -(GlobalBasis.Inverse() * Acceleration).Z * WebbingRadPerAcceleration;
        _swayVelocity += Spring(drive - _sway, _swayVelocity, WebbingHz, WebbingDamping) * delta;
        _sway = Mathf.Clamp(_sway + _swayVelocity * delta, -WebbingLimit, WebbingLimit);
        _webbing.Transform = _webbingRest.RotatedLocal(Vector3.Right, _sway);
    }

    private static float Spring(float offset, float velocity, float hz, float damping)
    {
        float omega = Mathf.Tau * hz;
        return omega * omega * offset - 2 * damping * omega * velocity;
    }
}
