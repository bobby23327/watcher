using Godot;
using Move = PatrolPlayer.Movement;

internal sealed class KeeperGroundSteps(PatrolPlayer player, KeeperMotionRig rig)
{
    private const float MovingSpeed = .10f, GatherDistance = .16f, CrouchGatherDistance = .105f;
    private const float GatherTime = .24f, PivotTime = .18f, CrouchPivotTime = .23f;
    private const float WalkingLaunchTime = .225f, SprintLaunchTime = .116f, CrouchLaunchTime = .27f;
    private const float WalkStepTime = .30f, SprintStepTime = .132f, CrouchStepTime = .315f;
    private const float SlowWalkStepTime = .39f, SlowSprintStepTime = .182f, SlowCrouchStepTime = .44f;
    private const float SprintStanceEnd = .545f, CrouchStanceEnd = .655f;
    private const float LastRetarget = .82f, BrakeLeadTime = .065f, CadenceResponse = .72f;
    private const float SprintAttack = 6f, SprintRelease = 4.5f, FullCrouchDrop = .32f;
    private const float PivotAngle = .36f, FullTurnAngle = .85f, TurnResponse = 6f;
    private const float GatherLift = .047f, PivotLift = .059f, PivotArc = .040f;
    private const float FootResetDistance = .50f, MinimumStepTime = .082f;
    private const float WalkSupportReach = .48f, SprintSupportReach = .52f, CrouchSupportReach = .38f;
    private const float BackwardSupportReach = .40f, SteeringTurn = .12f;
    private const float BrakingResponse = 18f, MaximumBraking = 30f;
    private const float BackwardStrideScale = .71f, SideStrideScale = .87f;
    private static readonly BootArc SprintBoot = new(HeelPitch: .11f, HeelSettle: .085f,
        ToeStart: .355f, ToePitch: -.58f, Clearance: .138f, EarlyLift: .27f);
    private static readonly BootArc CrouchBoot = new(HeelPitch: .066f, HeelSettle: .12f,
        ToeStart: .48f, ToePitch: -.205f, Clearance: .045f, EarlyLift: -.10f);

    private enum Step { None, Stride, Gather, Pivot }

    private readonly record struct Plant(Node3D Surface, Transform3D Local)
    {
        internal bool Exists => GodotObject.IsInstanceValid(Surface) && Surface.IsInsideTree() && !Surface.IsQueuedForDeletion();
        internal Transform3D World => (Surface.GlobalTransform * Local).Orthonormalized();
    }

    private readonly record struct FootSample(KeeperFootPose Snapshot, Plant Attachment)
    {
        internal static FootSample At(Plant plant, float pitch) => new(new(plant.World, pitch), plant);

        internal KeeperFootPose Read(float fraction)
        {
            if (!Attachment.Exists) return Snapshot;
            var surface = fraction >= 1 ? Attachment.Surface.GlobalTransform : Attachment.Surface.GetGlobalTransformInterpolated();
            return Snapshot with { Sole = (surface * Attachment.Local).Orthonormalized() };
        }
    }

    private readonly record struct Feet(FootSample Left, FootSample Right)
    {
        internal FootSample For(KeeperHand hand) => hand == KeeperHand.Left ? Left : Right;
    }

    private readonly record struct BootArc(float HeelPitch, float HeelSettle, float ToeStart,
        float ToePitch, float Clearance, float EarlyLift)
    {
        internal float Pitch(float phase, float stanceEnd, float swing)
        {
            if (swing > 0)
                return Mathf.Lerp(ToePitch, HeelPitch, Mathf.SmoothStep(.06f, .88f, swing));
            float heel = HeelPitch * (1 - Mathf.SmoothStep(0, HeelSettle, phase));
            return heel + ToePitch * Mathf.SmoothStep(ToeStart, stanceEnd, phase);
        }

        internal float Lift(float swing) => Clearance * LiftEnvelope(swing) * (1 + EarlyLift * (1 - 2 * swing));
    }

