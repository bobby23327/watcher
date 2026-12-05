using Godot;
using System;
using System.Collections.Generic;
using Watcher.Domain.Locomotion;

[GlobalClass]
public partial class SurveyWalker : CharacterBody3D, IWeightBearingActor
{
    public enum Medium
    {
        Land = (int)WaterMedium.Land,
        Surface = (int)WaterMedium.Surface,
        Diving = (int)WaterMedium.Diving,
    }

    public const float EyeHeight = 1.58f;
    public const float GroundAcceleration = 12.0f;
    public const float Braking = 22.0f;
    public const float AirAcceleration = 4.5f;
    public const float JumpSpeed = 3.65f;
    public const float CoyoteSeconds = 0.09f;
    public const float JumpBufferSeconds = 0.11f;
    public const float SwimSpeed = 2.15f;
    public const float FastSwimSpeed = 3.8f;
    public const float DiveSpeed = 2.0f;
    public const float WaterDragPerSecond = 4.1f;
    public const float WaterlineAtChest = WaterMovement.ChestDepth;
    public const float WadingDepth = WaterMovement.WadingDepth;
    public const float FloatResponse = 3.8f;
    public const float MaxFloatSpeed = 3.5f;
    [Export(PropertyHint.Range, "0.1,8.0,0.05,suffix:m/s")]
    public float WalkingSpeed { get; set; } = 3.4f;
    [Export(PropertyHint.Range, "0.1,12.0,0.05,suffix:m/s")]
    public float FastWalkingSpeed { get; set; } = 6.0f;
    public Medium CurrentMedium => (Medium)_water.Medium;
    public float WaterDepth => _water.Depth;
    public event Action<Footfall> Planted;
    internal event Action<float> Landed;
    internal RigidBody3D SupportingBody { get; private set; }
    internal bool HasCurrentFloor => !_placed && IsOnFloor();
    internal event Action<AudibleStride> StrideTaken;
    private readonly WaterMovement _water = new();
    private readonly Gait _gait = new();
    private Func<Vector2, float> _surfaceHeight;
    private Func<Vector3, Vector3> _waterCurrent;
    private float _jumpBuffer = 0.0f;
    private float _groundGrace = 0.0f;
    private bool _placed = false;
    private PhysicsRayQueryParameters3D _footRay;
    private readonly List<PlayerContact.Pending> _moveContacts = new();
    protected float StepPhase => _gait.Phase;
    protected virtual float CurrentEyeHeight => EyeHeight;

    public void ConfigureWater(Func<Vector2, float> sampleHeight)
    {
        ArgumentNullException.ThrowIfNull(sampleHeight);
        _surfaceHeight = sampleHeight;
    }

    internal void ConfigureWaterCurrent(Func<Vector3, Vector3> sampleCurrent) => _waterCurrent = sampleCurrent;

    public bool BearsWeight { get; private set; }
    private IFloorLoadReceiver _support;

    internal void SetLoadBearing(bool active)
    {
        BearsWeight = active;
        if (!active) ChangeSupport(null);
    }

    protected bool TryAcquirePlatformFloor(RigidBody3D platform)
    {
        ApplyFloorSnap();
        if (!FootContacts.TryFloor(this, out var contact) || contact.Collider != platform) return false;
        _placed = false;
        UpdateSupport(contact);
        return true;
    }

    private void UpdateSupport(FootContact? supported)
    {
        SupportingBody = supported?.Collider as RigidBody3D;
        IFloorLoadReceiver support = null;
        if (BearsWeight && supported is { } floor)
        {
            var candidate = floor.Shape as IFloorLoadReceiver ?? floor.Collider as IFloorLoadReceiver;
            if (candidate?.AcceptsWeight(floor.Shape) == true) support = candidate;
        }
        ChangeSupport(support);
    }

    private void ChangeSupport(IFloorLoadReceiver support)
    {
        if (ReferenceEquals(_support, support)) return;
        if (_support is GodotObject previous && IsInstanceValid(previous)) _support.RemoveRider(this);
        _support = support;
        _support?.AddRider(this);
    }

    public override void _ExitTree()
    {
        ChangeSupport(null);
        _surfaceHeight = null;
        _waterCurrent = null;
        _footRay?.Dispose();
        _footRay = null;
    }

