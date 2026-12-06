using Godot;
using System;
using Watcher.Domain.Locomotion;

[GlobalClass]
public partial class PatrolPlayer : SurveyWalker
{
    private enum DebugInput { Available, Captured, ResumePending }
    public enum Movement { Standing, Walking, Sprinting, Crouching, Climbing, Airborne, Swimming }
    public Movement CurrentMovement { get; private set; }
    public static readonly float PitchLimit = Mathf.DegToRad(82f);
    private static readonly float LookUpLimit = Mathf.DegToRad(72f);
    private static float ClampViewPitch(float pitch) => Mathf.Clamp(pitch, -PitchLimit, LookUpLimit);
    [Export(PropertyHint.Range, "0.02,0.4,0.01,degrees")]
    public float DegreesPerMousePixel { get; set; } = 0.105f;
    [Export] public PatrolGroundProfile GroundProfile { get; set; }
    [Export] public PatrolViewProfile ViewProfile { get; set; }
    public Camera3D Lens { get; private set; }
    public KeeperHands Hands { get; private set; }
    public KeeperHandActions HandActions { get; } = new();
    private readonly KeeperHandInput _handInput = new();
    internal PatrolExposure HandExposure => _storm?.Exposure ?? default;
    internal uint HandPlacementSerial { get; private set; }
    internal float PostureHeight => CurrentEyeHeight;
    internal bool PushingDoor => _storm?.Interaction.PushingDoor ?? false;
    internal event Action LeavingWorld;
    internal event Action<PatrolFocus> InteractionFocusChanged;
    internal PatrolFocus InteractionFocus { get; private set; }
    internal event Action<PatrolInteractionStackView> InteractionStackChanged;
    internal PatrolInteractionStackView InteractionStack { get; private set; }
    internal bool ShowButtonHints { get; set; } = true;
    private PatrolGroundMotor _ground;
    private PatrolControls _controls;
    private PatrolClimb _climb;
    private PatrolView _view;
    private CollisionShape3D _collider;
    private CapsuleShape3D _capsule;
    private PatrolStorm _storm;
    private PatrolInteraction _interaction;
    private Node3D _interactionFocusTarget;
    private InspectionCursor _inspectionCursor;
    private bool _interfaceMotion = true;
    internal InspectionCursor InspectionCursor => _inspectionCursor;
    internal CameraComfort Comfort { get; private set; } = CameraComfort.Defaults;
    internal float BaseVerticalFov => Comfort.VerticalFov;
    private bool _controlsEnabled = true;
    private DebugInput _debugInput;
    private float _pitch, _pendingYaw;
    private float LookYaw => GlobalRotation.Y + _pendingYaw;
    private readonly record struct EyeSample(float RootHeight, Vector3 Offset, float Ceiling)
    {
        internal float Height => RootHeight + Offset.Y;
        internal EyeSample Shift(float displacement) => this with { RootHeight = RootHeight + displacement };
    }
    private EyeSample _lastEye, _currentEye;
    private bool _eyeClearancePending;
    protected override float CurrentEyeHeight => Piloting ? HelmEyeHeight : _ground.EyeLevel;
    internal bool DebugInputBlocked => _debugInput != DebugInput.Available;
    internal bool HasControlInput => _controlsEnabled && !DebugInputBlocked && (!VitalityEnabled || !Vitals.IsDown);
    internal bool IsClimbing => _climb?.Active == true;
    private bool UsesPatrolEyeFit => CurrentMedium == Medium.Land && !IsClimbing;
    internal void FitKeeperCollar(KeeperMotionRig rig, Transform3D rigToWorld)
    {
        if (!_controlsEnabled || !UsesPatrolEyeFit || Piloting || PresentingBoatTransfer || IsDebugFlying) return;
        var aim = Lens.Rotation;
        if (aim.X < 0f) rig.KeepCollarBehindLens(Lens, aim, rigToWorld);
    }
    internal bool InteractionRetryOffered => _interaction?.RetryOffered == true;