    private Plant _left, _right, _landing;
    private Feet _previous, _current;
    private KeeperHand _swing, _nextStride;
    private Step _step;
    private Vector3 _velocity, _acceleration, _lastRoot;
    private float _elapsed, _duration, _pace, _phase, _backward, _sideways, _speed;
    private bool _driving, _launch;

    internal bool Active { get; private set; }
    internal bool Settled => Active && _step == Step.None && !Moving;
    internal float WalkWeight => Mathf.SmoothStep(0, 1, _pace);
    internal float ClipTime => KeeperWalkAnimation.Duration * _phase;
    internal float Phase => Mathf.Tau * _phase;
    internal Vector3 Travel { get; private set; }
    internal float SprintWeight { get; private set; }
    internal float CrouchWeight { get; private set; }
    internal float Turn { get; private set; }

    private float Speed => _speed;
    private bool Moving => Speed >= MovingSpeed;
    private bool AdaptingStride => SprintWeight > 0 || CrouchWeight > 0 ||
        _backward > .001f || _sideways > .001f || Mathf.Abs(Turn) > SteeringTurn;
    private float Progress => _step == Step.None ? 0 : Mathf.Min(1, _elapsed / _duration);
    private float StanceEnd => Style(KeeperWalkAnimation.StanceEnd, SprintStanceEnd, CrouchStanceEnd) - .022f * _backward;
    private float TargetSpeed => Style(player.WalkingSpeed, player.FastWalkingSpeed, player.GroundProfile.CrouchSpeed);

    internal KeeperFootPose Foot(KeeperHand hand, float fraction) =>
        _previous.For(hand).Read(fraction).Blend(_current.For(hand).Read(fraction), fraction);

    internal void ResetPresentation()
    {
        Active = false;
        ResetGait();
    }

    internal void Sample(float dt, bool reset, Vector3 supportRelativeVelocity)
    {
        bool eligible = !player.Piloting && player.CurrentMedium == SurveyWalker.Medium.Land && player.HasCurrentFloor
            && player.CurrentMovement is Move.Standing or Move.Walking or Move.Sprinting or Move.Crouching;
        if (!eligible) { Active = false; return; }
        var root = player.GlobalPosition;
        if (reset || !Active || !_left.Exists || !_right.Exists || root.DistanceSquaredTo(_lastRoot) > FootResetDistance * FootResetDistance)
        {
            Initialize(root);
            if (!Active) return;
        }
        SampleTravel(supportRelativeVelocity, dt);
        _driving = player.CurrentMovement is Move.Walking or Move.Sprinting or Move.Crouching;
        SampleStyle(dt);
        _lastRoot = root;
        _previous = _current;
        Advance(dt);
        _current = new(Pose(KeeperHand.Left), Pose(KeeperHand.Right));
    }

    private void SampleTravel(Vector3 velocity, float dt)
    {
        var acceleration = ((velocity - _velocity) / dt).LimitLength(MaximumBraking);
        _acceleration = _acceleration.Lerp(acceleration, 1 - Mathf.Exp(-BrakingResponse * dt));
        _velocity = velocity;
        _speed = velocity.Length();
        Travel = player.GlobalBasis.Orthonormalized().Transposed() * velocity;
        _backward = Moving ? Mathf.SmoothStep(0, .85f, Travel.Z / Speed) : 0;
        _sideways = Moving ? Mathf.SmoothStep(.25f, .85f, Mathf.Abs(Travel.X) / Speed) : 0;
    }

