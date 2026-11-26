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
    public Marker3D Ladder { get; private set; }
    public IslandBearingReceiver BearingReceiver { get; private set; }

    private const float RemoteStepSeconds = 0.5f;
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
    private Vector3[] _drySections;
    private Vector2[] _soundingPoints;
    private float _hullSoundingRadius;
    private BoatBuoyancy _buoyancy;
    private BoatFeedback _feedback;
    private BoatBreakingSpray _breakingSpray;
    private float _remoteElapsed = RemoteStepSeconds;
    private BoatWater _remoteWater;
    private bool _holdingPosition;

    public override void _Ready()
    {
        _drySections = GetMeta("dry_sections").AsVector3Array();
        if (_drySections.Length < 2) throw new InvalidOperationException("The launch needs dry sections from bow to stern.");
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
        Ladder = GetNode<Marker3D>("Deck/Ladder");
        BearingReceiver = GetNode<IslandBearingReceiver>("Deck/IslandBearingReceiver");
    }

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

    public void Step(float delta, Vector2 drive, bool nearby, bool holdPosition = false)
    {
        if (!float.IsFinite(delta) || delta <= 0f) throw new ArgumentOutOfRangeException(nameof(delta));
        if (!drive.IsFinite()) throw new ArgumentOutOfRangeException(nameof(drive));
        if (_sample == null) throw new InvalidOperationException("Configure the boat with the shared water sampler before sailing.");
        var pose = GlobalTransform;
        var at = Xz(pose.Origin);
        var linear = LinearVelocity;
        var angular = AngularVelocity;
        SetPositionHold(holdPosition || Mooring == BoatMooring.Tied);
        UpdateRemoteWater(at, delta, nearby);
        var (force, torque) = _buoyancy.Evaluate(pose, linear, angular, _surfaceHeight, nearby ? null : _remoteWater.Height, delta);
        var helm = nearby && !holdPosition ? drive.Clamp(-Vector2.One, Vector2.One) : Vector2.Zero;
        var input = Mooring == BoatMooring.Free ? helm : Vector2.Zero;
        if (!_holdingPosition)
        {
            var water = nearby ? Sample(at) : _remoteWater;
            float yaw = pose.Basis.GetEuler().Y;
            var (thrust, rudder) = Navigate(at, yaw, Xz(linear), angular.Y, input, water, delta);
            force += thrust;
            torque += rudder;
            _breakingSpray.Present(pose, linear, water.Flow, water.Wind, _spraySurfaceHeight, delta, nearby);
        }
        else _breakingSpray.Present(pose, Vector3.Zero, Vector2.Zero, Vector2.Zero, _spraySurfaceHeight, delta, nearby);
        ApplyCentralForce(force);
        ApplyTorque(torque);
        if (nearby) _feedback.Present(Xz(linear).Length(), input.Y, helm.X, delta);
        else _feedback.Quiet();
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

    private (Vector3 Thrust, Vector3 Rudder) Navigate(Vector2 start, float yaw, Vector2 velocity, float yawRate,
        Vector2 input, BoatWater water, float delta)
    {
        Vector2 drift = BoatDrive.Drift(water);
        Vector2 forward = BoatDrive.Forward(yaw);
        Vector2 target = BoatDrive.Advance(velocity, forward, drift, input.Y, delta);
        Vector2 motion = target * delta;
        if (Mooring == BoatMooring.Anchored)
        {
            var fromAnchor = start - AnchorXZ;
            var reach = fromAnchor + motion;
            if (reach.LengthSquared() > AnchorLength * AnchorLength) motion = reach.LimitLength(AnchorLength) - fromAnchor;
        }
        bool sounding = water.Depth < DeepWaterSoundingMeters;
        if (sounding) motion = ClipToDepth(start, motion, forward);
        var thrust = ToWorld(motion / delta - velocity) * (Mass / delta);
        float turn = BoatDrive.Turn(yaw, target, drift, input, delta);
        if (sounding && !Mathf.IsEqualApprox(yaw, turn) &&
            ShallowestDepth(start, BoatDrive.Forward(turn)) < Mathf.Min(DraftWithClearance, ShallowestDepth(start, forward)))
            turn = yaw;
        float desiredYawRate = Mathf.AngleDifference(yaw, turn) / delta;
        float rudderMoment = (desiredYawRate - yawRate) * RudderResponse * _buoyancy.YawInertia;
        var rudder = Vector3.Up * rudderMoment;
        return (thrust, rudder);
    }

    private Vector2 ClipToDepth(Vector2 from, Vector2 travel, Vector2 forward)
    {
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
        return travel * safe;
    }

    private float ShallowestDepth(Vector2 at, Vector2 forward)
    {
        Vector2 across = BoatDrive.Across(forward);
        float shallowest = float.PositiveInfinity;
        foreach (var local in _soundingPoints)
        {
            float depth = _soundDepth(at + across * local.X - forward * local.Y);
            if (!float.IsFinite(depth)) throw new InvalidOperationException("Hull soundings must be finite.");
            shallowest = Mathf.Min(shallowest, depth);
        }
        return shallowest;
    }

    internal bool SheltersFromWaves(Vector3 point, bool interpolated)
    {
        var pose = interpolated ? GetGlobalTransformInterpolated() : GlobalTransform;
        Vector3 local = pose.AffineInverse() * point;
        if (local.Z < _drySections[0].Z || local.Z > _drySections[^1].Z) return false;
        const float FootContactAllowance = 0.06f;
        for (int i = 1; i < _drySections.Length; i++)
        {
            Vector3 a = _drySections[i - 1], b = _drySections[i];
            if (local.Z > b.Z || a.Z == b.Z) continue;
            Vector3 section = a.Lerp(b, (local.Z - a.Z) / (b.Z - a.Z));
            return Mathf.Abs(local.X) <= section.X && local.Y >= section.Y - FootContactAllowance;
        }
        throw new InvalidOperationException("The baked dry sections must cover the length of the hull.");
    }

    public bool TryAnchor()
    {
        if (Mooring == BoatMooring.Tied) return false;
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
    }

    public void Halt()
    {
        LinearVelocity = Vector3.Up * LinearVelocity.Y;
        AngularVelocity = AngularVelocity with { Y = 0f };
    }

    internal void SetOverwash(BoatOverwash contact) => _breakingSpray.SetOverwash(contact);

    public void Place(Vector3 position, float yaw, Vector2 velocity, BoatMooring mooring, Vector2 anchor, float anchorLength)
    {
        if (!position.IsFinite() || !float.IsFinite(yaw) || !velocity.IsFinite() || !anchor.IsFinite())
            throw new ArgumentException("Boat pose and velocity must be finite.");
        if (!Enum.IsDefined(mooring)) throw new ArgumentOutOfRangeException(nameof(mooring));
        if (!float.IsFinite(anchorLength) || anchorLength < 0f || (mooring == BoatMooring.Anchored && anchorLength == 0f))
            throw new ArgumentOutOfRangeException(nameof(anchorLength));
        if (!IsNodeReady()) throw new InvalidOperationException("Add the boat to the world before placing it.");
        Mooring = mooring;
        AnchorXZ = mooring == BoatMooring.Free ? Vector2.Zero : anchor;
        AnchorLength = mooring == BoatMooring.Anchored ? anchorLength : 0f;
        SetPositionHold(mooring == BoatMooring.Tied);
        MoveHull(new Transform3D(new Basis(Vector3.Up, yaw), position));
        LinearVelocity = mooring == BoatMooring.Tied ? Vector3.Zero : ToWorld(velocity);
        AngularVelocity = Vector3.Zero;
        _remoteElapsed = RemoteStepSeconds;
        _buoyancy.ResetWavePrediction();
        _feedback.Relocate();
        _breakingSpray.Reset();
    }

    public void Rebase(Vector3 shift)
    {
        if (!shift.IsFinite()) throw new ArgumentOutOfRangeException(nameof(shift));
        var pose = GlobalTransform;
        pose.Origin += shift;
        MoveHull(pose);
        if (Mooring != BoatMooring.Free) AnchorXZ += Xz(shift);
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
