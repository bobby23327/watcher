using Godot;
using System;

[GlobalClass]
public partial class SurveyCamera : Node3D
{
    public enum Mode
    {
        Observe,
        Fly,
        Walk,
    }

    [Signal]
    public delegate void ModeChangedEventHandler(Mode mode);
    [Signal]
    public delegate void CameraRelocatedEventHandler(Camera3D camera);

    public const float LookSpeed = 0.004f;
    public static readonly float PitchLimit = Mathf.DegToRad(86.0f);
    public const float FlySpeed = 9.0f;
    public const float FastMultiplier = 3.5f;
    public const float MinZoom = 0.24f;
    public const float MaxZoom = 3.5f;
    public const float ZoomStep = 1.13f;
    public static readonly Vector3 PorchEyeOffset = new Vector3(0, 1.95f, 1.0f);
    public Camera3D Camera { get; private set; }
    public SurveyWalker Walker { get; private set; }
    private Node3D _entrance;
    public Mode CurrentMode { get; private set; } = Mode.Observe;
    public ObservationPoint Stop { get; private set; }
    private float _orbitHeading = 0.0f;
    private float _orbitPitch = 0.0f;
    private float _zoom = 1.0f;
    private bool _dragging = false;
    private bool _editingPanel;
    private bool _orbitPending;
    private readonly OrbitClearance _clearance = new();

    public override void _Ready()
    {
        Camera = GetNode<Camera3D>("Lens");
        Walker = GetNode<SurveyWalker>("Walker");
    }

    internal void BindWorld(Node3D entrance, Func<Vector2, float> sampleHeight)
    {
        ArgumentNullException.ThrowIfNull(entrance);
        Walker.ConfigureWater(sampleHeight);
        _entrance = entrance;
    }

    public override void _ExitTree()
    {
        if (Camera?.Compositor is not { } compositor)
            return;
        foreach (var effect in compositor.CompositorEffects)
            if (effect is OilPaintEffect paint)
                paint.ReleaseOnRenderThread();
    }

    public void Frame(ObservationPoint point)
    {
        Stop = point;
        SetMode(Mode.Observe);
        var offset = point.EyePosition() - point.TargetPosition();
        _orbitHeading = Mathf.Atan2(offset.X, offset.Z);
        _orbitPitch = Mathf.Asin(offset.Normalized().Y);
        _zoom = 1.0f;
        Camera.Fov = point.FieldOfView;
        Camera.LookAtFromPosition(point.EyePosition(), point.TargetPosition(), Vector3.Up);
        EmitSignal(SignalName.CameraRelocated, Camera);
    }

    public void ToggleFlight()
    {
        if (CurrentMode == Mode.Fly)
        {
            Frame(Stop);
        }
        else
        {
            SetMode(Mode.Fly);
        }
    }

    public void ToggleWalk()
    {
        if (CurrentMode == Mode.Walk)
        {
            Frame(Stop);
            return;
        }
        if (CurrentMode == Mode.Observe && !(Stop.Enclosed || Stop.WalkFromEye))
        {
            var spawnEye = _entrance.ToGlobal(PorchEyeOffset);
            Camera.LookAtFromPosition(spawnEye, spawnEye - _entrance.GlobalBasis.Z, Vector3.Up);
            EmitSignal(SignalName.CameraRelocated, Camera);
        }
        Walker.PlaceEye(Camera.GlobalPosition);
        Camera.Fov = 74.0f;
        SetMode(Mode.Walk);
    }

    private void SetMode(Mode next)
    {
        Walker.SetBridgeRider(next == Mode.Walk);
        CurrentMode = next;
        _orbitPending = false;
        _dragging = false;
        UpdateMouseMode();
        EmitSignal(SignalName.ModeChanged, (int)CurrentMode);
    }

    public void SetPanelEditing(bool active)
    {
        _editingPanel = active;
        _dragging = false;
        UpdateMouseMode();
    }

    private void UpdateMouseMode()
    {
        var needsCursor = _editingPanel || CurrentMode == Mode.Observe;
        Input.MouseMode = needsCursor ? Input.MouseModeEnum.Visible : Input.MouseModeEnum.Captured;
    }

