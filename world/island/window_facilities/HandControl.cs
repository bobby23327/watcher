using Godot;
using System;

public partial class HandControl : Node3D
{
    [Export(PropertyHint.Range, "0,170,1")] public float TravelDegrees { get; set; } = 70f;
    [Export(PropertyHint.Range, "-90,90,1")] public float StartDegrees { get; set; } = -35f;
    [Export] public KeeperGrip Grip { get; set; } = KeeperGrip.Cylinder;
    [Export] public float GripRadius { get; set; } = .023f;
    private Node3D _travel;
    private Marker3D _grip;
    private float _target, _position, _speed;
    private float _resistance, _phase;

    public override void _Ready()
    {
        _travel = GetNode<Node3D>("Travel");
        _grip = GetNode<Marker3D>("Travel/Grip");
        if (GripRadius <= 0 || !float.IsFinite(GripRadius)) throw new InvalidOperationException("Positive control radius required.");
        Present();
        SetPhysicsProcess(false);
    }

    internal void SetDemand(float amount)
    {
        if (!float.IsFinite(amount)) throw new ArgumentOutOfRangeException(nameof(amount));
        _target = Mathf.Clamp(amount, 0, 1);
        if (!Mathf.IsEqualApprox(_target, _position)) SetPhysicsProcess(true);
    }

    internal void PresentPosition(float amount, float tremorDegrees)
    {
        if (!float.IsFinite(amount) || amount is < 0f or > 1f) throw new ArgumentOutOfRangeException(nameof(amount));
        if (!float.IsFinite(tremorDegrees)) throw new ArgumentOutOfRangeException(nameof(tremorDegrees));
        _position = _target = amount;
        _speed = _resistance = 0f;
        SetPhysicsProcess(false);
        Present(tremorDegrees);
    }

    internal void LoadDetent(float resistance)
    {
        _resistance = Mathf.Clamp(resistance, 0, 1);
        if (_resistance > 0) SetPhysicsProcess(true);
    }

    internal void ReleaseDetent(bool forward)
    {
        _resistance = 0;
        _speed = forward ? 16 : -16;
        SetPhysicsProcess(true);
    }

    public override void _PhysicsProcess(double elapsed)
    {
        const float response = 24;
        float dt = (float)elapsed;
        _phase = Mathf.PosMod(_phase + dt * Mathf.Tau * 8f, Mathf.Tau);
        float error = _position - _target, velocity = _speed + response * error;
        float decay = Mathf.Exp(-response * dt);
        _position = _target + (error + velocity * dt) * decay;
        _speed = (_speed - response * velocity * dt) * decay;
        if (_resistance == 0 && Mathf.Abs(_target - _position) < .0005f && Mathf.Abs(_speed) < .002f)
        {
            _position = _target;
            _speed = 0;
            SetPhysicsProcess(false);
        }
        Present();
    }

    private void Present(float tremorDegrees = 0f)
    {
        float tremor = tremorDegrees + .85f * _resistance * Mathf.Sin(_phase);
        _travel.Rotation = Vector3.Back * Mathf.DegToRad(StartDegrees + TravelDegrees * _position + tremor);
    }

    internal KeeperHandContact Contact(KeeperHand hand, float pressure = 0)
    {
        var anchor = _grip.GetGlobalTransformInterpolated();
        float sign = hand == KeeperHand.Left ? -1 : 1;
        var outward = (anchor.Basis.X * sign + anchor.Basis.Y * .6f).Normalized();
        var curl = anchor.Basis.Z.Cross(outward).Normalized() * -sign;
        var palm = new Transform3D(KeeperArmSolver.SurfaceBasis(hand, outward, curl), anchor.Origin);
        return new KeeperHandContact(palm, Grip, GripRadius, pressure);
    }
}
