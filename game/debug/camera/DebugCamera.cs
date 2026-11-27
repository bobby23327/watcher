using Godot;
using System;

internal readonly record struct DebugCameraPose(Transform3D StationTransform, float Fov, float Near, float Far,
    Camera3D.KeepAspectEnum KeepAspect)
{
    internal static DebugCameraPose Capture(Camera3D source, Node3D station) =>
        new(station.GlobalTransform.AffineInverse() * source.GetCameraTransform(),
            source.Fov, source.Near, source.Far, source.KeepAspect);

    internal bool IsValid => StationTransform.IsFinite() &&
        Mathf.IsEqualApprox(StationTransform.Basis.Determinant(), 1f) &&
        Fov is > 0f and < 180f && Near > 0f && Far > Near && float.IsFinite(Far) &&
        Enum.IsDefined(KeepAspect);
}

public partial class DebugCamera : Camera3D
{
    internal const string ViewpointsScene = "res://game/debug/camera/viewpoints.tscn";
    internal const float NearPlane = 0.06f;
    internal const float FarPlane = 8000f;
    internal const float MinimumOrbitZoom = 0.24f;
    private const float MaximumOrbitZoom = 3.5f;
    private const float DefaultZoom = 1f;
    private const float ZoomStep = 1.13f;
    private const float MinimumIndoorFov = 28f;
    private const float MaximumIndoorFov = 92f;
    private const float LookRadiansPerPixel = 0.004f;
    private const float FlyMetersPerSecond = 9f;
    private const float FastMultiplier = 3.5f;
    private static readonly float PitchLimit = Mathf.DegToRad(86f);
    private static readonly StringName LeftAction = "survey_left";
    private static readonly StringName RightAction = "survey_right";
    private static readonly StringName ForwardAction = "survey_forward";
    private static readonly StringName BackAction = "survey_back";
    private static readonly StringName RiseAction = "survey_rise";
    private static readonly StringName DescendAction = "survey_descend";
    private static readonly StringName FastAction = "survey_fast";

    private enum CameraMode { Bookmark, Flight, Saved }

    private readonly OrbitClearance _clearance = new();
    private CoastalSubmersion _submersion;
    private ObservationPoint _point;
    private CameraMode _mode;
    private bool _inputEnabled;
    private bool _dragging;
    private bool _orbitPending;
    private float _bearing;
    private float _pitch;
    private float _zoom = DefaultZoom;

    internal string ViewTitle { get; private set; }
    internal bool IsFlying => _mode == CameraMode.Flight;

    public override void _Ready()
    {
        SetPhysicsProcess(false);
        SetProcessInput(false);
    }

    internal void Bind(IslandVisit visit)
    {
        ArgumentNullException.ThrowIfNull(visit);
        if (_submersion != null || visit.Station == null || GetParent() != visit.Station || !IsInsideTree())
            throw new InvalidOperationException("Bind the camera once, as a child of the active station.");
        var submersion = visit.Station.GetNodeOrNull<CoastalSubmersion>("Submersion")
            ?? throw new InvalidOperationException("The active station needs a coastal submersion observer.");
        Compositor = visit.BaseCompositor
            ?? throw new InvalidOperationException("The active visit needs a base compositor.");
        _submersion = submersion;
        PhysicsInterpolationMode = PhysicsInterpolationModeEnum.Off;
        Near = NearPlane;
        Far = FarPlane;
    }

    internal void Inspect(ObservationPoint point)
    {
        RequireBinding();
        ArgumentNullException.ThrowIfNull(point);
        Near = NearPlane;
        Far = FarPlane;
        KeepAspect = KeepAspectEnum.Height;
        point.Frame(this);
        _point = point;
        _mode = CameraMode.Bookmark;
        ViewTitle = point.Title;
        _zoom = DefaultZoom;
        _orbitPending = false;
        SetOrbitAngles(GlobalPosition - point.TargetPosition());
        SetDragging(false);
        UpdatePhysicsProcessing();
        ActivateAtCut();
    }

    internal void FlyFrom(Camera3D source)
    {
        RequireBinding();
        ArgumentNullException.ThrowIfNull(source);
        if (!source.IsInsideTree() || source.GetViewport() != GetViewport())
            throw new ArgumentException("The flight source must be in the same viewport.", nameof(source));
        if (source != this) CopyPose(source);
        if (source != this || !Current) ActivateAtCut();
        _mode = CameraMode.Flight;
        ViewTitle = "自由飞行";
        _orbitPending = false;
        SetDragging(false);
        UpdatePhysicsProcessing();
    }

    internal void InspectSaved(DebugCameraPose pose, string title)
    {
        RequireBinding();
        if (!pose.IsValid) throw new ArgumentException("Invalid saved debug camera pose.", nameof(pose));
        _mode = CameraMode.Saved;
        ViewTitle = title;
        Transform = pose.StationTransform;
        Fov = pose.Fov;
        Near = pose.Near;
        Far = pose.Far;
        KeepAspect = pose.KeepAspect;
        _orbitPending = false;
        SetDragging(false);
        UpdatePhysicsProcessing();
        ActivateAtCut();
    }