    private void SampleStyle(float dt)
    {
        bool sprinting = player.CurrentMovement == Move.Sprinting;
        SprintWeight = Mathf.MoveToward(SprintWeight, sprinting ? 1 : 0, dt * (sprinting ? SprintAttack : SprintRelease));
        CrouchWeight = Mathf.SmoothStep(0, FullCrouchDrop, SurveyWalker.EyeHeight - player.PostureHeight);
        float aim = Mathf.Clamp(Speed / TargetSpeed, 0, 1);
        _pace = Mathf.MoveToward(_pace, aim, dt * (aim >= _pace ? Mathf.Lerp(5f, 8f, SprintWeight) : 3.4f));
        float error = LargerTurn(FacingError(_left), FacingError(_right));
        float turn = Mathf.Sign(error) * Mathf.SmoothStep(PivotAngle * .5f, FullTurnAngle, Mathf.Abs(error));
        Turn = Mathf.MoveToward(Turn, turn, TurnResponse * dt);
    }

    private void Initialize(Vector3 root)
    {
        Active = TryPlant(Neutral(KeeperHand.Left), out _left) && TryPlant(Neutral(KeeperHand.Right), out _right);
        _lastRoot = root;
        ResetGait();
        if (Active) _previous = _current = new(Pose(KeeperHand.Left), Pose(KeeperHand.Right));
    }

    private void ResetGait()
    {
        _velocity = _acceleration = Travel = Vector3.Zero;
        _pace = _speed = _backward = _sideways = 0;
        _phase = .5f;
        _step = Step.None;
        _launch = true;
        _nextStride = KeeperHand.Left;
        SprintWeight = CrouchWeight = Turn = 0;
    }

    private void Advance(float dt)
    {
        if (_step != Step.None && !_landing.Exists) _step = Step.None;
        if (_step != Step.None && !AdvanceStep(dt)) return;
        if (Moving)
        {
            if (_driving) BeginStride();
            return;
        }
        _launch = true;
        BeginRecovery();
    }

    private bool AdvanceStep(float dt)
    {
        if (_step == Step.Stride && AdaptingStride) AdjustStrideDuration(dt);
        _elapsed += dt;
        if (_step == Step.Stride)
            _phase = Mathf.PosMod((_swing == KeeperHand.Left ? .5f : 0) + .5f * Progress, 1);
        if (Progress < LastRetarget) RetargetLanding();
        if (Progress < 1) return false;
        if (_swing == KeeperHand.Left) _left = _landing;
        else _right = _landing;
        if (_step == Step.Stride)
        {
            _nextStride = Other(_swing);
            _launch = false;
        }
        _step = Step.None;
        return true;
    }

    private void AdjustStrideDuration(float dt)
    {
        float nominal = Mathf.MoveToward(_duration, StrideDuration(), CadenceResponse * dt);
        float duration = Moving ? Mathf.Min(nominal, SupportLimitedDuration()) : nominal;
        _elapsed = Progress * duration;
        _duration = duration;
    }

    private void BeginStride()
    {
        _swing = _nextStride;
        _elapsed = 0;
        _duration = StrideDuration();
        if (AdaptingStride) _duration = Mathf.Min(_duration, SupportLimitedDuration());
        if (TryPlant(StrideLanding(), out _landing) || TryPlant(Neutral(_swing), out _landing))
            _step = Step.Stride;
    }

    private float StrideDuration()
    {
        if (_launch) return Style(WalkingLaunchTime, SprintLaunchTime, CrouchLaunchTime);
        float speed = Mathf.Clamp(Speed / TargetSpeed, 0, 1);
        float quick = Style(WalkStepTime, SprintStepTime, CrouchStepTime);
        float slow = Style(SlowWalkStepTime, SlowSprintStepTime, SlowCrouchStepTime);
        float direction = Mathf.Lerp(1, BackwardStrideScale, _backward) * Mathf.Lerp(1, SideStrideScale, _sideways);
        return direction * Mathf.Lerp(slow, quick, speed);
    }

