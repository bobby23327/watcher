using Godot;
using System;

[Flags]
internal enum BoatSpeedModifiers
{
    None = 0,
    HullDamage = 1 << 0,
    BowWaveResistance = 1 << 1,
    PropellerVentilation = 1 << 2,
    PropellerFouling = 1 << 3,
    BilgeWater = 1 << 4,
    EngineFaults = 1 << 5,
    All = HullDamage | BowWaveResistance | PropellerVentilation | PropellerFouling | BilgeWater | EngineFaults,
}

public partial class SurveyBoat : RigidBody3D
{
    public Vector2 VelocityXZ => Xz(LinearVelocity);
    public BoatMooring Mooring { get; private set; }
    public Vector2 AnchorXZ { get; private set; }
    public float AnchorLength { get; private set; }
    public Marker3D Seat { get; private set; }
    internal Marker3D HelmAisle { get; private set; }
    internal Marker3D HelmBrace { get; private set; }
    internal float HelmFootrestHeight { get; private set; }
    public Marker3D DeckExit { get; private set; }
    public Marker3D PortLadder { get; private set; }
    public Marker3D StarboardLadder { get; private set; }
    public IslandBearingReceiver BearingReceiver { get; private set; }
    internal HelmPanel Panel { get; private set; }
    internal BoatFeedback Feedback => _feedback;
    internal float GroundScrubStrength => _propeller.ScrubStrength;
    internal event Action Grounded;

    private const float RemoteStepSeconds = 0.5f;
    private const float DeckContactSearchMeters = 6f;
    private const float BaseDraftWithClearance = 0.6f;
    private const float SoundingStrideMeters = 0.08f;
    internal const int MaxSoundingSteps = 16;
    private const int ClearanceSearchSteps = 5;
    private const float MaximumAnchorCorrectionSpeed = 4f;
    private const float MaximumAnchorCorrectionAcceleration = 30f;
    private const string SoundingPointsMeta = "sounding_points";
    internal const float ShallowShelterDepth = 4f;
    internal const float ShelteredAnchorSwing = 0.65f;
    private const float OpenWaterAnchorSwing = 8f;
    private const float FullScopeDepth = 16f;
    private const float RudderResponse = 16f;

    private Func<Vector2, BoatWater> _sample;
    private Func<Vector2, float> _soundDepth;
    private Func<Vector2, float> _surfaceHeight;
    private Func<Vector2, float> _spraySurfaceHeight;
    private BoatSpeedModifiers _speedModifiers = BoatSpeedModifiers.All;
    internal LaunchDeckProfile DeckProfile { get; private set; }
    private Vector2[] _soundingPoints;
    private float _hullSoundingRadius;
    private BoatBuoyancy _buoyancy;
    private BoatFeedback _feedback;
    private BoatBreakingSpray _breakingSpray;
    private readonly BoatPropeller _propeller = new();
    private readonly BoatPlaning _planing = new();
    private Vector3 _baseInertia;
    private float _bilgeLiters;
    private float _remoteElapsed = RemoteStepSeconds;
    private BoatWater _remoteWater;
    private bool _holdingPosition;

    internal BoatWakeInput WakeInput { get; private set; }
    internal uint PlacementSerial { get; private set; }
    internal float ThroughWaterSpeed { get; private set; }
    internal float AheadThroughWaterSpeed { get; private set; }
    internal float PlaningBlend => _planing.Blend;
    internal float ShaftLoad { get; private set; }
    internal event Action<BoatSlam> BowSlam;
    private float DraftWithClearance => BaseDraftWithClearance + _buoyancy.AddedDraft;