    public override void _Ready()
    {
        Lens = GetNode<Camera3D>("Lens");
        _onFootLensAttributes = Lens.Attributes;
        _keeper = GetNode<KeeperBody>("Keeper");
        Hands = GetNode<KeeperHands>("Keeper/Hands");
        _hookHint = GetNode<Label>("HookPrompts/Hint");
        _inspectionCursor = GetNodeOrNull<InspectionCursor>("InspectionCursor");
        if (_inspectionCursor == null)
        {
            _inspectionCursor = new InspectionCursor { Name = "InspectionCursor" };
            AddChild(_inspectionCursor);
        }
        _inspectionCursor.SetMotion(_interfaceMotion && !Comfort.ReducedMotion);
        _collider = GetNode<CollisionShape3D>("Shape");
        _capsule = _collider.Shape as CapsuleShape3D
            ?? throw new InvalidOperationException("Patrol eye clearance requires a capsule.");
        Lens.KeepAspect = Camera3D.KeepAspectEnum.Height;
        Lens.Fov = BaseVerticalFov;
        _ground = new(this, _collider, GroundProfile);
        _controls = new(ViewProfile);
        _climb = new(this);
        _view = new(ViewProfile);
        Landed += OnViewLanding;
        StrideTaken += OnViewStride;
        ResetEyeHistory();
    }

    internal void BindStorm(PatrolStorm storm, WatchStation station)
    {
        ArgumentNullException.ThrowIfNull(storm);
        if (_storm != null) throw new InvalidOperationException("The player already has a bound storm.");
        storm.Bind(this, station);
        BindVitalityClock(station.Clock);
        TelescopeSea = station.Ocean.Sea;
        TelescopeAudio = station.Audio;
        BindLensPresentation(station);
        _interaction = new(this, station, storm.Interaction);
        _storm = storm;
        _storm.TreeExiting += ReleaseStorm;
    }

    private void ReleaseStorm()
    {
        if (_storm == null) return;
        _storm.TreeExiting -= ReleaseStorm;
        _interaction.Dispose();
        _interaction = null;
        BindVitalityClock(null);
        TelescopeSea = null;
        TelescopeAudio = null;
        ReleaseLensPresentation();
        _storm = null;
    }

    internal BindingDevice PromptDevice { get; private set; }
    internal Vector2 ReadControlAxes() => _controls.ReadMovement();

    internal void ApplyControlPreferences(ControlPreferences preferences)
    {
        HookControlMode = preferences.HookMode;
        _controls.Apply(preferences);
        CancelInteractions();
    }

    internal bool ReceiveInteractionInput(InputEvent input, bool acceptsInput)
    {
        PromptDevice = ControlPrompt.Observe(input, PromptDevice);
        bool pressAllowed = !_controls.BlocksPress(input);
        if (acceptsInput && pressAllowed && _interaction?.ReceiveSelectionWheel(input) == true) return true;
        bool handsEnabled = acceptsInput && CanAcceptHandInput;
        if (InspectingHooks && (!handsEnabled || !CanInspectHooks)) CloseChestHooks();
        bool hooks = InspectingHooks;
        if (hooks) ReceiveHookSelection(input);
        bool panelHandled = UsingHelmPanel && handsEnabled && ReceiveHelmPanelInput(input, pressAllowed);
        bool itemHandled = !hooks && !UsingHelmPanel && handsEnabled && pressAllowed && ReceiveHeldItemInput(input);
        var route = HandInputRoute(handsEnabled && pressAllowed && !panelHandled && !itemHandled);
        bool handsHandled = _handInput.Receive(input, route, this);
        bool handled = hooks || panelHandled || itemHandled || handsHandled;
        bool worldHandled = _interaction?.Receive(input, acceptsInput && pressAllowed && !handled) == true;
        return handled || worldHandled;
    }

    private KeeperHandInput.Route HandInputRoute(bool enabled)
    {
        if (!enabled) return KeeperHandInput.Route.Disabled;
        if (UsingHelmPanel) return KeeperHandInput.Route.HelmPanel;
        return InspectingHooks ? KeeperHandInput.Route.Hooks : KeeperHandInput.Route.Equipment;
    }

    private bool CanAcceptHandInput =>
        HasControlInput && !PresentingBoatTransfer && !IsClimbing && (_interaction?.AllowsHandInput ?? true);