    private float SupportLimitedDuration()
    {
        var hand = Other(_swing);
        var plant = hand == KeeperHand.Left ? _left : _right;
        var separation = (Neutral(hand) - plant.World.Origin).Slide(Vector3.Up);
        var direction = _velocity / Speed;
        float along = separation.Dot(direction);
        float across = separation.Slide(direction).LengthSquared();
        float reach = Style(WalkSupportReach, SprintSupportReach, CrouchSupportReach);
        reach = Mathf.Lerp(reach, Mathf.Min(reach, BackwardSupportReach), _backward);
        float allowance = Mathf.Sqrt(Mathf.Max(0, reach * reach - across)) - along;
        // The next swing follows a brief transfer with both soles in contact.
        float transfer = 2 * (StanceEnd - .5f);
        float untilRelease = 1 - Progress + transfer;
        return Mathf.Max(MinimumStepTime, allowance / (Speed * untilRelease));
    }

    private void RetargetLanding()
    {
        if (_step != Step.Stride && !_driving && _step != Step.Pivot) return;
        var goal = _step == Step.Stride ? StrideLanding() : RecoveryLanding();
        if (TryPlant(goal, out var landing)) _landing = landing;
    }

    private Vector3 StrideLanding()
    {
        var neutral = Neutral(_swing);
        float timeLeft = _duration - _elapsed;
        // Shorten the last stride toward the braking endpoint while the body still has inertia.
        if (!_driving) return neutral + _velocity * Mathf.Min(BrakeLeadTime, timeLeft);
        float advance = timeLeft + _duration * StanceEnd;
        var displacement = AdaptingStride ? ForwardProjection(advance) : _velocity * advance;
        return neutral + displacement - player.GlobalBasis.Z * (rig.StandPoint(_swing).Z * _pace);
    }

    private Vector3 ForwardProjection(float time)
    {
        if (!Moving) return _velocity * time;
        var direction = _velocity / Speed;
        float braking = Mathf.Max(0, -_acceleration.Dot(direction));
        if (braking > 0) time = Mathf.Min(time, Speed / braking);
        return direction * ((Speed - .5f * braking * time) * time);
    }

    private Vector3 RecoveryLanding() =>
        Neutral(_swing) + _velocity * ((1 - Progress) * _duration + BrakeLeadTime);

    private void BeginRecovery()
    {
        float leftTurn = FacingError(_left);
        float rightTurn = FacingError(_right);
        float turn = LargerTurn(leftTurn, rightTurn);
        bool pivot = Mathf.Abs(turn) >= PivotAngle;
        float leftGap = Gap(KeeperHand.Left, _left);
        float rightGap = Gap(KeeperHand.Right, _right);
        float gatherDistance = Mathf.Lerp(GatherDistance, CrouchGatherDistance, CrouchWeight);
        if (!pivot && Mathf.Max(leftGap, rightGap) < gatherDistance * gatherDistance) return;
        _swing = pivot ? PivotFoot(leftTurn, rightTurn) : leftGap > rightGap ? KeeperHand.Left : KeeperHand.Right;
        if (!TryPlant(Neutral(_swing), out _landing)) return;
        _duration = pivot ? Mathf.Lerp(PivotTime, CrouchPivotTime, CrouchWeight) : GatherTime;
        _elapsed = 0;
        _step = pivot ? Step.Pivot : Step.Gather;
    }

    private static KeeperHand PivotFoot(float leftTurn, float rightTurn)
    {
        if (Mathf.Abs(leftTurn) < PivotAngle) return KeeperHand.Right;
        if (Mathf.Abs(rightTurn) < PivotAngle) return KeeperHand.Left;
        return LargerTurn(leftTurn, rightTurn) > 0 ? KeeperHand.Left : KeeperHand.Right;
    }

    private float FacingError(Plant plant) =>
        plant.World.Basis.Z.Slide(Vector3.Up).SignedAngleTo(player.GlobalBasis.Z.Slide(Vector3.Up), Vector3.Up);

    private static float LargerTurn(float left, float right) => Mathf.Abs(left) >= Mathf.Abs(right) ? left : right;

    private float Gap(KeeperHand hand, Plant plant) =>
        (plant.World.Origin - Neutral(hand)).Slide(Vector3.Up).LengthSquared();

