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
    private const float PlacementClearance = 0.10f;
    internal static readonly float HelmLookLimit = Mathf.DegToRad(85f);
    private Marker3D _helm;
    private Node _onFootParent;
    private bool _changingMount;
    private float _boatLookYaw;
    private float _helmLookIdle;
    private BoatSpring _slowRoll, _slowPitch, _returnLook;
    private uint _horizonPlacement;

    internal bool Piloting => IsInstanceValid(_helm);
    internal float HelmFloorHeight => _helmBoat.DeckProfile.FloorAt(_helm.Position.Z).Y - _helm.Position.Y;
    internal float VoyageYaw => Piloting ? _helm.GlobalRotation.Y + _boatLookYaw : LookYaw;
    internal float VoyagePitch => _pitch;

    internal float KeeperSeatFloorAt(float localDepth)
    {
        var seat = _helm.Position;
        return _helmBoat.DeckProfile.FloorAt(seat.Z + localDepth).Y - seat.Y;
    }

    internal void FeelBowImpact(float strength)
    {
        if (Piloting && _controlsEnabled) _storm?.FeelBowImpact(strength);
    }

    internal void FeelHelmKick(float strength)
    {
        if (Piloting && _controlsEnabled) _storm?.FeelHelmKick(strength);
    }

    internal void TakeHelm(Marker3D helm, float yaw, float pitch)
    {
        ArgumentNullException.ThrowIfNull(helm);
        if (!helm.IsInsideTree() || helm.GetTree() != GetTree())
            throw new ArgumentException("The helm must belong to the player's world.", nameof(helm));
        if (helm.GetParent()?.GetParent() is not SurveyBoat boat)
            throw new ArgumentException("The helm must be mounted on a survey boat.", nameof(helm));
        CloseChestHooks();
        _hookView = 0;
        _onFootParent ??= GetParent();
        MountUnder(helm);
        _helm = helm;
        _helmBoat = boat;
        SeedHorizon();
        ReleaseHelmGrips();
        HandPlacementSerial++;
        Transform = Transform3D.Identity;
        Lens.TopLevel = false;
        Lens.PhysicsInterpolationMode = PhysicsInterpolationModeEnum.On;
        _boatLookYaw = Mathf.Clamp(Mathf.AngleDifference(helm.GlobalRotation.Y, yaw), -HelmLookLimit, HelmLookLimit);
        _returnLook.Reset(_boatLookYaw);
        _helmLookIdle = 0f;
        _pitch = ClampViewPitch(pitch);
        _pendingYaw = 0f;
        Velocity = Vector3.Zero;
        UpdateMovementProcessing();
        _collider.SetDeferred(CollisionShape3D.PropertyName.Disabled, true);
        Lens.Transform = SeatedView();
        Lens.Fov = _restFov;
        ResetPhysicsInterpolation();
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
        CloseHelmPanel();
        _panelReach = _reachSpeed = 0;
        _panelViewWeight = 0;
        _deckGrip = null;
        _deckReach = 0f;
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

    internal bool HasStandingRoom(Vector3 feet)
    {
        var query = new PhysicsShapeQueryParameters3D
        {
            Shape = _capsule,
            Transform = new Transform3D(Basis.Identity, feet + _collider.Position + Vector3.Up * PlacementClearance),
            CollisionMask = CollisionMask,
            Exclude = new Godot.Collections.Array<Rid> { GetRid() },
        };
        return GetWorld3D().DirectSpaceState.IntersectShape(query, 1).Count == 0;
    }

    internal void ShiftVoyageFrame(Vector3 shift)
    {
        if (Piloting) return;
        GlobalPosition += shift;
        Lens.GlobalPosition += shift;
        _lastEye = _lastEye.Shift(shift.Y);
        _currentEye = _currentEye.Shift(shift.Y);
        ResetPhysicsInterpolation();
    }

    private void StepHelm(float delta)
    {
        AdvanceHelmPanel(delta);
        if (HasControlInput && !UsingHelmPanel) Turn(_controls.LookDelta(delta));
        AdvanceHorizon(delta);
        if (_controlsEnabled) _storm?.SamplePhysics(delta);
        var view = SeatedView();
        if (_controlsEnabled && _storm != null) _storm.Present(delta, view.Origin, view.Basis.GetEuler(), 0f);
        else Lens.Transform = view;
    }

    private void SeedHorizon()
    {
        _horizonPlacement = _helmBoat.PlacementSerial;
        var attitude = _helm.GlobalBasis.Orthonormalized().GetEuler();
        _slowRoll.Reset(attitude.Z);
        _slowPitch.Reset(attitude.X);
    }

    private void AdvanceHorizon(float delta)
    {
        if (_horizonPlacement != _helmBoat.PlacementSerial) SeedHorizon();
        var attitude = _helm.GlobalBasis.Orthonormalized().GetEuler();
        _slowRoll.Step(_slowRoll.Position + Mathf.AngleDifference(_slowRoll.Position, attitude.Z), HorizonFrequencyHz, 1f, delta);
        _slowPitch.Step(_slowPitch.Position + Mathf.AngleDifference(_slowPitch.Position, attitude.X), HorizonFrequencyHz, 1f, delta);
        if (!HasControlInput || UsingHelmPanel || Mathf.Abs(_boatLookYaw) > BowLookRange) return;
        _helmLookIdle += delta;
        if (_helmLookIdle < BowLookIdleSeconds) return;
        _returnLook.Step(0f, .16f, 1f, delta);
        _boatLookYaw = _returnLook.Position;
    }

    private Transform3D SeatedView()
    {
        var deck = _helm.GlobalBasis.Orthonormalized();
        var attitude = deck.GetEuler();
        float roll = Mathf.AngleDifference(_slowRoll.Position, attitude.Z);
        float pitch = Mathf.AngleDifference(_slowPitch.Position, attitude.X);
        var horizon = Basis.FromEuler(new(_slowPitch.Position * (1f - SlowPitchCompensation)
            + Mathf.Clamp(pitch, -HelmPitchPulseLimit, HelmPitchPulseLimit), attitude.Y,
            _slowRoll.Position * (1f - SlowRollCompensation) + Mathf.Clamp(roll, -HelmRollPulseLimit, HelmRollPulseLimit)));
        var localAim = deck.Transposed() * horizon * Basis.FromEuler(new Vector3(_pitch, _boatLookYaw, 0));
        if (_panelViewWeight > 0)
        {
            var toPanel = _helm.ToLocal(_helmBoat.Panel.GlobalPosition) - Vector3.Up * HelmEyeHeight;
            // The panel shares this view with the port pull rope and starboard lamp handle.
            toPanel.X *= .12f;
            localAim = localAim.Slerp(Basis.LookingAt(toPanel.Normalized()), Mathf.SmoothStep(0, 1, _panelViewWeight));
        }
        return new(localAim, Vector3.Up * HelmEyeHeight);
    }
}