    internal void CancelInteractions()
    {
        CloseChestHooks();
        _hookView = 0;
        _glanceHook = null;
        ResetHookHand(KeeperHand.Left);
        ResetHookHand(KeeperHand.Right);
        Hands.HoldGateOpen(null);
        CloseHelmPanel();
        HandActions.Clear();
        _interaction?.Cancel();
        _handInput.CancelEquipment(this);
        _viewingScope?.CancelViewing();
        _viewingCompass?.CancelViewing();
    }

    internal void ReconcileInteractionInput()
    {
        _interaction?.ReconcileInput();
        _handInput.Reconcile();
    }

    internal void StepInteractions() => _interaction?.Step();

    internal void AttachVoyage(VoyageRuntime voyage)
    {
        (_interaction ?? throw new InvalidOperationException("The patrol interaction must be bound before attaching a voyage.")).AttachVoyage(voyage);
        _storm.SetLaunch(voyage.Boat);
    }

    internal void DetachVoyage(VoyageRuntime voyage)
    {
        _interaction?.DetachVoyage(voyage);
        _storm?.SetLaunch(null);
    }

    internal void AttachRadioInteraction(Func<PatrolInteractionChoice> choose, Action<PatrolInteractionKind> execute) =>
        (_interaction ?? throw new InvalidOperationException("The patrol interaction must be bound before attaching a radio."))
            .AttachRadio(choose, execute);

    internal void AttachEvacuation(EvacuationDirector evacuation) =>
        (_interaction ?? throw new InvalidOperationException("The patrol interaction must be bound before attaching evacuation."))
            .AttachEvacuation(evacuation);

    internal void DetachEvacuation(EvacuationDirector evacuation) => _interaction?.DetachEvacuation(evacuation);

    internal void PresentInteractionFocus(PatrolInteractionChoice choice, StringName action = null, bool engaged = false)
    {
        PatrolFocus focus = choice.Offered ? new(choice.Kind, choice.Target.GetInstanceId(), action, engaged) : default;
        if (InteractionFocus == focus) return;
        if (!ReferenceEquals(_interactionFocusTarget, choice.Target))
        {
            if (IsInstanceValid(_interactionFocusTarget)) _interactionFocusTarget.TreeExiting -= ClearInteractionFocus;
            _interactionFocusTarget = choice.Target;
            if (_interactionFocusTarget != null) _interactionFocusTarget.TreeExiting += ClearInteractionFocus;
        }
        InteractionFocus = focus;
        InteractionFocusChanged?.Invoke(focus);
    }

    private void ClearInteractionFocus() => PresentInteractionFocus(default);

    internal void PresentInteractionStack(PatrolInteractionStackView view)
    {
        if (InteractionStack == view) return;
        InteractionStack = view;
        InteractionStackChanged?.Invoke(view);
    }

    internal void RefreshInteractionStackLanguage() => _interaction?.RefreshStackLabels();

    public override void _ExitTree()
    {
        if (_changingMount) return;
        SetHelmNavigationFocus(false);
        if (IsDebugFlying) ResetDebugFlight();
        CloseChestHooks();
        CloseHelmPanel();
        HandActions.Clear();
        LeavingWorld?.Invoke();
        ReleaseStorm();
        Landed -= OnViewLanding;
        StrideTaken -= OnViewStride;
        _climb?.Reset();
        _ground?.Reset();
        _ground?.Dispose();
        if (IsInstanceValid(Lens)) Lens.Fov = BaseVerticalFov;
        base._ExitTree();
        RequestReady();
    }

    protected override Vector3 GroundVelocity(Vector3 current, Vector3 target, bool grounded, float delta) =>
        _ground.GroundVelocity(current, _storm?.WalkVelocity(target) ?? target, grounded, delta);

    protected override void PrepareGroundTravel(Vector3 displacement) => _ground.TryStep(displacement);

