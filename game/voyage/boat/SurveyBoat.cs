using Godot;
using System;

public partial class SurveyBoat : Node3D
{
    public Vector2 VelocityXZ { get; private set; }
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
    private const float PropellerReach = 3.70f;
    private static readonly Vector2[] SoundingPoints = [
        new(0, -3.08f), new(-0.80f, -2.16f), new(0.80f, -2.16f),
        new(-0.98f, 0.35f), Vector2.Zero, new(0.98f, 0.35f),
        new(-0.90f, 2.77f), new(0.90f, 2.77f), new(0, PropellerReach),
    ];
    private const float ContactMargin = 0.015f;
    private const float MaximumAnchorDepth = 16f;
    private const float MinimumAnchorScope = 3f;
    private const float AnchorScopeRatio = 1.8f;
    private const float MaximumAnchoringSpeed = 0.7f;

    private readonly KinematicCollision3D _contact = new();
    private Func<Vector2, BoatWater> _sample;
    private Func<Vector2, float> _soundDepth;
    private AnimatableBody3D _deck;
    private Vector3[] _drySections;
    private BoatFeedback _feedback;
    private float _remoteElapsed;
    private float _pitch;
    private float _roll;

    public override void _Ready()
    {
        _deck = GetNode<AnimatableBody3D>("Deck");
        _drySections = _deck.GetMeta("dry_sections").AsVector3Array();
        if (_drySections.Length < 2) throw new InvalidOperationException("The launch needs dry sections from bow to stern.");
        _feedback = _deck.GetNode<BoatFeedback>("Feedback");
        Seat = _deck.GetNode<Marker3D>("Seat");
        DeckExit = _deck.GetNode<Marker3D>("DeckExit");
        Ladder = _deck.GetNode<Marker3D>("Ladder");
        BearingReceiver = _deck.GetNode<IslandBearingReceiver>("IslandBearingReceiver");
    }

    public void Configure(Func<Vector2, BoatWater> sample, Func<Vector2, float> soundDepth = null)
    {
        ArgumentNullException.ThrowIfNull(sample);
        if (_sample != null) throw new InvalidOperationException("The boat already has a water sampler.");
        _sample = sample;
        _soundDepth = soundDepth ?? (at => Sample(at).Depth);
    }

    public void Step(float delta, Vector2 drive, bool nearby)
    {
        if (!float.IsFinite(delta) || delta <= 0f) throw new ArgumentOutOfRangeException(nameof(delta));
        if (!drive.IsFinite()) throw new ArgumentOutOfRangeException(nameof(drive));
        if (!nearby)
        {
            AdvanceRemote(delta);
            return;
        }
        if (_remoteElapsed > 0f)
        {
            Integrate(_remoteElapsed, Vector2.Zero, false);
            _remoteElapsed = 0f;
        }
        Integrate(delta, drive.Clamp(-Vector2.One, Vector2.One), true);
    }

    private void AdvanceRemote(float delta)
    {
        _feedback.Quiet();
        if (Mooring != BoatMooring.Free)
        {
            _remoteElapsed = 0f;
            return;
        }
        _remoteElapsed += delta;
        if (_remoteElapsed < RemoteStepSeconds) return;
        Integrate(_remoteElapsed, Vector2.Zero, false);
        _remoteElapsed = 0f;
    }

    private void Integrate(float delta, Vector2 drive, bool nearby)
    {
        Vector3 start = GlobalPosition;
        float yaw = GlobalRotation.Y;
        var water = Sample(Xz(start));
        if (Mooring != BoatMooring.Tied)
            (start, yaw) = Navigate(start, yaw, drive, water, delta);
        var pose = FloatAgainstShore(start, yaw, BuildPose(start, yaw, water, nearby, delta));
        GlobalTransform = new Transform3D(new Basis(Vector3.Up, yaw), pose.Origin);
        _deck.GlobalTransform = pose;
        if (nearby) _feedback.Present(VelocityXZ.Length(), Mooring == BoatMooring.Free ? drive.Y : 0f, drive.X, delta);
    }