    public override void _Ready()
    {
        DeckProfile = new(GetMeta("dry_sections").AsVector3Array(), GetMeta("water_entry_rim").AsVector3Array());
        LoadHullSoundings();
        _buoyancy = new BoatBuoyancy(GetMeta("float_probes").AsVector4Array(),
            ProjectSettings.GetSetting("physics/3d/default_gravity").AsSingle());
        _baseInertia = Inertia;
        if (_baseInertia.X <= 0f || _baseInertia.Y <= 0f || _baseInertia.Z <= 0f)
            throw new InvalidOperationException("The launch needs baked pitch, yaw, and roll inertia.");
        Mass = _buoyancy.Mass;
        CenterOfMassMode = CenterOfMassModeEnum.Custom;
        CenterOfMass = _buoyancy.CenterOfMass;
        MaxContactsReported = MaximumOffshoreContacts;
        _feedback = GetNode<BoatFeedback>("Deck/Feedback");
        _breakingSpray = GetNode<BoatBreakingSpray>("BreakingSpray");
        Seat = GetNode<Marker3D>("Deck/Seat");
        HelmAisle = GetNode<Marker3D>("Deck/HelmAisle");
        HelmBrace = GetNode<Marker3D>("Deck/HelmBrace");
        HelmFootrestHeight = ReadHelmFootrestHeight();
        DeckExit = GetNode<Marker3D>("Deck/DeckExit");
        PortLadder = GetNode<Marker3D>("Deck/PortLadder");
        StarboardLadder = GetNode<Marker3D>("Deck/StarboardLadder");
        BearingReceiver = GetNode<IslandBearingReceiver>("Deck/IslandBearingReceiver");
        Panel = GetNode<HelmPanel>("Deck/HelmPanel");
        BindDeckDevices();
        if (HelmTuning != null) _helmControl.Configure(HelmTuning.Settings);
    }

