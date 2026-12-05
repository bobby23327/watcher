using Godot;
using System;

public partial class BoatDeckDevices : Node3D
{
    private const float RadiansPerDegree = Mathf.Pi / 180f;
    internal const float MaxYaw = 60f * RadiansPerDegree;
    internal const float MinPitch = -15f * RadiansPerDegree;
    internal const float MaxPitch = 10f * RadiansPerDegree;
    internal const float Backlash = 1.5f * RadiansPerDegree;
    private const float AimGripRadius = 0.021f;
    private const float LensLitEnergy = 2.4f;
    private const float LensEnergyEpsilon = 0.005f;

    private SpotLight3D _searchlight;
    private OmniLight3D _bowFill;
    private Basis _center;
    private SearchlightGear _yaw, _pitch;
    private Node3D _aimPivot, _lampHead;
    private StandardMaterial3D _lens;
    private float _publishedLensEnergy = -1f;
    private MountHorn _horn;

    internal event Action<Vector3> HornSounded;
    internal Marker3D BowPerch { get; private set; }
    internal Marker3D AimGrip { get; private set; }
    internal Marker3D HornGrip => _horn.Grip;
    internal OmniLight3D BowFill => _bowFill;
    internal bool Powered => _searchlight.Visible;
    internal Vector2 Aim => new(_yaw.Angle, _pitch.Angle);

    public override void _Ready()
    {
        _aimPivot = GetNode<Node3D>("AimPivot");
        AimGrip = _aimPivot.GetNode<Marker3D>("Grip");
        _lampHead = GetNode<Node3D>("Lamp/Head");
        _lens = (StandardMaterial3D)_lampHead.GetNode<MeshInstance3D>("Lens").MaterialOverride;
        BowPerch = GetNode<Marker3D>("BowPerch");
        _horn = new(GetNode<Node3D>("Horn"), GetNode<Node3D>("HornPull"));
    }

    internal void Bind(SpotLight3D searchlight, OmniLight3D bowFill)
    {
        ArgumentNullException.ThrowIfNull(searchlight);
        ArgumentNullException.ThrowIfNull(bowFill);
        if (!IsNodeReady() || _searchlight != null || searchlight.GetParent() != GetParent() || bowFill.GetParent() != GetParent())
            throw new InvalidOperationException("Bind the deck controls to separate lights on the same deck after assembly.");
        _searchlight = searchlight;
        _bowFill = bowFill;
        _center = searchlight.Basis;
        SetPowered(searchlight.Visible);
        PresentAim();
    }

    internal void SetPowered(bool powered)
    {
        _searchlight.Visible = powered;
        _bowFill.Visible = powered;
        // Keep EmissionEnabled constant to avoid StandardMaterial3D / ModelPaint shader variant switching on toggle.
        SetLensWarmth(powered ? 1f : 0f);
    }

    internal void SetLensWarmth(float warmth)
    {
        float energy = LensLitEnergy * Mathf.Clamp(warmth, 0f, 1.1f);
        if (Mathf.Abs(energy - _publishedLensEnergy) < LensEnergyEpsilon && (energy > 0f || _publishedLensEnergy == 0f))
            return;
        _publishedLensEnergy = energy;
        _lens.EmissionEnergyMultiplier = energy;
    }

    internal void AimBy(Vector2 radians)
    {
        if (!radians.IsFinite()) throw new ArgumentOutOfRangeException(nameof(radians));
        _yaw.Turn(radians.X, -MaxYaw, MaxYaw);
        _pitch.Turn(radians.Y, MinPitch, MaxPitch);
        PresentAim();
    }

    internal void RestoreAim(Vector2 radians)
    {
        if (!radians.IsFinite()) throw new ArgumentOutOfRangeException(nameof(radians));
        _yaw = new(Mathf.Clamp(radians.X, -MaxYaw, MaxYaw));
        _pitch = new(Mathf.Clamp(radians.Y, MinPitch, MaxPitch));
        PresentAim();
        _searchlight.ResetPhysicsInterpolation();
        _lampHead.ResetPhysicsInterpolation();
        _aimPivot.ResetPhysicsInterpolation();
    }

    private void PresentAim()
    {
        var yaw = new Basis(Vector3.Up, _yaw.Angle);
        var pitch = new Basis(Vector3.Right, _pitch.Angle);
        _searchlight.Basis = yaw * _center * pitch;
        _lampHead.Transform = Transform.AffineInverse() * _searchlight.Transform;
        _aimPivot.Basis = new Basis(Vector3.Up, _yaw.HandleAngle) * new Basis(Vector3.Right, _pitch.HandleAngle);
    }

    internal KeeperHandContact AimContact(KeeperHand hand)
    {
        var pose = AimGrip.GetGlobalTransformInterpolated();
        var wrist = KeeperArmSolver.SurfaceBasis(hand, pose.Basis.Y, -pose.Basis.Z);
        return new(new(wrist, pose.Origin), KeeperGrip.Cylinder, AimGripRadius, 0);
    }

    internal KeeperHandContact HornContact(KeeperHand hand) => _horn.Contact(hand);
    internal void SetHornHeld(bool held) => _horn.SetHeld(held);

    internal void Advance(float delta, Vector3 apparentGravity)
    {
        if (!float.IsFinite(delta) || delta < 0 || !apparentGravity.IsFinite())
            throw new ArgumentOutOfRangeException(nameof(delta));
        if (_horn.Advance(delta, apparentGravity)) HornSounded?.Invoke(_horn.Mouth.GlobalPosition);
    }
}