    private (Vector3 Position, float Yaw) Navigate(Vector3 start, float yaw, Vector2 input, BoatWater water, float delta)
    {
        if (Mooring == BoatMooring.Anchored) input = Vector2.Zero;
        Vector2 drift = BoatDrive.Drift(water);
        var forward = BoatDrive.Forward(yaw);
        VelocityXZ = BoatDrive.Advance(VelocityXZ, forward, drift, input.Y, delta);
        float requestedYaw = BoatDrive.Turn(yaw, VelocityXZ, drift, input, delta);
        var requested = Xz(start) + VelocityXZ * delta;
        if (Mooring == BoatMooring.Anchored)
            requested = AnchorXZ + (requested - AnchorXZ).LimitLength(AnchorLength);
        bool sounding = water.Depth < DeepWaterSoundingMeters;
        var motion = sounding ? ClipToDepth(Xz(start), requested, forward) : requested - Xz(start);
        var distance = Sweep(start, yaw, ToWorld(motion));
        Vector3 reached = start + distance;
        // Jolt can push a touching hull back out of a quay. That correction carries no momentum.
        var travel = Xz(distance);
        VelocityXZ = travel.Dot(motion) > 0f ? travel.LimitLength(motion.Length()) / delta : Vector2.Zero;
        return (reached, ClearRotation(reached, yaw, requestedYaw, sounding));
    }

    private Vector2 ClipToDepth(Vector2 from, Vector2 to, Vector2 forward)
    {
        var travel = to - from;
        if (travel.IsZeroApprox()) return travel;
        float here = ShallowestDepth(from, forward);
        float limit = Mathf.Min(here, DraftWithClearance);
        if (ShallowestDepth(to, forward) >= limit) return travel;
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
        foreach (var local in SoundingPoints)
        {
            float depth = _soundDepth(at + across * local.X - forward * local.Y);
            if (!float.IsFinite(depth)) throw new InvalidOperationException("Hull soundings must be finite.");
            shallowest = Mathf.Min(shallowest, depth);
        }
        return shallowest;
    }

    private Vector3 Sweep(Vector3 start, float yaw, Vector3 motion)
    {
        if (motion.IsZeroApprox()) return Vector3.Zero;
        var from = PoseAtHeading(start, yaw);
        if (!_deck.TestMove(from, motion, _contact, ContactMargin)) return motion;
        Vector3 reach = _contact.GetTravel();
        var normal = Xz(_contact.GetNormal()).Normalized();
        var remaining = Xz(_contact.GetRemainder());
        var slide = ToWorld(remaining - normal * Mathf.Min(0f, remaining.Dot(normal)));
        from.Origin += reach;
        if (!slide.IsZeroApprox() && _deck.TestMove(from, slide, _contact, ContactMargin))
            slide = _contact.GetTravel();
        return ToWorld(Xz(reach + slide));
    }

    private float ClearRotation(Vector3 at, float current, float target, bool sounding)
    {
        if (Mathf.IsEqualApprox(current, target)) return current;
        if (sounding && ShallowestDepth(Xz(at), BoatDrive.Forward(target)) < Mathf.Min(DraftWithClearance, ShallowestDepth(Xz(at), BoatDrive.Forward(current))))
            return current;
        return IsObstructed(PoseAtHeading(at, target)) ? current : target;
    }

    private Transform3D PoseAtHeading(Vector3 at, float yaw) =>
        new(new Basis(Vector3.Up, Mathf.AngleDifference(GlobalRotation.Y, yaw)) * _deck.GlobalBasis, at);

    private bool IsObstructed(Transform3D pose) =>
        _deck.TestMove(pose, Vector3.Zero, null, ContactMargin, recoveryAsCollision: true);

    private Transform3D FloatAgainstShore(Vector3 start, float yaw, Transform3D target)
    {
        var from = PoseAtHeading(start, yaw);
        Vector3 heave = target.Origin - from.Origin;
        if (!heave.IsZeroApprox() && _deck.TestMove(from, heave, _contact, ContactMargin))
            target.Origin = from.Origin + Vector3.Up * Mathf.Clamp(_contact.GetTravel().Y, Mathf.Min(0f, heave.Y), Mathf.Max(0f, heave.Y));
        from.Origin = target.Origin;
        if (!from.Basis.IsEqualApprox(target.Basis) && IsObstructed(target))
            target.Basis = from.Basis;
        return target;
    }