    public void SpawnAt(Marker3D marker)
    {
        LeaveHelm();
        _storm?.Reset();
        var forward = -marker.GlobalBasis.Z;
        var horizontal = new Vector2(forward.X, forward.Z);
        if (horizontal.IsZeroApprox())
            throw new InvalidOperationException("PlayerStart must have a horizontal facing direction.");
        GlobalRotation = new Vector3(0.0f, Mathf.Atan2(-forward.X, -forward.Z), 0.0f);
        _pendingYaw = 0;
        _pitch = ClampViewPitch(Mathf.Atan2(forward.Y, horizontal.Length()));
        PlaceEye(marker.GlobalPosition + Vector3.Up * EyeHeight);
    }

    public override void PlaceEye(Vector3 eye)
    {
        ClearBoatTransfer();
        CancelInteractions();
        HandPlacementSerial++;
        _climb.Reset();
        _ground.Reset();
        _controls.ReleaseHeld();
        base.PlaceEye(eye);
        CurrentMovement = CurrentMedium == Medium.Land ? Movement.Airborne : Movement.Swimming;
        _view.Reset(CurrentMovement == Movement.Airborne);
        ResetLensPresentation();
        ResetPhysicsInterpolation();
        ResetEyeHistory();
        PresentNeutral();
    }

    public void SetControlled(bool active, bool preserveStormOptics = false)
    {
        if (active && !_controlsEnabled)
        {
            if (_interaction == null) ReconcileInteractionInput();
            ResetLensPresentation();
        }
        if (_controlsEnabled != active) _controls.ReleaseHeld();
        _controlsEnabled = active;
        if (!active)
        {
            if (PresentingBoatTransfer) FinishBoatTransfer();
            CancelInteractions();
        }
        _view.Reset(CurrentMovement == Movement.Airborne);
        _controls.Reset();
        bool ragdollOwnsLens = _defeatRagdoll?.Active == true;
        if (!IsDebugFlying && !ragdollOwnsLens) _storm?.SetControlled(active, resetOptics: !preserveStormOptics);
        if (!Piloting && !IsDebugFlying && !ragdollOwnsLens)
        {
            ResetEyeHistory();
            PresentNeutral();
        }
        UpdateMovementProcessing();
        SetProcessUnhandledInput(active);
        if (HasControlInput) Lens.MakeCurrent();
        RefreshActionContext();
    }

    internal void SetDebugInputCaptured(bool captured)
    {
        if (captured == (_debugInput == DebugInput.Captured)) return;
        _debugInput = captured ? DebugInput.Captured : DebugInput.ResumePending;
        _controls.ReleaseHeld();
        CancelInteractions();
    }

    private void ResumeInputAfterPhysics()
    {
        if (_debugInput != DebugInput.ResumePending) return;
        _debugInput = DebugInput.Available;
    }

    private void UpdateMovementProcessing()
    {
        bool seated = Piloting;
        bool walking = _controlsEnabled && !seated && !IsDebugFlying;
        SetPhysicsProcess(_controlsEnabled || seated || IsDebugFlying);
        SetProcess(walking);
        SetLoadBearing(walking);
    }

    public override void _UnhandledInput(InputEvent input)
    {
        if (_interaction == null && ReceiveInteractionInput(input, HasControlInput))
        {
            GetViewport().SetInputAsHandled();
            return;
        }
        if (HasControlInput && input is InputEventMouseMotion mouse && Input.MouseMode == Input.MouseModeEnum.Captured)
            Turn(_controls.MouseDelta(mouse.ScreenRelative, DegreesPerMousePixel), _controls.InvertMouseY);
    }

    private void Turn(Vector2 radians, bool invertY)
    {
        if (radians == Vector2.Zero || PresentingBoatTransfer) return;
        if (_interaction?.DragControl(radians) == true) return;
        radians /= HeldMagnification;
        if (Piloting)
        {
            _boatLookYaw = Mathf.Clamp(_boatLookYaw - radians.X, -HelmLookLimit, HelmLookLimit);
            _returnLook.Reset(_boatLookYaw);
            _helmLookIdle = 0f;
        }
        else
            _pendingYaw -= radians.X;
        float down = invertY ? -radians.Y : radians.Y;
        if (down < 0f && _pitch < 0f && !Piloting && UsesPatrolEyeFit)
            _pitch = Mathf.Max(_pitch, Lens.Rotation.X);
        _pitch = ClampViewPitch(_pitch - down);
    }

