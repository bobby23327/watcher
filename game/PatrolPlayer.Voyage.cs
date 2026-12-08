using Godot;
using System;

public partial class PatrolPlayer
{
    private const float HelmEyeHeight = 1.10f;
    private const float SlowRollCompensation = 0.65f;
    private const float SlowPitchCompensation = 0.45f;
    private const float HorizonFrequencyHz = 0.65f;
    private const float BowLookIdleSeconds = 0.85f;
    private static readonly float BowLookRange = Mathf.DegToRad(13f);
    private static readonly float HelmRollPulseLimit = Mathf.DegToRad(2.8f);
    private static readonly float HelmPitchPulseLimit = Mathf.DegToRad(4.0f);
    private static readonly float WaveNodStarts = Mathf.DegToRad(.55f), WaveNodFull = Mathf.DegToRad(3.2f);
    private static readonly float WaveCrestLift = Mathf.DegToRad(.35f), WaveTroughDrop = Mathf.DegToRad(.24f);
    private static readonly float HelmSlamPitch = Mathf.DegToRad(.72f), HelmSettlePitch = Mathf.DegToRad(.42f);
    private const float HelmSlamPeakSeconds = .053f, HelmSettlePeakSeconds = .043f;
    private const float PlacementFloorClearance = 0.10f;
    private const float HelmEffortResponse = 10f;
    private const float HelmJitterTransfer = .03f;
    private static readonly float HelmEffortLean = Mathf.DegToRad(1.2f);
    internal static readonly float HelmLookLimit = Mathf.DegToRad(85f);
    private Marker3D _helm;
    private CameraAttributes _onFootLensAttributes;
    private CameraAttributesPractical _helmNavigationOptics;
    private Node _onFootParent;
    private bool _changingMount;
    private float _boatLookYaw;
    private float _helmLookIdle;
    private float _helmEffortRoll;
    private BoatSpring _slowRoll, _slowPitch, _returnLook;
    private CameraAngularImpulse _helmSlam, _helmSettle;
    private float _helmSlamAngle, _helmSettleAngle;
    private float _surfFovOffset;
    private uint _horizonPlacement;

    [Export] public bool HelmEffortLeanEnabled { get; set; } = true;
    [Export] public bool HelmJitterTransferEnabled { get; set; }

    internal bool Piloting => IsInstanceValid(_helm);
    internal float VoyageYaw => Piloting ? _helm.GlobalRotation.Y + _boatLookYaw : LookYaw;
    internal float VoyagePitch => _pitch;

    internal float KeeperSeatFootrest => _helmBoat.HelmFootrestHeight - _helm.Position.Y;

    internal void FeelBowImpact(float strength)
    {
        if (!Piloting || !_controlsEnabled) return;
        _storm?.FeelBowImpact(strength);
        if (!ViewMotionEnabled) return;
        var limit = Vector3.Right * HelmSlamPitch;
        _helmSlam.Add(-limit * strength, limit);
    }

    internal void FeelHelmKick(float strength)
    {
        if (Piloting && _controlsEnabled) _storm?.FeelHelmKick(strength);
    }

    internal void FeelMechanicalPulse(float strength)
    {
        if (_controlsEnabled) _storm?.FeelMechanicalPulse(strength);
    }

    internal void TakeHelm(Marker3D helm, float yaw, float pitch)
    {
        ArgumentNullException.ThrowIfNull(helm);
        if (!helm.IsInsideTree() || helm.GetTree() != GetTree())
            throw new ArgumentException("The helm must belong to the player's world.", nameof(helm));
        if (helm.GetParent()?.GetParent() is not SurveyBoat boat)
            throw new ArgumentException("The helm must be mounted on a survey boat.", nameof(helm));
        ClearBoatTransfer();
        CancelInteractions();
        _onFootParent ??= GetParent();
        MountUnder(helm);
        _helm = helm;
        _helmBoat = boat;
        SetHelmNavigationFocus(true);
        _controls.ReleaseHeld();
        SeedHorizon();
        ReleaseHelmGrips();
        HandPlacementSerial++;
        Transform = Transform3D.Identity;
        Lens.TopLevel = false;
        Lens.PhysicsInterpolationMode = PhysicsInterpolationModeEnum.On;
        SetHelmLook(helm, yaw, pitch);
        Velocity = Vector3.Zero;
        UpdateMovementProcessing();
        _collider.SetDeferred(CollisionShape3D.PropertyName.Disabled, true);
        Lens.Transform = SeatedView();
        Lens.Fov = BaseVerticalFov;
        ResetPhysicsInterpolation();
    }

