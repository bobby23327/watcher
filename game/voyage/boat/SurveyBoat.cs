using Godot;
using System;

public partial class SurveyBoat : RigidBody3D
{
    public Vector2 VelocityXZ => Xz(LinearVelocity);
    public BoatMooring Mooring { get; private set; }
    public Vector2 AnchorXZ { get; private set; }
    public float AnchorLength { get; private set; }
    public Marker3D Seat { get; private set; }
    public Marker3D DeckExit { get; private set; }
    public Marker3D PortLadder { get; private set; }
    public Marker3D StarboardLadder { get; private set; }
    public IslandBearingReceiver BearingReceiver { get; private set; }
    internal HelmPanel Panel { get; private set; }

    private const float RemoteStepSeconds = 0.5f;
    private const float DeckContactSearchMeters = 6f;
    private const float DraftWithClearance = 0.6f;
    private const float DeepWaterSoundingMeters = 8f;
    private const string SoundingPointsMeta = "sounding_points";
    private const float MaximumAnchorDepth = 16f;
    private const float MinimumAnchorScope = 3f;
    private const float AnchorScopeRatio = 1.8f;
    private const float MaximumAnchoringSpeed = 0.7f;
    private const float RudderResponse = 16f;

    private Func<Vector2, BoatWater> _sample;
    private Func<Vector2, float> _soundDepth;
    private Func<Vector2, float> _surfaceHeight;
    private Func<Vector2, float> _spraySurfaceHeight;
    internal LaunchDeckProfile DeckProfile { get; private set; }
    private Vector2[] _soundingPoints;
    private float _hullSoundingRadius;
    private BoatBuoyancy _buoyancy;
    private BoatFeedback _feedback;
    private BoatBreakingSpray _breakingSpray;
    private readonly BoatPropeller _propeller = new();
    private float _remoteElapsed = RemoteStepSeconds;
    private BoatWater _remoteWater;
    private bool _holdingPosition;

    internal BoatWakeInput WakeInput { get; private set; }
    internal uint PlacementSerial { get; private set; }
    internal event Action<BoatSlam> BowSlam;

    public override void _Ready()
    {
        DeckProfile = new(GetMeta("dry_sections").AsVector3Array(), GetMeta("water_entry_rim").AsVector3Array());
        LoadHullSoundings();
        _buoyancy = new BoatBuoyancy(GetMeta("float_probes").AsVector4Array(),
            ProjectSettings.GetSetting("physics/3d/default_gravity").AsSingle());
        Mass = _buoyancy.Mass;
        CenterOfMassMode = CenterOfMassModeEnum.Custom;
        CenterOfMass = _buoyancy.CenterOfMass;
        _feedback = GetNode<BoatFeedback>("Deck/Feedback");
        _breakingSpray = GetNode<BoatBreakingSpray>("BreakingSpray");
        Seat = GetNode<Marker3D>("Deck/Seat");
        DeckExit = GetNode<Marker3D>("Deck/DeckExit");
        PortLadder = GetNode<Marker3D>("Deck/PortLadder");
        StarboardLadder = GetNode<Marker3D>("Deck/StarboardLadder");
        MooringCleat = GetNode<Marker3D>("Deck/BowMooringCleat");
        BearingReceiver = GetNode<IslandBearingReceiver>("Deck/IslandBearingReceiver");
        Panel = GetNode<HelmPanel>("Deck/HelmPanel");
    }

    internal Marker3D NearestLadder(Vector3 position) =>
        position.DistanceSquaredTo(PortLadder.GlobalPosition) < position.DistanceSquaredTo(StarboardLadder.GlobalPosition)
            ? PortLadder : StarboardLadder;

    private void LoadHullSoundings()
    {
        if (!HasMeta(SoundingPointsMeta) || GetMeta(SoundingPointsMeta).VariantType != Variant.Type.PackedVector2Array)
            throw new InvalidOperationException("The launch needs baked hull soundings in local XZ coordinates.");
        _soundingPoints = GetMeta(SoundingPointsMeta).AsVector2Array();
        Vector2 min = Vector2.Zero, max = Vector2.Zero;
        float radiusSquared = 0f;
        foreach (var point in _soundingPoints)
        {
            float lengthSquared = point.LengthSquared();
            if (!float.IsFinite(lengthSquared)) throw new InvalidOperationException("Baked hull soundings must be finite.");
            min = min.Min(point);
            max = max.Max(point);
            radiusSquared = Mathf.Max(radiusSquared, lengthSquared);
        }
        if (min.X >= 0f || min.Y >= 0f || max.X <= 0f || max.Y <= 0f)
            throw new InvalidOperationException("Baked hull soundings must cover both ends and both sides of the launch.");
        _hullSoundingRadius = Mathf.Sqrt(radiusSquared);
    }