    internal Godot.Collections.Dictionary TraceFootRay(Vector3 from, Vector3 to)
    {
        _footRay ??= CreateFootRay();
        _footRay.From = from;
        _footRay.To = to;
        _footRay.CollisionMask = CollisionMask;
        return GetWorld3D().DirectSpaceState.IntersectRay(_footRay);
    }

    private PhysicsRayQueryParameters3D CreateFootRay()
    {
        var excluded = new Godot.Collections.Array<Rid> { GetRid() };
        using var storage = (Godot.Collections.Array)excluded;
        return new PhysicsRayQueryParameters3D { Exclude = excluded };
    }

    public virtual void PlaceEye(Vector3 eye)
    {
        SupportingBody = null;
        ChangeSupport(null);
        GlobalPosition = eye - Vector3.Up * CurrentEyeHeight;
        Velocity = Vector3.Zero;
        _jumpBuffer = 0.0f;
        _groundGrace = 0.0f;
        _placed = true;
        _water.Place(SampleDepth(), CurrentEyeHeight);
    }

    public Vector3 EyePosition()
    {
        return GlobalPosition + Vector3.Up * CurrentEyeHeight;
    }

    public static LocomotionInput ReadInput(Basis heading)
    {
        var axes = Input.GetVector("survey_left", "survey_right", "survey_forward", "survey_back");
        var direction = heading * new Vector3(axes.X, 0, axes.Y);
        return new(new(direction.X, direction.Z), Input.IsActionPressed("survey_fast"),
            Input.IsActionJustPressed("survey_rise"), Input.GetAxis("survey_descend", "survey_rise"));
    }

    public void Step(Vector3 direction, bool fast, float delta) =>
        AdvanceMotion(direction.Normalized(), fast, false, 0, delta);

    public void AdvanceMotion(Vector3 direction, bool fast, bool jump, float lift, float delta) =>
        AdvanceMotion(new LocomotionInput(new(direction.X, direction.Z), fast, jump, lift), delta);

    public virtual void AdvanceMotion(LocomotionInput input, float delta)
    {
        if (!float.IsFinite(delta) || delta <= 0) throw new ArgumentOutOfRangeException(nameof(delta));
        var horizontal = new Vector3(input.Horizontal.X, 0, input.Horizontal.Y);
        bool grounded = HasCurrentFloor;
        float depth = SampleDepth();
        Vector3 current = depth > 0f && _waterCurrent != null ? _waterCurrent(GlobalPosition) : Vector3.Zero;
        LocomotionInput observedInput = current.Y < -0.35f && depth > WaterlineAtChest
            ? new LocomotionInput(input.Horizontal, input.Fast, input.Jump, -1f) : input;
        _water.Observe(depth, observedInput, grounded);
        if (CurrentMedium == Medium.Land)
        {
            Walk(horizontal, input.Fast, input.Jump, grounded, delta);
        }
        else
        {
            _groundGrace = 0.0f;
            _jumpBuffer = 0.0f;
            Swim(horizontal, input.Fast, input.Lift, WaterDepth, grounded, current, delta);
        }
        _placed = false;
        AdvanceGait(!horizontal.IsZeroApprox(), input.Fast, delta);
    }

    private void AdvanceGait(bool walking, bool sprinting, float delta)
    {
        var displacement = GetPositionDelta() - GetPlatformVelocity() * delta;
        float travel = walking ? new Vector2(displacement.X, displacement.Z).Length() : 0;
        bool grounded = CurrentMedium == Medium.Land && IsOnFloor();
        if (!_gait.TryAdvance(grounded, travel, Velocity.Slide(UpDirection).Length(), out var step, sprinting)) return;
        if (FootContacts.TrySample(this, step.Left, out var contact, out var sound))
        {
            var foot = new Footfall(contact.Collider, contact.Position, -GlobalBasis.Z, step.Left, step.Pace);
            var receiver = contact.Shape as IFootfallReceiver ?? contact.Collider as IFootfallReceiver;
            if (BearsWeight) receiver?.OnFootfall(foot);
            Planted?.Invoke(foot);
        }
        StrideTaken?.Invoke(new(step, sound, WaterDepth));
    }

    private float SampleDepth()
    {
        if (_surfaceHeight == null)
            return 0.0f;
        float height = _surfaceHeight(new Vector2(GlobalPosition.X, GlobalPosition.Z));
        return height - GlobalPosition.Y;
    }