    private void SetHelmNavigationFocus(bool navigating)
    {
        if (navigating == (_helmNavigationOptics != null)) return;
        if (!navigating)
        {
            Lens.Attributes = _onFootLensAttributes;
            _helmNavigationOptics = null;
            return;
        }
        var source = _onFootLensAttributes ?? Lens.GetWorld3D().CameraAttributes;
        if (source is not CameraAttributesPractical { DofBlurFarEnabled: true } focus) return;
        _helmNavigationOptics = (CameraAttributesPractical)focus.Duplicate();
        _helmNavigationOptics.DofBlurFarEnabled = false;
        Lens.Attributes = _helmNavigationOptics;
    }

    private void SetHelmLook(Marker3D helm, float yaw, float pitch)
    {
        _boatLookYaw = Mathf.Clamp(Mathf.AngleDifference(helm.GlobalRotation.Y, yaw), -HelmLookLimit, HelmLookLimit);
        _returnLook.Reset(_boatLookYaw);
        _helmLookIdle = 0f;
        _pitch = ClampViewPitch(pitch);
        _pendingYaw = 0f;
    }

    internal void PlaceVoyager(Vector3 feet, float yaw, float pitch, Vector3 velocity)
    {
        LeaveHelm();
        GlobalRotation = new Vector3(0, yaw, 0);
        _pendingYaw = 0f;
        _pitch = ClampViewPitch(pitch);
        PlaceEye(feet + Vector3.Up * EyeHeight);
        Velocity = velocity;
    }

    private void LeaveHelm()
    {
        if (_onFootParent == null) return;
        SetHelmNavigationFocus(false);
        CloseHelmPanel();
        _panelReach = _reachSpeed = 0;
        ResetDeckGrips();
        MountUnder(_onFootParent);
        _onFootParent = null;
        _helm = null;
        _helmBoat = null;
        ReleaseHelmGrips();
        Lens.TopLevel = true;
        Lens.PhysicsInterpolationMode = PhysicsInterpolationModeEnum.Off;
        _collider.SetDeferred(CollisionShape3D.PropertyName.Disabled, false);
        UpdateMovementProcessing();
    }

    private void MountUnder(Node parent)
    {
        if (GetParent() == parent) return;
        bool wasCurrent = Lens.Current;
        // Godot briefly exits the scene tree during a reparent. World bindings live across this transfer.
        _changingMount = true;
        try { Reparent(parent, keepGlobalTransform: false); }
        finally { _changingMount = false; }
        if (wasCurrent) Lens.MakeCurrent();
    }

    internal bool HasStandingRoom(Vector3 feet) => _ground.HasStandingRoom(feet + Vector3.Up * PlacementFloorClearance);

    internal void ShiftVoyageFrame(Vector3 shift)
    {
        if (Piloting) return;
        GlobalPosition += shift;
        if (_defeatRagdoll is { Active: true }) _defeatRagdoll.Shift(shift);
        else Lens.GlobalPosition += shift;
        _lastEye = _lastEye.Shift(shift.Y);
        _currentEye = _currentEye.Shift(shift.Y);
        ResetPhysicsInterpolation();
    }

    private void StepHelm(float delta)
    {
        AdvanceHelmPanel(delta);
        if (HasControlInput && !UsingHelmPanel) Turn(_controls.LookDelta(delta), _controls.InvertPadY);
        AdvanceHorizon(delta);
        AdvanceHelmEffort(delta);
        AdvanceHelmMicroMotion(delta);
        if (_controlsEnabled) _storm?.SamplePhysics(delta);
        var view = SeatedView();
        float previousFraming = _framingFov + _surfFovOffset;
        float surfTarget = Comfort.ReducedMotion ? 0f : _helmBoat.HandlingAdjustment.RecommendedFovOffsetDeg;
        float surfRate = surfTarget > _surfFovOffset ? 4.5f : 2.2f;
        _surfFovOffset = Mathf.Lerp(_surfFovOffset, surfTarget, 1f - Mathf.Exp(-surfRate * delta));
        float framing = AdvanceFramingFov(delta, _pitch) + _surfFovOffset;
        if (_controlsEnabled && _storm != null) _storm.Present(delta, view.Origin, view.Basis.GetEuler(), framing);
        else
        {
            Lens.Transform = view;
            if (framing != previousFraming) Lens.Fov = BaseVerticalFov + framing;
        }
    }