    public void Configure(Func<Vector2, BoatWater> sample, Func<Vector2, float> soundDepth = null,
        Func<Vector2, float> surfaceHeight = null, Func<Vector2, float> spraySurfaceHeight = null)
    {
        ArgumentNullException.ThrowIfNull(sample);
        if (_sample != null) throw new InvalidOperationException("The boat already has a water sampler.");
        _sample = sample;
        _soundDepth = soundDepth ?? (at => Sample(at).Depth);
        _surfaceHeight = surfaceHeight ?? (at => Sample(at).Height);
        _spraySurfaceHeight = spraySurfaceHeight ?? _surfaceHeight;
    }

    internal bool WithinDeckContactRange(Vector3 position) =>
        position.DistanceSquaredTo(GlobalPosition) <= DeckContactSearchMeters * DeckContactSearchMeters;

    private void UpdateCollisionSweep(CharacterBody3D walker)
    {
        // Jolt's continuous sweep can stop a rising hull against the passenger it is carrying.
        bool sweep = walker == null || !WithinDeckContactRange(walker.GlobalPosition);
        if (ContinuousCd != sweep) ContinuousCd = sweep;
    }

    public void Step(float delta, Vector2 drive, bool nearby, bool holdPosition = false, CharacterBody3D walker = null)
    {
        if (!float.IsFinite(delta) || delta <= 0f) throw new ArgumentOutOfRangeException(nameof(delta));
        if (!drive.IsFinite()) throw new ArgumentOutOfRangeException(nameof(drive));
        if (_sample == null) throw new InvalidOperationException("Configure the boat with the shared water sampler before sailing.");
        UpdateCollisionSweep(walker);
        SetPositionHold(holdPosition || Mooring == BoatMooring.Tied);
        var pose = GlobalTransform;
        Vector2 at = Xz(pose.Origin);
        var linear = LinearVelocity;
        var angular = AngularVelocity;
        UpdateRemoteWater(at, delta, nearby);
        var water = nearby ? Sample(at) : _remoteWater;
        var (force, torque) = _buoyancy.Evaluate(pose, linear, angular, _surfaceHeight, nearby ? null : _remoteWater.Height, delta);
        var helm = nearby && !holdPosition ? drive.Clamp(-Vector2.One, Vector2.One) : Vector2.Zero;
        var input = Mooring == BoatMooring.Free ? helm : Vector2.Zero;
        _feedback.PresentLever(helm.Y);
        if (nearby) _propeller.Observe(pose, _surfaceHeight, delta);
        var (driveForce, driveTorque) = _holdingPosition ? default : Navigate(pose, Xz(linear), angular.Y, input, water, delta, nearby);
        force += driveForce;
        torque += driveTorque;
        if (nearby) torque += BoatHydrodynamicMoments.FromWind(pose, Xz(linear), water.Wind);
        ApplyCentralForce(force);
        ApplyTorque(torque);
        PresentWaterContact(pose, linear, water, input.Y * EngineAuthority, helm.X, nearby, delta);
        AdvanceHazardFault(delta);
    }

    private void PresentWaterContact(Transform3D pose, Vector3 linear, BoatWater water, float throttle,
        float steering, bool nearby, float delta)
    {
        var sprayVelocity = _holdingPosition ? Vector3.Zero : linear;
        var sprayFlow = _holdingPosition ? Vector2.Zero : water.Flow;
        _breakingSpray.Present(pose, sprayVelocity, sprayFlow, water.Wind, _spraySurfaceHeight, delta, nearby);
        if (!nearby)
        {
            WakeInput = default;
            _propeller.Reset();
            _feedback.Quiet();
            return;
        }
        WakeInput = _propeller.Wake(_holdingPosition ? water.Flow : Xz(linear), water, throttle);
        _feedback.Present(Xz(linear).Length(), steering, EngineAuthority, WakeInput, delta);
        var strike = _buoyancy.Strike;
        if (strike.Strength <= 0f) return;
        _feedback.PlayImpact(strike);
        BowSlam?.Invoke(strike);
    }