    private void CopyPose(Camera3D source)
    {
        GlobalTransform = source.GetCameraTransform();
        Fov = source.Fov;
        Near = source.Near;
        Far = source.Far;
        KeepAspect = source.KeepAspect;
    }

    private void ActivateAtCut()
    {
        var previous = GetViewport().GetCamera3D();
        if (IsInstanceValid(previous)) _submersion.CameraRelocated(previous);
        ResetPhysicsInterpolation();
        MakeCurrent();
    }

    private void RequireBinding()
    {
        if (!IsInstanceValid(_submersion))
            throw new InvalidOperationException("Bind the debug camera to a live station before using it.");
    }

    internal void SetInputEnabled(bool enabled)
    {
        if (_inputEnabled == enabled) return;
        _inputEnabled = enabled;
        SetDragging(false);
        if (!enabled) _orbitPending = false;
        UpdatePhysicsProcessing();
    }

    internal bool HandleInput(InputEvent input)
    {
        if (!_inputEnabled || !Current || _mode == CameraMode.Saved) return false;
        if (_mode == CameraMode.Bookmark && input is InputEventMouseButton button)
            return HandleBookmarkButton(button);
        if (input is not InputEventMouseMotion motion || (_mode == CameraMode.Bookmark && !_dragging))
            return false;
        Turn(motion.ScreenRelative);
        return true;
    }

    public override void _Input(InputEvent input)
    {
        if (input is InputEventMouseButton { ButtonIndex: MouseButton.Right, Pressed: false })
            SetDragging(false);
    }

    private bool HandleBookmarkButton(InputEventMouseButton input)
    {
        if (input.ButtonIndex == MouseButton.Right)
        {
            SetDragging(input.Pressed);
            return true;
        }
        if (!input.Pressed || input.ButtonIndex is not (MouseButton.WheelUp or MouseButton.WheelDown))
            return false;
        float factor = input.ButtonIndex == MouseButton.WheelUp ? 1f / ZoomStep : ZoomStep;
        _zoom = Mathf.Clamp(_zoom * factor, MinimumOrbitZoom, MaximumOrbitZoom);
        if (_point.Enclosed)
            Fov = Mathf.Clamp(_point.FieldOfView * _zoom, MinimumIndoorFov, MaximumIndoorFov);
        else
            RequestOrbit();
        return true;
    }

    private void SetDragging(bool active)
    {
        _dragging = active;
        // A release over the console is consumed by GUI before unhandled input.
        SetProcessInput(active);
    }

    private void Turn(Vector2 pixels)
    {
        var turn = pixels * LookRadiansPerPixel;
        if (_mode == CameraMode.Bookmark && !_point.Enclosed)
        {
            _bearing -= turn.X;
            _pitch = Mathf.Clamp(_pitch + turn.Y, -PitchLimit, PitchLimit);
            RequestOrbit();
            return;
        }
        var rotation = GlobalRotation;
        GlobalRotation = rotation with
        {
            X = Mathf.Clamp(rotation.X - turn.Y, -PitchLimit, PitchLimit),
            Y = rotation.Y - turn.X
        };
    }

    private void RequestOrbit()
    {
        _orbitPending = true;
        UpdatePhysicsProcessing();
    }

    private void UpdatePhysicsProcessing() =>
        SetPhysicsProcess(_inputEnabled && (_mode == CameraMode.Flight || _orbitPending));

    public override void _PhysicsProcess(double delta)
    {
        if (!Current) return;
        if (_mode == CameraMode.Flight) AdvanceFlight((float)delta);
        else if (_orbitPending) ApplyOrbit();
    }

    private void AdvanceFlight(float delta)
    {
        var axis = Input.GetVector(LeftAction, RightAction, ForwardAction, BackAction);
        float rise = Input.GetAxis(DescendAction, RiseAction);
        if (axis == Vector2.Zero && rise == 0f) return;
        var direction = GlobalBasis * new Vector3(axis.X, 0f, axis.Y) + Vector3.Up * rise;
        float speed = FlyMetersPerSecond * (Input.IsActionPressed(FastAction) ? FastMultiplier : 1f);
        GlobalPosition += direction.LimitLength() * (speed * delta);
    }

    private void ApplyOrbit()
    {
        var center = _point.TargetPosition();
        float reference = _point.EyePosition().DistanceTo(center);
        var eye = _clearance.Sweep(this, center, _bearing, _pitch, reference * _zoom);
        var offset = eye - center;
        SetOrbitAngles(offset);
        _zoom = offset.Length() / reference;
        LookAtFromPosition(eye, center, Vector3.Up);
        _orbitPending = false;
        UpdatePhysicsProcessing();
    }

    private void SetOrbitAngles(Vector3 offset)
    {
        _bearing = Mathf.Atan2(offset.X, offset.Z);
        _pitch = Mathf.Asin(Mathf.Clamp(offset.Normalized().Y, -1f, 1f));
    }
}