    private void SeedHorizon()
    {
        _horizonPlacement = _helmBoat.PlacementSerial;
        var attitude = _helm.GlobalBasis.Orthonormalized().GetEuler();
        _slowRoll.Reset(attitude.Z);
        _slowPitch.Reset(attitude.X);
        _helmEffortRoll = 0f;
        _surfFovOffset = 0f;
        ResetHelmMicroMotion();
    }

    private void AdvanceHelmEffort(float delta)
    {
        if (Comfort.ReducedMotion || !HasControlInput || !HelmEffortLeanEnabled)
        {
            _helmEffortRoll = 0f;
            return;
        }
        var helm = _helmBoat.Telemetry;
        float target = HelmEffortLean * helm.SteerDemand * helm.Effort01;
        _helmEffortRoll = Mathf.Lerp(_helmEffortRoll, target, 1f - Mathf.Exp(-HelmEffortResponse * delta));
    }

    private void AdvanceHorizon(float delta)
    {
        if (_horizonPlacement != _helmBoat.PlacementSerial) SeedHorizon();
        var attitude = _helm.GlobalBasis.Orthonormalized().GetEuler();
        _slowRoll.Step(_slowRoll.Position + Mathf.AngleDifference(_slowRoll.Position, attitude.Z), HorizonFrequencyHz, 1f, delta);
        _slowPitch.Step(_slowPitch.Position + Mathf.AngleDifference(_slowPitch.Position, attitude.X), HorizonFrequencyHz, 1f, delta);
        if (Comfort.ReducedMotion || !HasControlInput || UsingHelmPanel || Mathf.Abs(_boatLookYaw) > BowLookRange) return;
        _helmLookIdle += delta;
        if (_helmLookIdle < BowLookIdleSeconds) return;
        _returnLook.Step(0f, .16f, 1f, delta);
        _boatLookYaw = _returnLook.Position;
    }

    private Transform3D SeatedView()
    {
        var deck = _helm.GlobalBasis.Orthonormalized();
        var horizon = HelmHorizon(deck.GetEuler());
        var localAim = deck.Transposed() * horizon * Basis.FromEuler(new Vector3(_pitch, _boatLookYaw, 0));
        if (ViewMotionEnabled)
        {
            float jitter = HelmJitterTransferEnabled ? Mathf.DegToRad(_helmBoat.Telemetry.VisualJitterDeg) * HelmJitterTransfer : 0f;
            float roll = _helmEffortRoll + jitter;
            if (roll != 0f || _helmSettleAngle != 0f)
                localAim *= Basis.FromEuler(new Vector3(_helmSettleAngle, 0f, roll));
        }
        return new(localAim, Vector3.Up * HelmEyeHeight);
    }

    private Basis HelmHorizon(Vector3 attitude)
    {
        if (Comfort.ReducedMotion) return new Basis(Vector3.Up, attitude.Y);
        float roll = Mathf.AngleDifference(_slowRoll.Position, attitude.Z);
        float pitch = Mathf.AngleDifference(_slowPitch.Position, attitude.X);
        float nod = ViewMotionEnabled ? WaveNod(pitch) + _helmSlamAngle : 0f;
        return Basis.FromEuler(new(_slowPitch.Position * (1f - SlowPitchCompensation)
            + Mathf.Clamp(pitch, -HelmPitchPulseLimit, HelmPitchPulseLimit) + nod, attitude.Y,
            _slowRoll.Position * (1f - SlowRollCompensation) + Mathf.Clamp(roll, -HelmRollPulseLimit, HelmRollPulseLimit)));
    }

    private static float WaveNod(float pitch) =>
        WaveCrestLift * Mathf.SmoothStep(WaveNodStarts, WaveNodFull, pitch)
        - WaveTroughDrop * Mathf.SmoothStep(WaveNodStarts, WaveNodFull, -pitch);

    private void SettleHelmView(Vector3 location, float direction)
    {
        if (!HasControlInput) return;
        _helmBoat.PlayHelmSettle(location);
        if (!ViewMotionEnabled) return;
        var limit = Vector3.Right * HelmSettlePitch;
        _helmSettle.Add(limit * direction, limit);
    }

    private void AdvanceHelmMicroMotion(float delta)
    {
        if (!ViewMotionEnabled)
        {
            ResetHelmMicroMotion();
            return;
        }
        _helmSlamAngle = _helmSlam.Advance(delta, HelmSlamPeakSeconds).X;
        _helmSettleAngle = _helmSettle.Advance(delta, HelmSettlePeakSeconds).X;
    }

    private void ResetHelmMicroMotion()
    {
        _helmSlam = _helmSettle = default;
        _helmSlamAngle = _helmSettleAngle = 0f;
    }
}