    private void UpdateRemoteWater(Vector2 at, float delta, bool nearby)
    {
        if (nearby)
        {
            _remoteElapsed = RemoteStepSeconds;
            return;
        }
        _remoteElapsed += delta;
        if (_remoteElapsed < RemoteStepSeconds) return;
        _remoteWater = Sample(at);
        _remoteElapsed = 0f;
    }

    private (Vector3 Force, Vector3 Torque) Navigate(Transform3D pose, Vector2 velocity, float yawRate,
        Vector2 input, BoatWater water, float delta, bool nearby)
    {
        Vector2 start = Xz(pose.Origin);
        float yaw = pose.Basis.GetEuler().Y;
        Vector2 drift = BoatDrive.Drift(water);
        Vector2 forward = BoatDrive.Forward(yaw);
        bool sounding = water.Depth < DeepWaterSoundingMeters;
        // Moving soundings with the center of mass prevents pitch from pushing the navigation origin into a shoal.
        Vector2 center = Xz(pose * _buoyancy.CenterOfMass);
        var (drive, motion) = PlanTravel(start, center, velocity, forward, drift, input.Y, delta, sounding);
        Vector2 safeVelocity = motion / delta;
        input.Y *= EngineAuthority;
        float turn = BoatDrive.Turn(yaw, drive.Velocity, drift, input, _propeller.Grip, delta);
        if (sounding) turn = LimitShallowTurn(center, yaw, turn, forward);
        float forcePerSpeed = Mass / delta;
        Vector3 force = ToWorld(safeVelocity - velocity) * forcePerSpeed;
        Vector3 torque = Mooring == BoatMooring.TiedToBuoy ? Vector3.Zero : SteeringMoment(yaw, turn, yawRate, delta);
        if (nearby) torque += DriveMoments(pose, drive, safeVelocity, forcePerSpeed);
        return (force, torque);
    }

    private (BoatDriveStep Drive, Vector2 Travel) PlanTravel(Vector2 start, Vector2 center, Vector2 velocity,
        Vector2 forward, Vector2 drift, float throttle, float delta, bool sounding)
    {
        var drive = BoatDrive.Advance(velocity, forward, drift, throttle, _propeller.Grip, delta, EngineAuthority);
        Vector2 travel = LimitAnchorTravel(start, drive.Velocity * delta);
        if (!sounding) return (drive, travel);
        travel = ClipToDepth(center, travel, forward, delta, out bool grounding);
        if (!grounding) return (drive, travel);
        StallEngine();
        drive = BoatDrive.Advance(velocity, forward, drift, 0f, _propeller.Grip, delta);
        travel = ClipToDepth(center, LimitAnchorTravel(start, drive.Velocity * delta), forward, delta, out _);
        return (drive, travel);
    }

    private Vector2 LimitAnchorTravel(Vector2 start, Vector2 travel)
    {
        if (Mooring != BoatMooring.Anchored) return travel;
        var fromAnchor = start - AnchorXZ;
        var reach = fromAnchor + travel;
        return reach.LengthSquared() > AnchorLength * AnchorLength ? reach.LimitLength(AnchorLength) - fromAnchor : travel;
    }

    private float LimitShallowTurn(Vector2 start, float yaw, float turn, Vector2 forward)
    {
        if (Mathf.IsEqualApprox(yaw, turn)) return yaw;
        return ShallowestDepth(start, BoatDrive.Forward(turn)) >= Mathf.Min(DraftWithClearance, ShallowestDepth(start, forward))
            ? turn : yaw;
    }

    private Vector3 SteeringMoment(float yaw, float turn, float yawRate, float delta)
    {
        float desiredYawRate = Mathf.AngleDifference(yaw, turn) / delta;
        float rudderMoment = (desiredYawRate - yawRate) * RudderResponse * _buoyancy.YawInertia;
        return Vector3.Up * rudderMoment;
    }

