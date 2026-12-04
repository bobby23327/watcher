using Godot;
using System;

public partial class PatrolPlayer
{
    private const float DefaultFlightSpeed = 9f;
    private const float FlightBoost = 3.5f;
    private const float MinimumFlightSpeed = 1f;
    private const float MaximumFlightSpeed = DefaultFlightSpeed * FlightBoost;
    private const float FlightSpeedWheelStep = 1.25f;
    private const float FlightLookRadiansPerPixel = 0.004f;
    private static readonly float FlightPitchLimit = Mathf.DegToRad(86f);
    private static readonly StringName FlightLeft = "survey_left", FlightRight = "survey_right";
    private static readonly StringName FlightForward = "survey_forward", FlightBack = "survey_back";
    private static readonly StringName FlightDescend = "survey_descend", FlightRise = "survey_rise", FlightFast = "survey_fast";
    private bool _flightInputEnabled;
    private float _flightSpeed;
    private bool _patrolKeeperVisible;
    private (float Near, float Far, Camera3D.KeepAspectEnum KeepAspect) _patrolProjection;
    private Node3D KeeperModel => GetNode<Node3D>("Keeper");

    internal bool IsDebugFlying { get; private set; }

    internal void BeginDebugFlight(Camera3D source, Transform3D view)
    {
        if (IsDebugFlying) throw new InvalidOperationException("The player is already flying.");
        var projection = (BaseVerticalFov, source.Near, source.Far, source.KeepAspect);
        _patrolProjection = (Lens.Near, Lens.Far, Lens.KeepAspect);
        _patrolKeeperVisible = KeeperModel.Visible;

        _storm?.SetControlled(false);
        _flightSpeed = DefaultFlightSpeed;
        IsDebugFlying = true;
        RelocateDebugFlight(view);
        UpdateMovementProcessing();
        KeeperModel.Hide();
        _collider.SetDeferred(CollisionShape3D.PropertyName.Disabled, true);
        (Lens.Fov, Lens.Near, Lens.Far, Lens.KeepAspect) = projection;
        Lens.MakeCurrent();
    }

    internal void RelocateDebugFlight(Transform3D view)
    {
        if (!IsDebugFlying) throw new InvalidOperationException("Enter player flight before relocating it.");
        var rotation = view.Basis.GetEuler();
        float fov = Lens.Fov;
        PlaceVoyager(view.Origin - Vector3.Up * EyeHeight, rotation.Y, rotation.X, Vector3.Zero);
        _pitch = rotation.X;
        Lens.GlobalTransform = view;
        Lens.Fov = fov;
    }

    internal void EndDebugFlight()
    {
        var rotation = Lens.GlobalRotation;
        ResetDebugFlight();
        PlaceVoyager(GlobalPosition, rotation.Y, rotation.X, Vector3.Zero);
        _storm?.SetControlled(_controlsEnabled);
        UpdateMovementProcessing();
    }

    private void ResetDebugFlight()
    {
        IsDebugFlying = false;
        _flightInputEnabled = false;
        _collider.SetDeferred(CollisionShape3D.PropertyName.Disabled, false);
        KeeperModel.Visible = _patrolKeeperVisible;
        (Lens.Near, Lens.Far, Lens.KeepAspect) = _patrolProjection;
    }

    internal void SetDebugFlightInput(bool enabled)
    {
        _flightInputEnabled = enabled;
        if (!enabled && IsDebugFlying) Velocity = Vector3.Zero;
    }

    internal bool HandleDebugFlightInput(InputEvent input)
    {
        if (!_flightInputEnabled) return false;
        if (input is InputEventMouseButton { Pressed: true, ButtonIndex: MouseButton.WheelUp or MouseButton.WheelDown } wheel)
        {
            float scale = wheel.ButtonIndex == MouseButton.WheelUp ? FlightSpeedWheelStep : 1f / FlightSpeedWheelStep;
            _flightSpeed = Mathf.Clamp(_flightSpeed * scale, MinimumFlightSpeed, MaximumFlightSpeed);
            return true;
        }
        if (input is not InputEventMouseMotion mouse) return false;
        var turn = mouse.ScreenRelative * FlightLookRadiansPerPixel;
        var rotation = Lens.GlobalRotation;
        _pitch = Mathf.Clamp(rotation.X - turn.Y, -FlightPitchLimit, FlightPitchLimit);
        GlobalRotation = new Vector3(0f, rotation.Y - turn.X, 0f);
        Lens.GlobalRotation = new Vector3(_pitch, GlobalRotation.Y, rotation.Z);
        return true;
    }

    private void StepDebugFlight(float delta)
    {
        if (!_flightInputEnabled) return;
        var axes = Input.GetVector(FlightLeft, FlightRight, FlightForward, FlightBack);
        float rise = Input.GetAxis(FlightDescend, FlightRise);
        var direction = Lens.GlobalBasis * new Vector3(axes.X, 0f, axes.Y) + Vector3.Up * rise;
        float speed = Input.IsActionPressed(FlightFast) ? Mathf.Min(_flightSpeed * FlightBoost, MaximumFlightSpeed) : _flightSpeed;
        Velocity = direction.LimitLength() * speed;
        GlobalPosition += Velocity * delta;
        Lens.GlobalPosition = EyePosition();
    }
}