    public override void _UnhandledInput(InputEvent @event)
    {
        if (_editingPanel && CurrentMode != Mode.Observe)
            return;
        if (@event is InputEventMouseButton && CurrentMode == Mode.Observe)
        {
            HandleMouseButton((InputEventMouseButton)@event);
        }
        else if (@event is InputEventMouseMotion && (CurrentMode != Mode.Observe || _dragging))
        {
            Turn(((InputEventMouseMotion)@event).Relative);
        }
    }

    private void HandleMouseButton(InputEventMouseButton @event)
    {
        if (new Godot.Collections.Array<MouseButton> { MouseButton.Left, MouseButton.Right }.Contains(@event.ButtonIndex))
        {
            _dragging = @event.Pressed;
        }
        else if (@event.Pressed && new Godot.Collections.Array<MouseButton> { MouseButton.WheelUp, MouseButton.WheelDown }.Contains(@event.ButtonIndex))
        {
            var factor = @event.ButtonIndex == MouseButton.WheelUp ? 1.0f / ZoomStep : ZoomStep;
            _zoom = Mathf.Clamp(_zoom * factor, MinZoom, MaxZoom);
            if (Stop.Enclosed)
            {
                Camera.Fov = Mathf.Clamp(Stop.FieldOfView * _zoom, 28.0f, 92.0f);
            }
            else
            {
                _orbitPending = true;
            }
        }
    }

    private void Turn(Vector2 motion)
    {
        if (CurrentMode == Mode.Observe && !Stop.Enclosed)
        {
            _orbitHeading -= motion.X * LookSpeed;
            _orbitPitch = Mathf.Clamp(_orbitPitch + motion.Y * LookSpeed, -PitchLimit, PitchLimit);
            _orbitPending = true;
        }
        else
        {
            Camera.Rotation = Camera.Rotation with { Y = Camera.Rotation.Y - motion.X * LookSpeed };
            Camera.Rotation = Camera.Rotation with { X = Mathf.Clamp(Camera.Rotation.X - motion.Y * LookSpeed, -PitchLimit, PitchLimit) };
        }
    }

    private void Orbit()
    {
        var center = Stop.TargetPosition();
        var reference = Stop.EyePosition().DistanceTo(center);
        var eye = _clearance.Sweep(Camera, center, _orbitHeading, _orbitPitch, reference * _zoom);
        var offset = eye - center;
        _orbitHeading = Mathf.Atan2(offset.X, offset.Z);
        _orbitPitch = Mathf.Asin(Mathf.Clamp(offset.Normalized().Y, -1f, 1f));
        _zoom = offset.Length() / reference;
        Camera.LookAtFromPosition(eye, center, Vector3.Up);
        _orbitPending = false;
    }

    public override void _PhysicsProcess(double deltaSeconds)
    {
        float delta = (float)deltaSeconds;
        if (CurrentMode == Mode.Observe)
        {
            if (_orbitPending) Orbit();
            return;
        }
        if (_editingPanel)
        {
            if (CurrentMode == Mode.Walk)
            {
                Walker.Step(Vector3.Zero, false, delta);
                Camera.GlobalPosition = Walker.EyePosition();
            }
            return;
        }
        var axis = Input.GetVector("survey_left", "survey_right", "survey_forward", "survey_back");
        var fast = Input.IsActionPressed("survey_fast");
        if (CurrentMode == Mode.Walk)
        {
            Walker.Step(new Basis(Vector3.Up, Camera.Rotation.Y) * new Vector3(axis.X, 0, axis.Y), fast, delta);
            Camera.GlobalPosition = Walker.EyePosition();
        }
        else
        {
            var rise = Input.GetAxis("survey_descend", "survey_rise");
            var velocity = Camera.Basis * new Vector3(axis.X, 0, axis.Y) + Vector3.Up * rise;
            var speed = FlySpeed * (fast ? FastMultiplier : 1.0f);
            Camera.GlobalPosition += velocity.LimitLength(1.0f) * speed * delta;
        }
    }
}
