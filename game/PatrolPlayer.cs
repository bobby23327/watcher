using Godot;
using System;

[GlobalClass]
public partial class PatrolPlayer : SurveyWalker
{
    public static readonly float PitchLimit = Mathf.DegToRad(85.0f);
    public const float StairResponse = 18.0f;
    public const float MaxEyeLag = 0.14f;
    [Export(PropertyHint.Range, "0.02,0.4,0.01,degrees")]
    public float DegreesPerMousePixel { get; set; } = 0.105f;
    public Camera3D Lens { get; private set; }
    private Footsteps _footsteps;
    private PatrolStorm _storm;
    private float _pitch = 0.0f;
    private Vector3 _lastEye = Vector3.Zero;
    private Vector3 _currentEye = Vector3.Zero;
    private float _eyeToHead;

    public override void _Ready()
    {
        Lens = GetNode<Camera3D>("Lens");
        _footsteps = GetNode<Footsteps>("Footsteps");
        var collider = GetNode<CollisionShape3D>("Shape");
        var capsule = collider.Shape as CapsuleShape3D
            ?? throw new InvalidOperationException("Patrol eye clearance requires a capsule.");
        _eyeToHead = collider.Position.Y + capsule.Height * 0.5f - EyeHeight;
    }

    internal void BindStorm(PatrolStorm storm, WatchStation station)
    {
        _storm = storm;
        storm.Bind(this, station);
    }

    protected override Vector3 WalkTarget(Vector3 intended) => _storm?.WalkVelocity(intended) ?? intended;

    public void SpawnAt(Marker3D marker)
    {
        _storm?.Reset();
        var forward = -marker.GlobalBasis.Z;
        var horizontal = new Vector2(forward.X, forward.Z);
        if (horizontal.IsZeroApprox())
            throw new InvalidOperationException("PlayerStart must have a horizontal facing direction.");
        GlobalRotation = new Vector3(0.0f, Mathf.Atan2(-forward.X, -forward.Z), 0.0f);
        _pitch = Mathf.Clamp(Mathf.Atan2(forward.Y, horizontal.Length()), -PitchLimit, PitchLimit);
        PlaceEye(marker.GlobalPosition + Vector3.Up * EyeHeight);
        _currentEye = EyePosition();
        _lastEye = _currentEye;
        Lens.GlobalPosition = _currentEye;
        AimLens();
    }

    public void SetControlled(bool active)
    {
        _storm?.SetControlled(active);
        AimLens();
        Lens.GlobalPosition = _currentEye;
        SetPhysicsProcess(active);
        SetProcess(active);
        SetProcessUnhandledInput(active);
        SetBridgeRider(active);
        if (active)
            Lens.MakeCurrent();
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (@event is InputEventMouseMotion && Input.MouseMode == Input.MouseModeEnum.Captured)
        {
            Vector2 motion = ((InputEventMouseMotion)@event).ScreenRelative * Mathf.DegToRad(DegreesPerMousePixel);
            RotateY(-motion.X);
            _pitch = Mathf.Clamp(_pitch - motion.Y, -PitchLimit, PitchLimit);
            if (_storm == null) AimLens();
        }
    }

    private void AimLens()
    {
        Lens.GlobalRotation = new Vector3(_pitch, GlobalRotation.Y, 0.0f);
    }

    public override void _PhysicsProcess(double deltaSeconds)
    {
        float delta = (float)deltaSeconds;
        _storm?.SamplePhysics(delta);
        var axis = Input.GetVector("survey_left", "survey_right", "survey_forward", "survey_back");
        var direction = GlobalBasis * new Vector3(axis.X, 0.0f, axis.Y);
        var fast = Input.IsActionPressed("survey_fast");
        var jump = Input.IsActionJustPressed("survey_rise");
        var lift = Input.GetAxis("survey_descend", "survey_rise");
        AdvanceMotion(direction, fast, jump, lift, delta);
        var travel = axis.IsZeroApprox() ? 0.0f : TravelOnFloor(delta);
        _footsteps.Advance(this, travel, WaterDepth, CurrentMedium != Medium.Land);
        SampleEye(delta);
    }

    private float TravelOnFloor(float delta)
    {
        var displacement = GetPositionDelta() - GetPlatformVelocity() * delta;
        return new Vector2(displacement.X, displacement.Z).Length();
    }

    private void SampleEye(float delta)
    {
        _lastEye = _currentEye;
        _currentEye = EyePosition();
        if (CurrentMedium == Medium.Land && IsOnFloor())
        {
            var lag = (_lastEye.Y - _currentEye.Y) * Mathf.Exp(-StairResponse * delta);
            // On a descending step the near plane must also fit under the physical capsule dome.
            var headroom = Mathf.Clamp(_eyeToHead - OrbitClearance.LensRadius(Lens), 0f, MaxEyeLag);
            _currentEye = _currentEye with { Y = _currentEye.Y + Mathf.Clamp(lag, -MaxEyeLag, headroom) };
        }
    }

    public override void _Process(double delta)
    {
        // Render between physics poses so a high-refresh display sees continuous travel.
        var eye = _lastEye.Lerp(_currentEye, (float)Engine.GetPhysicsInterpolationFraction());
        if (_storm == null) Lens.GlobalPosition = eye;
        else _storm.Present((float)delta, eye, new Vector3(_pitch, GlobalRotation.Y, 0));
    }
}