    internal bool SheltersFromWaves(Vector3 point, bool interpolated)
    {
        var pose = interpolated ? _deck.GetGlobalTransformInterpolated() : _deck.GlobalTransform;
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

    private Transform3D BuildPose(Vector3 position, float yaw, BoatWater water, bool nearby, float delta)
    {
        var attitude = new Vector3(0f, yaw, 0f);
        if (nearby)
        {
            var surface = MeasureSurface(Xz(position), BoatDrive.Forward(yaw));
            position.Y = Mathf.Lerp(position.Y, surface.X, 1f - Mathf.Exp(-HeaveResponse * delta));
            float blend = 1f - Mathf.Exp(-AttitudeResponse * delta);
            _pitch = Mathf.Lerp(_pitch, surface.Y, blend);
            _roll = Mathf.Lerp(_roll, surface.Z, blend);
            attitude.X = _pitch;
            attitude.Z = _roll;
        }
        else position.Y = water.Height;
        return new Transform3D(Basis.FromEuler(attitude), position);
    }

    private const float FloatLengthHalf = 2.42f;
    private const float FloatBeamHalf = 0.95f;
    private const float HeaveResponse = 6.5f;
    private const float AttitudeResponse = 5.0f;
    private const float MaximumPitchDegrees = 11f;
    private const float MaximumRollDegrees = 13f;

    private Vector3 MeasureSurface(Vector2 at, Vector2 forward)
    {
        Vector2 end = forward * FloatLengthHalf;
        Vector2 side = BoatDrive.Across(forward) * FloatBeamHalf;
        float bow = Sample(at + end).Height;
        float stern = Sample(at - end).Height;
        float port = Sample(at - side).Height;
        float starboard = Sample(at + side).Height;
        float pitch = Mathf.Atan2(bow - stern, 2f * FloatLengthHalf);
        float roll = Mathf.Atan2(starboard - port, 2f * FloatBeamHalf);
        return new((bow + stern + port + starboard) * 0.25f,
            LimitAngle(pitch, MaximumPitchDegrees), LimitAngle(roll, MaximumRollDegrees));
    }

    private static float LimitAngle(float radians, float degrees) =>
        Mathf.Clamp(radians, -Mathf.DegToRad(degrees), Mathf.DegToRad(degrees));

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
        float reach = scope + PropellerReach;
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
        VelocityXZ = Vector2.Zero;
        _remoteElapsed = 0f;
    }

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
        VelocityXZ = mooring == BoatMooring.Tied ? Vector2.Zero : velocity;
        _remoteElapsed = _pitch = _roll = 0f;
        var pose = new Transform3D(new Basis(Vector3.Up, yaw), position);
        GlobalTransform = pose;
        TeleportDeck(pose);
        ResetPhysicsInterpolation();
        _feedback.Relocate();
    }

    public void Rebase(Vector3 shift)
    {
        if (!shift.IsFinite()) throw new ArgumentOutOfRangeException(nameof(shift));
        var deckPose = _deck.GlobalTransform;
        GlobalPosition += shift;
        deckPose.Origin += shift;
        TeleportDeck(deckPose);
        if (Mooring != BoatMooring.Free) AnchorXZ += Xz(shift);
        ResetPhysicsInterpolation();
        _feedback.Relocate();
    }

    private void TeleportDeck(Transform3D pose)
    {
        // Jolt derives platform velocity from kinematic transform changes, including origin shifts.
        Rid body = _deck.GetRid();
        PhysicsServer3D.BodySetMode(body, PhysicsServer3D.BodyMode.Static);
        _deck.GlobalTransform = pose;
        _deck.ForceUpdateTransform();
        PhysicsServer3D.BodySetMode(body, PhysicsServer3D.BodyMode.Kinematic);
        _deck.ResetPhysicsInterpolation();
    }

    private BoatWater Sample(Vector2 at)
    {
        if (_sample == null) throw new InvalidOperationException("Configure the boat with the shared water sampler before sailing.");
        var water = _sample(at);
        if (!float.IsFinite(water.Height) || !float.IsFinite(water.Depth) || !water.Flow.IsFinite() || !water.Wind.IsFinite())
            throw new InvalidOperationException($"The boat requires a finite water column and weather at {at}.");
        return water;
    }

    private static Vector2 Xz(Vector3 point) => new(point.X, point.Z);
    private static Vector3 ToWorld(Vector2 point) => new(point.X, 0, point.Y);
}