    public override void _PhysicsProcess(double deltaSeconds)
    {
        if (IsDebugFlying)
        {
            RefreshActionContext();
            StepDebugFlight((float)deltaSeconds);
            return;
        }
        if (CanAcceptHandInput && !InspectingHooks && !UsingHelmPanel) _handInput.Advance(deltaSeconds, this);
        if (_interaction is { HasVoyage: false }) StepInteractions();
        float delta = (float)deltaSeconds;
        AdvanceVitals(delta);
        if (Piloting) StepHelm(delta);
        else StepOnFoot(delta);
        StepBoatTransfer(delta);
        if (Piloting) AdvanceLensPresentation(delta);
        RefreshActionContext();
        // Just-pressed actions from the console may still be visible during this physics tick.
        ResumeInputAfterPhysics();
    }

    private void StepOnFoot(float delta)
    {
        if (_eyeClearancePending) RefreshResetEyeClearance();
        // The lens consumes look immediately; only the physics tick turns the collision body.
        if (_pendingYaw != 0f)
        {
            RotateY(_pendingYaw);
            _pendingYaw = 0;
        }
        bool land = CurrentMedium == Medium.Land;
        bool moving = HasControlInput && !PresentingBoatTransfer;
        Vector2 axes = moving ? _controls.ReadMovement() : Vector2.Zero;
        bool crouch = moving ? _controls.Pressed("patrol_crouch") : _ground.Crouched;
        _ground.SetCrouch(land && !_climb.Active && crouch, delta);
        bool fast = moving && !InspectingHooks && _controls.ReadFast(axes, land) && (!land || !_ground.Crouched);
        _storm?.SamplePhysics(delta);
        if (Climb(axes, delta))
        {
            CurrentMovement = IsClimbing ? Movement.Climbing : MovingState(LocomotionInput.Neutral);
            SampleView(Vector3.Zero, Vector2.Zero, delta);
        }
        else AdvanceMotion(MoveInput(axes, fast), delta);
        SampleEye(delta);
    }

    private bool Climb(Vector2 axes, float delta)
    {
        bool interactionClaimed = _interaction?.ConsumeInteractionClimbPress() == true;
        bool entering = !IsClimbing;
        if (entering && _ground.Crouched) return false;
        bool grip = HasControlInput && !PresentingBoatTransfer && !interactionClaimed && _controls.JustPressed(ControlCatalog.Climb);
        if (!_climb.Advance(-axes.Y, grip, delta)) return false;
        if (entering && IsClimbing)
            BeginClimbTransition();
        var previous = CurrentMedium;
        ObserveClimbWater();
        ObserveWaterEntry(previous);
        return true;
    }

    private bool CanChooseLadder => HasControlInput && !Piloting && !PresentingBoatTransfer && !_ground.Crouched && !_climb.Active;

    internal PatrolInteractionChoice StackClimbChoice()
    {
        if (!CanChooseLadder || !_climb.TryGetInteraction(out var ladder, out var aimPoint)) return default;
        return PatrolInteractionChoice.Aim(PatrolInteractionKind.ClimbLadder, ladder, aimPoint, Lens, "ladder");
    }

    internal void BeginStackClimb(PatrolLadder ladder)
    {
        if (CanChooseLadder && _climb.TryBeginInteraction(ladder)) BeginClimbTransition();
    }

    private void BeginClimbTransition()
    {
        ReleaseFloorForClimb();
        _ground.Reset();
        CancelInteractions();
    }

    private LocomotionInput MoveInput(Vector2 axes, bool fast)
    {
        if (!HasControlInput || PresentingBoatTransfer) return LocomotionInput.Neutral;
        Vector3 direction = GlobalBasis * new Vector3(axes.X, 0, axes.Y);
        bool jump = !_ground.Crouched && (_controls.JustPressed("survey_rise") || _controls.JustPressed("patrol_pad_rise"));
        float lift = _controls.LiftAxis("survey_descend", "survey_rise") + _controls.LiftAxis("patrol_pad_dive", "patrol_pad_rise");
        return new(new(direction.X, direction.Z), fast, jump, Mathf.Clamp(lift, -1, 1));
    }