    private float ReadHelmFootrestHeight()
    {
        var rest = GetNode<CollisionShape3D>("HelmFootrest");
        if (rest.Shape is not BoxShape3D tread || rest.Disabled)
            throw new InvalidOperationException("The helm needs a solid, flat footrest.");
        return rest.Position.Y + tread.Size.Y * 0.5f;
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

    internal void Configure(Func<Vector2, BoatWater> sample, Func<Vector2, float> soundDepth = null,
        Func<Vector2, float> surfaceHeight = null, Func<Vector2, float> spraySurfaceHeight = null,
        BoatSpeedModifiers speedModifiers = BoatSpeedModifiers.All)
    {
        ArgumentNullException.ThrowIfNull(sample);
        if (_sample != null) throw new InvalidOperationException("The boat already has a water sampler.");
        if ((speedModifiers & ~BoatSpeedModifiers.All) != 0) throw new ArgumentOutOfRangeException(nameof(speedModifiers));
        _sample = sample;
        _soundDepth = soundDepth ?? (at => Sample(at).Depth);
        _surfaceHeight = surfaceHeight ?? (at => Sample(at).Height);
        _spraySurfaceHeight = spraySurfaceHeight ?? _surfaceHeight;
        _speedModifiers = speedModifiers;
    }

    internal bool UsesSpeedModifier(BoatSpeedModifiers modifier) => (_speedModifiers & modifier) != 0;

    internal static bool IsDeckContactOffset(Vector3 offset) =>
        offset.LengthSquared() <= DeckContactSearchMeters * DeckContactSearchMeters;

    internal bool WithinDeckContactRange(Vector3 position) => IsDeckContactOffset(position - GlobalPosition);

    internal void SetBilgeWater(float liters)
    {
        if (_buoyancy == null) throw new InvalidOperationException("Add the boat to the world before loading its bilge.");
        if (_bilgeLiters == liters) return;
        _buoyancy.SetBilgeWater(liters);
        _bilgeLiters = liters;
        Mass = _buoyancy.Mass;
        CenterOfMass = _buoyancy.CenterOfMass;
        Inertia = _baseInertia + _buoyancy.AddedInertia;
    }

    private void UpdateCollisionSweep(CharacterBody3D walker)
    {
        // Jolt's continuous sweep can stop a rising hull against the passenger it is carrying.
        bool sweep = walker == null || !WithinDeckContactRange(walker.GlobalPosition);
        if (ContinuousCd != sweep) ContinuousCd = sweep;
    }

    public void Step(float delta, Vector2 drive, bool nearby, bool holdPosition = false, CharacterBody3D walker = null)
    {
        StepForces(delta, drive, nearby, holdPosition, walker, mechanicalHelm: false);
        AdvanceHazardFault(delta);
    }

    private void StepForces(float delta, Vector2 drive, bool nearby, bool holdPosition, CharacterBody3D walker, bool mechanicalHelm)
    {
        if (!float.IsFinite(delta) || delta <= 0f) throw new ArgumentOutOfRangeException(nameof(delta));
        if (!drive.IsFinite()) throw new ArgumentOutOfRangeException(nameof(drive));
        if (_sample == null) throw new InvalidOperationException("Configure the boat with the shared water sampler before sailing.");
        UpdateCollisionSweep(walker);
        SetPositionHold(holdPosition || Mooring == BoatMooring.Tied);
        var pose = GlobalTransform;
        UpdateRemoteWater(Xz(pose.Origin), delta, nearby);
        var water = nearby ? Sample(Xz(pose.Origin)) : _remoteWater;
        var helm = nearby && !holdPosition ? drive.Clamp(-Vector2.One, Vector2.One) : Vector2.Zero;
        var input = Mooring == BoatMooring.Free ? helm : Vector2.Zero;
        input.Y *= EngineAuthority;
        if (!mechanicalHelm) _feedback.PresentLever(helm.Y);
        var linear = LinearVelocity;
        var angular = AngularVelocity;
        Vector2 relative = Xz(linear) - BoatDrive.Drift(water);
        UpdateDriveContact(pose, relative, input.Y, nearby, delta);
        float pressure = _planing.LiftPressure(AheadThroughWaterSpeed);
        var (force, torque) = _buoyancy.Evaluate(pose, linear, angular, _surfaceHeight, nearby ? null : water.Height,
            PlaningBlend, pressure, delta, UsesSpeedModifier(BoatSpeedModifiers.BowWaveResistance));
        var (driveForce, driveTorque) = ResolveDrive(pose, relative, Xz(linear), angular.Y, ref input, water.Wind, delta, nearby);
        ApplyCentralForce(force + driveForce);
        ApplyTorque(torque + driveTorque);
        PresentWaterContact(pose, linear, water, input.Y, helm.X, nearby, delta, mechanicalHelm);
        PresentOffshoreImpacts(nearby);
    }

    private void UpdateDriveContact(Transform3D pose, Vector2 relative, float throttle, bool nearby, float delta)
    {
        ThroughWaterSpeed = relative.Length();
        AheadThroughWaterSpeed = relative.Dot(BoatDrive.Forward(pose.Basis.GetEuler().Y));
        _planing.Advance(_holdingPosition ? 0f : AheadThroughWaterSpeed, delta);
        if (nearby)
        {
            _propeller.SetPose(pose);
            if (UsesSpeedModifier(BoatSpeedModifiers.PropellerVentilation)) _propeller.ObserveSubmergence(_surfaceHeight, delta);
            if (UsesSpeedModifier(BoatSpeedModifiers.PropellerFouling))
                _propeller.StepKelp(_offshoreKelpDensity, throttle, ThroughWaterSpeed, delta);
        }
        ShaftLoad = _propeller.Load(throttle);
    }

    private void PresentWaterContact(Transform3D pose, Vector3 linear, BoatWater water, float throttle,
        float steering, bool nearby, float delta, bool mechanicalHelm)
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
        WakeInput = _propeller.Wake(_holdingPosition ? water.Flow : Xz(linear), water, throttle, FoulingCruiseFraction);
        if (!mechanicalHelm) _feedback.Present(Xz(linear).Length(), throttle, steering, WakeInput, _propeller.ScrubStrength, delta, EngineAuthority);
        var strike = _buoyancy.Strike;
        if (strike.Strength <= 0f) return;
        _feedback.PlayImpact(strike.Position, strike.Strength);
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

    private (Vector3 Force, Vector3 Torque) ResolveDrive(Transform3D pose, Vector2 relative, Vector2 velocity, float yawRate,
        ref Vector2 input, Vector2 wind, float delta, bool nearby)
    {
        var handling = EvaluateHandlingModifiers(delta, pose, input.Y, nearby);
        var result = Navigate(pose, relative, velocity, yawRate, input, wind, delta, nearby, in handling, out bool grounded);
        if (!grounded) return result;
        Grounded?.Invoke();
        StallEngine();
        input.Y = 0f;
        ShaftLoad = _propeller.Load(0f);
        BoatHandlingAdjustment neutral = default;
        return Navigate(pose, relative, velocity, yawRate, input, wind, delta, nearby, in neutral, out _);
    }

    private (Vector3 Force, Vector3 Torque) Navigate(Transform3D pose, Vector2 relative, Vector2 velocity, float yawRate,
        Vector2 input, Vector2 wind, float delta, bool nearby, in BoatHandlingAdjustment handling, out bool grounded)
    {
        grounded = false;
        float yaw = pose.Basis.GetEuler().Y;
        Vector2 forward = BoatDrive.Forward(yaw);
        Vector2 windForce = BoatHydrodynamicMoments.WindForce(forward, velocity, wind);
        Vector3 heel = nearby ? BoatHydrodynamicMoments.FromWind(pose.Basis.Y, ToWorld(windForce)) : Vector3.Zero;
        if (_holdingPosition) return (Vector3.Zero, heel);
        var drive = WaterDrive(relative, forward, input.Y, in handling);
        Vector2 force = drive.Net + windForce;
        Vector2 travel = (velocity + force * (delta / Mass)) * delta;
        float steering = (BoatDrive.YawRate(AheadThroughWaterSpeed, input, _propeller.Grip) - yawRate) *
            (RudderResponse * _buoyancy.YawInertia) + handling.YawTorqueScale * _buoyancy.YawInertia;
        Vector3 handlingRoll = nearby && handling.RollTorqueScale != 0f
            ? pose.Basis.Z * (handling.RollTorqueScale * _baseInertia.Z) : Vector3.Zero;
        var moments = nearby ? DriveMoments(pose, drive, Vector2.Zero) + heel + handlingRoll : Vector3.Zero;
        float retention = Mathf.Max(0f, 1f - AngularDamp * delta);
        float angularResponse = YawResponse(pose.Basis, retention, delta);
        float turn = yawRate * (retention * delta) + (steering + moments.Y) * angularResponse;
        var (safeTravel, safeTurn) = ConstrainSweep(pose, yaw, travel, turn, delta, out grounded);
        Vector2 constraint = (safeTravel - travel) * (Mass / (delta * delta));
        bool clippedTravel = safeTravel != travel;
        if (nearby && clippedTravel) moments = DriveMoments(pose, drive, constraint) + heel + handlingRoll;
        if (angularResponse > 0f && (safeTurn != turn || clippedTravel))
            steering = (safeTurn - yawRate * retention * delta) / angularResponse - moments.Y;
        return (ToWorld(force + constraint), moments + Vector3.Up * steering);
    }

    private BoatDriveForces WaterDrive(Vector2 relative, Vector2 forward, float throttle, in BoatHandlingAdjustment handling)
    {
        float hullFraction = UsesSpeedModifier(BoatSpeedModifiers.HullDamage) ? HullCruiseFraction : 1f;
        float kelpDensity = UsesSpeedModifier(BoatSpeedModifiers.PropellerFouling) ? _offshoreKelpDensity * _propeller.Grip : 0f;
        var drive = BoatDrive.Forces(relative, forward, throttle, ShaftLoad, PlaningBlend, _buoyancy.BaseMass,
            hullFraction * FoulingCruiseFraction, kelpDensity);
        Vector2 net = drive.Net;
        if (UsesSpeedModifier(BoatSpeedModifiers.BowWaveResistance))
        {
            float resistance = BoatDrive.BowWaveResistance(AheadThroughWaterSpeed, _buoyancy.BowWaveLoad, Mass)
                * (1f - handling.DragReliefFraction);
            net -= forward * resistance;
        }
        if (handling.ForwardAccelerationMps2 != 0f)
            net += forward * (handling.ForwardAccelerationMps2 * _buoyancy.BaseMass);
        if (handling.DragReliefFraction > 0f && AheadThroughWaterSpeed > 0.5f)
        {
            // Quartering cleanly or riding a wave back sheds a share of forward hull drag.
            float forwardDrag = Mathf.Max(0f, (drive.Thrust - drive.Net).Dot(forward));
            net += forward * (forwardDrag * handling.DragReliefFraction * 0.35f);
        }
        return drive with { Net = net };
    }

    private (Vector2 Travel, float Turn) ConstrainSweep(Transform3D pose, float yaw, Vector2 travel, float turn,
        float delta, out bool grounded)
    {
        grounded = false;
        travel = LimitAnchorTravel(Xz(pose.Origin), travel, delta);
        if (travel.IsZeroApprox() && Mathf.IsZeroApprox(turn)) return (travel, turn);
        // Soundings rotate about the mass center, which stays steady as the bow pitches.
        Vector2 center = Xz(pose * _buoyancy.CenterOfMass);
        float safe = ClearanceFraction(center, yaw, travel, turn, delta, out grounded);
        return (travel * safe, turn * safe);
    }

    private Vector2 LimitAnchorTravel(Vector2 start, Vector2 travel, float delta)
    {
        if (Mooring != BoatMooring.Anchored) return travel;
        var reach = start - AnchorXZ + travel;
        if (reach.LengthSquared() <= AnchorLength * AnchorLength) return travel;
        // The sweep converts correction distance to force using mass / dt². Bound line tension as well as travel.
        float correctionLimit = Mathf.Min(MaximumAnchorCorrectionSpeed, MaximumAnchorCorrectionAcceleration * delta) * delta;
        return travel + (reach.LimitLength(AnchorLength) - reach).LimitLength(correctionLimit);
    }

    private float YawResponse(Basis basis, float retention, float delta)
    {
        var localUp = basis.Transposed() * Vector3.Up;
        float inverseYawInertia = localUp.Dot(localUp / Inertia);
        return inverseYawInertia * retention * delta * delta;
    }

    private Vector3 DriveMoments(Transform3D pose, BoatDriveForces drive, Vector2 constraint)
    {
        Vector3 propulsion = ToWorld(DeliveredForce(drive.Thrust, constraint));
        Vector3 side = ToWorld(DeliveredForce(drive.SideGrip, constraint));
        return _propeller.ThrustMoment(propulsion, pose, _buoyancy.CenterOfMass)
            + BoatHydrodynamicMoments.FromSideGrip(pose.Basis.Y, side);
    }

    private static Vector2 DeliveredForce(Vector2 requested, Vector2 constraint)
    {
        if (requested.IsZeroApprox()) return Vector2.Zero;
        float delivery = 1f + constraint.Dot(requested) / requested.LengthSquared();
        return requested * Mathf.Clamp(delivery, 0f, 1f);
    }

    private float ClearanceFraction(Vector2 center, float yaw, Vector2 travel, float turn, float delta, out bool grounded)
    {
        grounded = false;
        // On a falling tide we may already touch bottom. Increasing depth must still be reachable.
        float limit = Mathf.Min(DraftWithClearance, ShallowestDepth(center, BoatDrive.Forward(yaw)));
        float radius = _hullSoundingRadius + Xz(_buoyancy.CenterOfMass).Length();
        float sweptDistance = travel.Length() + Mathf.Abs(turn) * radius;
        int steps = Mathf.CeilToInt(Mathf.Clamp(sweptDistance / SoundingStrideMeters, 1f, MaxSoundingSteps));
        float safe = 0f;
        for (int step = 1; step <= steps; step++)
        {
            float next = step / (float)steps;
            if (ShallowestDepth(center + travel * next, BoatDrive.Forward(yaw + turn * next)) < limit)
            {
                var (clear, blocked) = LastClearFraction(center, yaw, travel, turn, limit, safe, next);
                grounded = UsesSpeedModifier(BoatSpeedModifiers.EngineFaults) && IsSevereHazardGrounding(
                    center + travel * blocked, BoatDrive.Forward(yaw + turn * blocked), limit, (1f - clear) * (travel.Length() / delta));
                return clear;
            }
            safe = next;
        }
        return safe;
    }

    private (float Clear, float Blocked) LastClearFraction(Vector2 center, float yaw, Vector2 travel, float turn, float limit,
        float safe, float blocked)
    {
        for (int step = 0; step < ClearanceSearchSteps; step++)
        {
            float halfway = (safe + blocked) * 0.5f;
            if (ShallowestDepth(center + travel * halfway, BoatDrive.Forward(yaw + turn * halfway)) >= limit) safe = halfway;
            else blocked = halfway;
        }
        return (safe, blocked);
    }

    private float ShallowestDepth(Vector2 hullCenter, Vector2 forward)
    {
        Vector2 across = BoatDrive.Across(forward);
        float shallowest = float.PositiveInfinity;
        foreach (var local in _soundingPoints)
            shallowest = Mathf.Min(shallowest, SoundingDepth(SoundingPoint(hullCenter, forward, across, local)));
        return shallowest;
    }

    private Vector2 SoundingPoint(Vector2 hullCenter, Vector2 forward, Vector2 across, Vector2 local)
    {
        Vector2 center = Xz(_buoyancy.CenterOfMass);
        return hullCenter + across * (local.X - center.X) - forward * (local.Y - center.Y);
    }

    internal bool SupportsDeckStance(Vector3 point) => DeckProfile.SupportsStance(GlobalTransform.AffineInverse() * point);

    internal void BindAudio(ImmersionAudio audio) => _feedback.BindAudio(audio);

    internal KeeperHandContact HelmContact(KeeperHand hand) => _feedback.HelmContact(hand);

    public bool TryAnchor()
    {
        if (Mooring == BoatMooring.Tied) return false;
        SetAnchor(Mooring != BoatMooring.Anchored);
        return true;
    }

    internal void SetAnchor(bool lower)
    {
        if (!lower)
        {
            Release();
            return;
        }
        var at = Xz(GlobalPosition);
        float scope = Mathf.SmoothStep(ShallowShelterDepth, FullScopeDepth, SoundingDepth(at));
        AnchorXZ = at;
        AnchorLength = Mathf.Lerp(ShelteredAnchorSwing, OpenWaterAnchorSwing, scope);
        Mooring = BoatMooring.Anchored;
    }

    private float SoundingDepth(Vector2 at)
    {
        var sound = _soundDepth ?? throw new InvalidOperationException("Configure the boat with the shared water sampler before sailing.");
        float depth = sound(at);
        if (!float.IsFinite(depth)) throw new InvalidOperationException($"The boat requires a finite sounding at {at}.");
        return depth;
    }

    public void Tie(Vector3 position, float yaw) =>
        Place(position, yaw, Vector2.Zero, BoatMooring.Tied, Xz(position), 0f);

    public void Release()
    {
        Mooring = BoatMooring.Free;
        AnchorXZ = Vector2.Zero;
        AnchorLength = 0f;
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
        if (!Enum.IsDefined(mooring)) throw new ArgumentOutOfRangeException(nameof(mooring));
        if (!float.IsFinite(anchorLength) || anchorLength < 0f || (mooring == BoatMooring.Anchored && anchorLength == 0f))
            throw new ArgumentOutOfRangeException(nameof(anchorLength));
        if (!IsNodeReady()) throw new InvalidOperationException("Add the boat to the world before placing it.");
        Mooring = mooring;
        AnchorXZ = mooring == BoatMooring.Free ? Vector2.Zero : anchor;
        AnchorLength = mooring == BoatMooring.Anchored ? anchorLength : 0f;
        SetPositionHold(mooring == BoatMooring.Tied);
        MoveHull(pose);
        LinearVelocity = mooring == BoatMooring.Tied ? Vector3.Zero : linear;
        AngularVelocity = mooring == BoatMooring.Tied ? Vector3.Zero : angular;
        _remoteElapsed = RemoteStepSeconds;
        _buoyancy.ResetWavePrediction();
        _propeller.Reset();
        _planing.Reset();
        ResetOffshorePlacement();
        ResetHandlingModifiers();
        ThroughWaterSpeed = AheadThroughWaterSpeed = ShaftLoad = 0f;
        WakeInput = default;
        PlacementSerial++;
        ResetHelm();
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
        _buoyancy.RebaseWavePrediction(Xz(shift));
        RebaseOffshoreImpacts(shift);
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