    private Vector3 DriveMoments(Transform3D pose, BoatDriveStep drive, Vector2 safeVelocity, float forcePerSpeed)
    {
        Vector2 constraint = safeVelocity - drive.Velocity;
        Vector3 propulsion = ToWorld(DeliveredDelta(drive.PropulsionDelta, constraint)) * forcePerSpeed;
        Vector3 side = ToWorld(DeliveredDelta(drive.SideGripDelta, constraint)) * forcePerSpeed;
        return _propeller.ThrustMoment(propulsion, pose, _buoyancy.CenterOfMass)
            + BoatHydrodynamicMoments.FromSideGrip(pose.Basis.Y, side);
    }

    private static Vector2 DeliveredDelta(Vector2 requested, Vector2 constraint)
    {
        if (requested.IsZeroApprox()) return Vector2.Zero;
        float delivery = 1f + constraint.Dot(requested) / requested.LengthSquared();
        return requested * Mathf.Clamp(delivery, 0f, 1f);
    }

    private Vector2 ClipToDepth(Vector2 from, Vector2 travel, Vector2 forward, float delta, out bool grounding)
    {
        grounding = false;
        if (travel.IsZeroApprox()) return travel;
        float here = ShallowestDepth(from, forward);
        float limit = Mathf.Min(here, DraftWithClearance);
        if (ShallowestDepth(from + travel, forward) >= limit) return travel;
        // On a falling tide we may already touch bottom. Increasing depth must still be reachable.
        const int ClearanceSearchSteps = 5;
        float safe = 0f;
        float blocked = 1f;
        for (int step = 0; step < ClearanceSearchSteps; step++)
        {
            float halfway = (safe + blocked) * 0.5f;
            if (ShallowestDepth(from + travel * halfway, forward) >= limit) safe = halfway;
            else blocked = halfway;
        }
        // Use the first rejected position so a shoal past the obstruction cannot stall the engine.
        grounding = IsSevereHazardGrounding(from + travel * blocked, forward, limit, (1f - safe) * travel.Length() / delta);
        return travel * safe;
    }

    private float ShallowestDepth(Vector2 hullCenter, Vector2 forward)
    {
        Vector2 across = BoatDrive.Across(forward);
        float shallowest = float.PositiveInfinity;
        foreach (var local in _soundingPoints)
            shallowest = Mathf.Min(shallowest, SoundingDepth(SoundingPoint(hullCenter, forward, across, local)));
        return shallowest;
    }

    private Vector2 SoundingPoint(Vector2 hullCenter, Vector2 forward, Vector2 across, Vector2 local) =>
        hullCenter + across * local.X - forward * (local.Y - _buoyancy.CenterOfMass.Z);

    private float SoundingDepth(Vector2 point)
    {
        float depth = _soundDepth(point);
        if (!float.IsFinite(depth)) throw new InvalidOperationException("Hull soundings must be finite.");
        return depth;
    }

    internal bool SupportsDeckStance(Vector3 point) => DeckProfile.SupportsStance(GlobalTransform.AffineInverse() * point);

    internal void BindAudio(ImmersionAudio audio) => _feedback.BindAudio(audio);

    internal KeeperHandContact HelmContact(KeeperHand hand) => _feedback.HelmContact(hand);

    public bool TryAnchor()
    {
        if (Mooring is not (BoatMooring.Free or BoatMooring.Anchored)) return false;
        if (Mooring == BoatMooring.Anchored)
        {
            Release();
            return true;
        }
        if (VelocityXZ.LengthSquared() > MaximumAnchoringSpeed * MaximumAnchoringSpeed) return false;
        var at = Xz(GlobalPosition);
        var water = Sample(at);
        if (water.Depth is < DraftWithClearance or > MaximumAnchorDepth) return false;
        float scope = Mathf.Max(MinimumAnchorScope, water.Depth * AnchorScopeRatio);
        if (!HasSwingRoom(at, scope)) return false;
        Mooring = BoatMooring.Anchored;
        AnchorXZ = at;
        AnchorLength = scope;
        return true;
    }

    private bool HasSwingRoom(Vector2 at, float scope)
    {
        float reach = scope + _hullSoundingRadius;
        return Sample(at + Vector2.Right * reach).Depth >= DraftWithClearance
            && Sample(at + Vector2.Left * reach).Depth >= DraftWithClearance
            && Sample(at + Vector2.Up * reach).Depth >= DraftWithClearance
            && Sample(at + Vector2.Down * reach).Depth >= DraftWithClearance;
    }