    public override void AdvanceMotion(LocomotionInput input, float delta)
    {
        Vector3 before = GlobalPosition;
        var previousMedium = CurrentMedium;
        base.AdvanceMotion(input, delta);
        ObserveWaterEntry(previousMedium);
        CurrentMovement = MovingState(input);
        Vector3 travel = GlobalPosition - before - GetPlatformVelocity() * delta;
        bool supported = CurrentMedium == Medium.Land && IsOnFloor();
        _ground.ObserveTravel(travel, supported, delta);
        var local = GlobalBasis.Inverse() * new Vector3(input.Horizontal.X, 0, input.Horizontal.Y);
        SampleView(GlobalBasis.Inverse() * travel, new(local.X, local.Z), delta);
    }

    private void SampleView(Vector3 localTravel, Vector2 groundInput, float delta) =>
        _view.Sample(localTravel, groundInput, CurrentMovement, WalkingSpeed, FastWalkingSpeed,
            delta, StepPhase, !Comfort.ReducedMotion && HasControlInput);

    private Movement MovingState(LocomotionInput input)
    {
        if (CurrentMedium != Medium.Land) return Movement.Swimming;
        if (!IsOnFloor()) return Movement.Airborne;
        if (_ground.Crouched) return Movement.Crouching;
        if (input.Horizontal == System.Numerics.Vector2.Zero) return Movement.Standing;
        return input.Fast ? Movement.Sprinting : Movement.Walking;
    }

    private float CapsuleEyeCeiling()
    {
        float dome = _collider.Position.Y + _capsule.Height * 0.5f;
        return dome - OrbitClearance.LensRadius(Lens) - ViewProfile.UphillLean;
    }

    private float EyeCeiling(float eyeHeight)
    {
        float safe = CapsuleEyeCeiling();
        float wanted = eyeHeight + Mathf.Max(ViewProfile.WalkBob, ViewProfile.RunBob);
        if (wanted <= safe) return safe;
        if (!CanProbeEyeClearance())
        {
            _eyeClearancePending = true;
            return safe;
        }
        // On open stairs the view can settle above the descending capsule. A low lintel takes precedence.
        return TestMove(GlobalTransform, Vector3.Up * (wanted - safe)) ? safe : wanted;
    }

    private bool CanProbeEyeClearance()
    {
        if (!IsInsideTree()) return false;
        var body = GetRid();
        return body.IsValid && PhysicsServer3D.BodyGetSpace(body).IsValid;
    }

    private void ResetEyeHistory()
    {
        _eyeClearancePending = false;
        var eye = Vector3.Up * CurrentEyeHeight;
        // A control handoff can run while the body is detached from Jolt; EyeCeiling defers probing until reattached.
        _lastEye = _currentEye = new(GlobalPosition.Y, eye, EyeCeiling(eye.Y));
    }

    private void RefreshResetEyeClearance()
    {
        _eyeClearancePending = false;
        float ceiling = EyeCeiling(_currentEye.Offset.Y);
        _lastEye = _currentEye = _currentEye with { Ceiling = ceiling };
    }

    private void PresentNeutral()
    {
        _framingFov = 0f;
        Lens.Fov = BaseVerticalFov;
        var offset = ViewOffset(1f);
        float down = UsesPatrolEyeFit ? PatrolView.DownLimit(offset, BaseVerticalFov) : PitchLimit;
        float pitch = Mathf.Max(_pitch, -down);
        Lens.GlobalPosition = RenderEye(GlobalTransform, 1f, pitch, offset);
        Lens.GlobalRotation = new Vector3(pitch, LookYaw, 0);
    }

    internal void ApplyCameraComfort(CameraComfort comfort)
    {
        comfort.Validate();
        if (Comfort == comfort) return;
        bool motionChanged = Comfort.ReducedMotion != comfort.ReducedMotion;
        Comfort = comfort;
        if (motionChanged)
        {
            _framingFov = 0f;
            ResetCameraMicroMotion();
            _storm?.ApplyCameraComfort();
            _inspectionCursor?.SetMotion(_interfaceMotion && !Comfort.ReducedMotion);
        }
        RefreshLensComfort();
        if (!IsDebugFlying && _defeatRagdoll?.Active != true) Lens.Fov = BaseVerticalFov;
    }

