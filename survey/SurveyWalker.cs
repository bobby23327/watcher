using Godot;
using System;

[GlobalClass]
public partial class SurveyWalker : CharacterBody3D
{
    public enum Medium
    {
        Land,
        Surface,
        Diving,
    }

    public const float EyeHeight = 1.58f;
    public const float GroundAcceleration = 12.0f;
    public const float Braking = 22.0f;
    public const float AirAcceleration = 4.5f;
    public const float JumpSpeed = 3.65f;
    public const float CoyoteSeconds = 0.09f;
    public const float JumpBufferSeconds = 0.11f;
    public const float SwimSpeed = 2.15f;
    public const float FastSwimSpeed = 3.45f;
    public const float DiveSpeed = 2.0f;
    public const float WaterDragPerSecond = 4.1f;
    public const float WaterlineAtChest = 1.24f;
    public const float WadingDepth = 0.89f;
    public const float FloatResponse = 3.8f;
    public const float MaxFloatSpeed = 3.5f;
    [Export(PropertyHint.Range, "0.1,8.0,0.05,suffix:m/s")]
    public float WalkingSpeed { get; set; } = 3.4f;
    [Export(PropertyHint.Range, "0.1,12.0,0.05,suffix:m/s")]
    public float FastWalkingSpeed { get; set; } = 6.0f;
    public Medium CurrentMedium = Medium.Land;
    public float WaterDepth = 0.0f;
    private Func<Vector2, float> _surfaceHeight;
    private float _jumpBuffer = 0.0f;
    private float _groundGrace = 0.0f;
    private bool _placed = false;

    public void ConfigureWater(Func<Vector2, float> sampleHeight)
    {
        ArgumentNullException.ThrowIfNull(sampleHeight);
        _surfaceHeight = sampleHeight;
    }

    internal void SetBridgeRider(bool active)
    {
        if (IsInGroup(CoastalRopeBridge.RiderGroup) == active)
            return;
        if (active)
            AddToGroup(CoastalRopeBridge.RiderGroup);
        else
            RemoveFromGroup(CoastalRopeBridge.RiderGroup);
    }

    public void PlaceEye(Vector3 eye)
    {
        GlobalPosition = eye - Vector3.Up * EyeHeight;
        Velocity = Vector3.Zero;
        _jumpBuffer = 0.0f;
        _groundGrace = 0.0f;
        _placed = true;
        WaterDepth = SampleDepth();
        CurrentMedium = Medium.Land;
        if (WaterDepth > EyeHeight)
        {
            CurrentMedium = Medium.Diving;
        }
    }

    public Vector3 EyePosition()
    {
        return GlobalPosition + Vector3.Up * EyeHeight;
    }

    public void Step(Vector3 direction, bool fast, float delta)
    {
        var lift = Input.GetAxis("survey_descend", "survey_rise");
        var jump = Input.IsActionJustPressed("survey_rise");
        AdvanceMotion(direction.Normalized(), fast, jump, lift, delta);
    }

    public void AdvanceMotion(Vector3 direction, bool fast, bool jump, float lift, float delta)
    {
        if (!(delta > 0.0f))
            throw new InvalidOperationException("Locomotion requires a positive physics step.");
        var horizontal = new Vector3(direction.X, 0, direction.Z).LimitLength(1.0f);
        WaterDepth = SampleDepth();
        UpdateMedium(WaterDepth, lift);
        if (CurrentMedium == Medium.Land)
        {
            Walk(horizontal, fast, jump, delta);
        }
        else
        {
            _groundGrace = 0.0f;
            _jumpBuffer = 0.0f;
            Swim(horizontal, fast, lift, WaterDepth, delta);
        }
        _placed = false;
    }

    private float SampleDepth()
    {
        if (_surfaceHeight == null)
            return 0.0f;
        float height = (float)_surfaceHeight(new Vector2(GlobalPosition.X, GlobalPosition.Z));
        return height - GlobalPosition.Y;
    }

    private void Walk(Vector3 horizontal, bool fast, bool jump, float delta)
    {
        var speed = fast ? FastWalkingSpeed : WalkingSpeed;
        var grounded = IsOnFloor() && !_placed;
        var acceleration = grounded ? GroundAcceleration : AirAcceleration;
        if (horizontal.IsZeroApprox() && grounded)
        {
            acceleration = Braking;
        }
        var planar = new Vector3(Velocity.X, 0.0f, Velocity.Z).MoveToward(WalkTarget(horizontal * speed), acceleration * delta);
        Velocity = Velocity with { X = planar.X };
        Velocity = Velocity with { Z = planar.Z };
        _jumpBuffer = jump ? JumpBufferSeconds : Mathf.Max(0.0f, _jumpBuffer - delta);
        _groundGrace = grounded ? CoyoteSeconds : Mathf.Max(0.0f, _groundGrace - delta);
        if (_jumpBuffer > 0.0f && _groundGrace > 0.0f)
        {
            Velocity = Velocity with { Y = JumpSpeed };
            _jumpBuffer = 0.0f;
            _groundGrace = 0.0f;
        }
        else
        {
            Velocity += GetGravity() * delta;
        }
        MoveWithContacts();
    }

    protected virtual Vector3 WalkTarget(Vector3 intended) => intended;

    private void UpdateMedium(float depth, float verticalInput)
    {
        if (depth < WadingDepth || CurrentMedium == Medium.Land && depth < WaterlineAtChest)
        {
            CurrentMedium = Medium.Land;
        }
        else if (verticalInput < 0.0f || CurrentMedium == Medium.Diving && depth > WaterlineAtChest)
        {
            CurrentMedium = Medium.Diving;
        }
        else
        {
            CurrentMedium = Medium.Surface;
        }
    }

    private void Swim(Vector3 direction, bool fast, float verticalInput, float depth, float delta)
    {
        var speed = fast ? FastSwimSpeed : SwimSpeed;
        var target = direction * speed;
        if (CurrentMedium == Medium.Diving)
        {
            target.Y = verticalInput * DiveSpeed;
        }
        else
        {
            target.Y = Mathf.Clamp((depth - WaterlineAtChest) * FloatResponse, -MaxFloatSpeed, MaxFloatSpeed);
        }
        Velocity = Velocity.Lerp(target, 1.0f - Mathf.Exp(-WaterDragPerSecond * delta));
        MoveWithContacts();
    }

    private void MoveWithContacts()
    {
        var incoming = Velocity;
        MoveAndSlide();
        for (int i = 0; i < GetSlideCollisionCount(); i++)
            PlayerContact.Dispatch(GetSlideCollision(i), incoming);
    }
}