    private FootSample Pose(KeeperHand hand)
    {
        var planted = hand == KeeperHand.Left ? _left : _right;
        if (_step == Step.None) return FootSample.At(planted, 0);
        bool swinging = hand == _swing;
        if (_step != Step.Stride) return swinging ? RecoveryPose(planted) : FootSample.At(planted, 0);
        float phase = .5f * (Progress + (swinging ? 1 : 0));
        float stance = StanceEnd;
        float swing = Mathf.Max(0, (phase - stance) / (1 - stance));
        float side = hand == KeeperHand.Left ? -1 : 1;
        var walk = KeeperWalkAnimation.Foot(WalkPhase(phase, stance, swing), side);
        float pitch = Style(walk.Pitch, SprintBoot.Pitch(phase, stance, swing), CrouchBoot.Pitch(phase, stance, swing));
        pitch *= _pace * Mathf.Lerp(1, -.42f, _backward) * Mathf.Lerp(1, .65f, _sideways);
        if (swing <= 0) return FootSample.At(planted, pitch);
        float lift = Style(walk.Offset.Y, SprintBoot.Lift(swing), CrouchBoot.Lift(swing));
        float sweep = side * LiftEnvelope(swing) * Style(0, .020f, .015f);
        float early = Mathf.Max(.42f * SprintWeight, .36f * _backward);
        float travel = swing + early * swing * (1 - swing);
        return SwingPose(planted, travel, lift * Mathf.Lerp(.45f, 1, _pace), pitch, sweep);
    }

    private static float WalkPhase(float phase, float stance, float swing)
    {
        if (phase <= .5f || stance == KeeperWalkAnimation.StanceEnd) return phase;
        return swing > 0 ? Mathf.Lerp(KeeperWalkAnimation.StanceEnd, 1, swing) :
            Mathf.Remap(phase, .5f, stance, .5f, KeeperWalkAnimation.StanceEnd);
    }

    private FootSample RecoveryPose(Plant from)
    {
        float arc = LiftEnvelope(Progress);
        bool pivot = _step == Step.Pivot;
        float side = _swing == KeeperHand.Left ? -1 : 1;
        float lift = Mathf.Lerp(pivot ? PivotLift : GatherLift, .035f, CrouchWeight) * arc;
        return SwingPose(from, Progress, lift, 0, pivot ? side * PivotArc * arc : 0);
    }

    private FootSample SwingPose(Plant from, float progress, float lift, float pitch, float sweep)
    {
        // Slow the swing near takeoff and landing while the tread is close to the surface.
        float square = progress * progress;
        float distance = square * square * (35 + progress * (-84 + progress * (70 - 20 * progress)));
        var sole = from.World.InterpolateWith(_landing.World, distance);
        sole = sole.Translated(Vector3.Up * lift + sole.Basis.X * sweep);
        var attachment = from.Surface == _landing.Surface
            ? new Plant(from.Surface, from.Surface.GlobalTransform.AffineInverse() * sole)
            : default;
        return new(new(sole, pitch), attachment);
    }

    private static float LiftEnvelope(float progress)
    {
        float lift = Mathf.Sin(Mathf.Pi * progress);
        return lift * lift;
    }

    private Vector3 Neutral(KeeperHand hand) => player.GlobalTransform * rig.StandPoint(hand);

    private bool TryPlant(Vector3 sole, out Plant result)
    {
        result = default;
        if (!FootContacts.TryPlant(player, sole, out var ground) || ground.Collider is not Node3D surface) return false;
        var forward = (-player.GlobalBasis.Z).Slide(ground.Normal).Normalized();
        var world = new Transform3D(Basis.LookingAt(forward, ground.Normal), ground.Position);
        result = new(surface, surface.GlobalTransform.AffineInverse() * world);
        return true;
    }

    private float Style(float walk, float sprint, float crouch) =>
        Mathf.Lerp(Mathf.Lerp(walk, sprint, SprintWeight), crouch, CrouchWeight);

    private static KeeperHand Other(KeeperHand hand) => hand == KeeperHand.Left ? KeeperHand.Right : KeeperHand.Left;
}