    private void SampleEye(float delta)
    {
        _lastEye = _currentEye;
        float rootHeight = GlobalPosition.Y;
        var offset = Vector3.Up * CurrentEyeHeight;
        if (!_climb.Active && CurrentMedium == Medium.Land && IsOnFloor())
        {
            var lag = (_lastEye.Height - rootHeight - offset.Y) * Mathf.Exp(-ViewProfile.StairResponse * delta);
            offset.Y += Mathf.Clamp(lag, -ViewProfile.MaxStairLag, ViewProfile.MaxStairLag);
            if (!Comfort.ReducedMotion)
                offset += Velocity.Slide(Vector3.Up).Normalized() * (_ground.UphillGrade * ViewProfile.UphillLean);
        }
        float ceiling = EyeCeiling(offset.Y);
        offset.Y = Mathf.Min(offset.Y, ceiling);
        _currentEye = new(rootHeight, offset, ceiling);
    }

    private Vector3 RenderEye(Transform3D body, float fraction, float pitch, PatrolViewOffset stride)
    {
        var offset = _lastEye.Offset.Lerp(_currentEye.Offset, fraction);
        offset.Y = Mathf.Min(offset.Y + stride.Bob, Mathf.Lerp(_lastEye.Ceiling, _currentEye.Ceiling, fraction));
        var eye = body.Origin + offset;
        if (Comfort.ReducedMotion) stride = stride with { Walk = 0f, Run = 0f };
        return UsesPatrolEyeFit
            ? PatrolView.FitEye(eye, body * _collider.Position, _capsule, -body.Basis.Z, pitch, stride, OrbitClearance.LensRadius(Lens))
            : eye;
    }

    public override void _Process(double delta)
    {
        if (PresentingBoatTransfer) return;
        float seconds = (float)delta;
        AdvanceTelescope(seconds);
        AdvanceCompass(seconds);
        if (HasControlInput && !InspectingHooks) Turn(_controls.LookDelta(seconds), _controls.InvertPadY);
        PresentPatrolLens(seconds);
        AdvanceLensPresentation(seconds);
        AdvanceHookReach(seconds);
    }

    private PatrolViewOffset ViewOffset(float fraction)
    {
        var offset = _view.OffsetAt(fraction);
        return Comfort.ReducedMotion ? offset with { Bob = 0f, Roll = 0f, Fov = 0f, Angles = Vector3.Zero } : offset;
    }

    private void PresentPatrolLens(float seconds)
    {
        float fraction = (float)Engine.GetPhysicsInterpolationFraction();
        var offset = ViewOffset(fraction);
        var body = GetGlobalTransformInterpolated();
        float down = UsesPatrolEyeFit ? PatrolView.DownLimit(offset, BaseVerticalFov) : PitchLimit;
        var aim = PatrolView.FitAim(_pitch, LookYaw, down, body.Basis, offset);
        aim.X = Mathf.Min(aim.X, LookUpLimit);
        var eye = RenderEye(body, fraction, aim.X, offset);
        PresentHookView(seconds, eye, ref aim);
        if (UsesPatrolEyeFit) aim.X = Mathf.Max(aim.X, -PatrolView.AirDownLimit(PitchLimit, offset.Air, BaseVerticalFov));
        float viewFov = offset.Fov + AdvanceFramingFov(seconds, _pitch);
        if (_storm != null) _storm.Present(seconds, eye, aim, viewFov, Mathf.Min(-down, aim.X));
        else
        {
            Lens.GlobalPosition = eye;
            Lens.GlobalRotation = aim;
            Lens.Fov = BaseVerticalFov + viewFov;
        }
        float scopePitch = _viewingScope?.SeatOvershootRadians ?? 0f;
        if (scopePitch != 0f) Lens.RotateObjectLocal(Vector3.Right, scopePitch);
        Lens.Fov = MagnifiedFov(Lens.Fov);
    }
}