    public void Tie(Vector3 position, float yaw) =>
        Place(position, yaw, Vector2.Zero, BoatMooring.Tied, Xz(position), 0f);

    public void Release()
    {
        Mooring = BoatMooring.Free;
        AnchorXZ = Vector2.Zero;
        AnchorLength = 0f;
        ClearBuoyTether();
    }

    public void Halt()
    {
        LinearVelocity = Vector3.Up * LinearVelocity.Y;
        AngularVelocity = AngularVelocity with { Y = 0f };
    }

    public void Place(Vector3 position, float yaw, Vector2 velocity, BoatMooring mooring, Vector2 anchor, float anchorLength)
    {
        if (!float.IsFinite(yaw)) throw new ArgumentOutOfRangeException(nameof(yaw));
        PlaceHull(new(new Basis(Vector3.Up, yaw), position), ToWorld(velocity), Vector3.Zero, mooring, anchor, anchorLength);
    }

    internal void PlaceHull(Transform3D pose, Vector3 linear, Vector3 angular, BoatMooring mooring, Vector2 anchor, float anchorLength)
    {
        if (!pose.IsFinite() || !linear.IsFinite() || !angular.IsFinite() || !anchor.IsFinite())
            throw new ArgumentException("Boat pose and velocity must be finite.");
        if (!Enum.IsDefined(mooring) || mooring == BoatMooring.TiedToBuoy)
            throw new ArgumentOutOfRangeException(nameof(mooring), "Place the hull before connecting a buoy tether.");
        if (!float.IsFinite(anchorLength) || anchorLength < 0f || (mooring == BoatMooring.Anchored && anchorLength == 0f))
            throw new ArgumentOutOfRangeException(nameof(anchorLength));
        if (!IsNodeReady()) throw new InvalidOperationException("Add the boat to the world before placing it.");
        Mooring = mooring;
        ClearBuoyTether();
        AnchorXZ = mooring == BoatMooring.Free ? Vector2.Zero : anchor;
        AnchorLength = mooring == BoatMooring.Anchored ? anchorLength : 0f;
        SetPositionHold(mooring == BoatMooring.Tied);
        MoveHull(pose);
        LinearVelocity = mooring == BoatMooring.Tied ? Vector3.Zero : linear;
        AngularVelocity = mooring == BoatMooring.Tied ? Vector3.Zero : angular;
        _remoteElapsed = RemoteStepSeconds;
        _buoyancy.ResetWavePrediction();
        _propeller.Reset();
        WakeInput = default;
        PlacementSerial++;
        _feedback.Relocate();
        _breakingSpray.Reset();
    }

    public void Rebase(Vector3 shift)
    {
        if (!shift.IsFinite()) throw new ArgumentOutOfRangeException(nameof(shift));
        var pose = GlobalTransform;
        pose.Origin += shift;
        MoveHull(pose);
        if (Mooring is BoatMooring.Anchored or BoatMooring.Tied) AnchorXZ += Xz(shift);
        if (WakeInput != default) WakeInput = WakeInput with { PropellerPosition = WakeInput.PropellerPosition + shift };
        _feedback.Relocate();
        _breakingSpray.Rebase(shift);
    }

    private void MoveHull(Transform3D pose)
    {
        GlobalTransform = pose;
        ForceUpdateTransform();
        ResetPhysicsInterpolation();
    }

    private void SetPositionHold(bool enabled)
    {
        if (_holdingPosition == enabled) return;
        _holdingPosition = enabled;
        AxisLockLinearX = enabled;
        AxisLockLinearZ = enabled;
        AxisLockAngularY = enabled;
        if (enabled) Halt();
    }

    private BoatWater Sample(Vector2 at)
    {
        var water = (_sample ?? throw new InvalidOperationException("Configure the boat with the shared water sampler before sailing."))(at);
        if (!float.IsFinite(water.Height) || !float.IsFinite(water.Depth) || !water.Flow.IsFinite() || !water.Wind.IsFinite())
            throw new InvalidOperationException($"The boat requires a finite water column and weather at {at}.");
        return water;
    }

    private static Vector2 Xz(Vector3 point) => new(point.X, point.Z);
    private static Vector3 ToWorld(Vector2 point) => new(point.X, 0, point.Y);
}