    private void Walk(Vector3 horizontal, bool fast, bool jump, bool grounded, float delta)
    {
        var speed = fast ? FastWalkingSpeed : WalkingSpeed;
        var planar = GroundVelocity(Velocity.Slide(UpDirection), horizontal * speed, grounded, delta);
        Velocity = planar + UpDirection * VerticalSpeed(jump, grounded, delta);
        if (grounded && Velocity.Y <= 0) PrepareGroundTravel(planar * delta);
        MoveWithContacts(grounded);
    }

    protected virtual Vector3 GroundVelocity(Vector3 current, Vector3 target, bool grounded, float delta)
    {
        float acceleration = grounded ? GroundAcceleration : AirAcceleration;
        if (grounded && target.IsZeroApprox()) acceleration = Braking;
        return current.MoveToward(target, acceleration * delta);
    }

    protected virtual void PrepareGroundTravel(Vector3 displacement) { }

    private float VerticalSpeed(bool jump, bool grounded, float delta)
    {
        _jumpBuffer = jump ? JumpBufferSeconds : Mathf.Max(0.0f, _jumpBuffer - delta);
        _groundGrace = grounded ? CoyoteSeconds : Mathf.Max(0.0f, _groundGrace - delta);
        if (_jumpBuffer > 0.0f && _groundGrace > 0.0f)
        {
            _jumpBuffer = 0.0f;
            _groundGrace = 0.0f;
            return JumpSpeed;
        }
        return Velocity.Y + GetGravity().Y * delta;
    }

    protected void ReleaseFloorForClimb()
    {
        SupportingBody = null;
        ChangeSupport(null);
        _jumpBuffer = 0;
        _groundGrace = 0;
        _placed = true;
        _gait.TryAdvance(false, 0, 0, out _);
    }

    protected void ObserveClimbWater() => _water.Observe(SampleDepth(), LocomotionInput.Neutral, hasFloor: false);

    private void Swim(Vector3 direction, bool fast, float verticalInput, float depth, bool grounded, Vector3 current, float delta)
    {
        var speed = fast ? FastSwimSpeed : SwimSpeed;
        var target = direction * speed + new Vector3(current.X, 0f, current.Z);
        if (CurrentMedium == Medium.Diving)
        {
            target.Y = verticalInput * DiveSpeed * (speed / SwimSpeed) + current.Y;
        }
        else
        {
            target.Y = Mathf.Clamp((depth - WaterlineAtChest) * FloatResponse, -MaxFloatSpeed, MaxFloatSpeed) + current.Y;
        }
        Velocity = Velocity.Lerp(target, 1.0f - Mathf.Exp(-WaterDragPerSecond * delta));
        MoveWithContacts(grounded, animateLanding: false);
    }

    protected virtual bool MeasuresSupportImpact => false;
    protected virtual void OnSupportImpact(float speed) { }

    private void MoveWithContacts(bool wasGrounded, bool animateLanding = true)
    {
        var incoming = Velocity;
        MoveAndSlide();
        bool onFloor = IsOnFloor();
        bool touchedDown = !wasGrounded && onFloor;
        bool landed = touchedDown && animateLanding;
        bool findFloor = onFloor && (landed || BearsWeight);
        var sweep = new PlayerContact.MoveSweep(this, incoming, findFloor, touchedDown);
        bool reportImpact;
        try
        {
            for (int i = 0, count = GetSlideCollisionCount(); i < count; i++)
                sweep.Read(GetSlideCollision(i), _moveContacts);
            FootContact? floor = sweep.Floor;
            if (findFloor && floor == null && FootContacts.TrySnappedFloor(this, out var snapped)) floor = snapped;
            reportImpact = PublishContacts(floor, landed, touchedDown, incoming);
        }
        finally { _moveContacts.Clear(); }
        if (reportImpact && sweep.Impact > 0f) OnSupportImpact(sweep.Impact);
    }

    private bool PublishContacts(FootContact? floor, bool landed, bool touchedDown, Vector3 incoming)
    {
        UpdateSupport(floor);
        if (landed)
            Landed?.Invoke(Mathf.Max(0, (GetPlatformVelocity() - incoming).Dot(UpDirection)));
        bool reportImpact = touchedDown && MeasuresSupportImpact;
        FootContact? landing = landed ? floor : null;
        foreach (var contact in _moveContacts) contact.Dispatch(ref landing);
        return reportImpact;
    }
}
