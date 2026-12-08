using Godot;
using System;

public partial class KeeperBody : Node3D
{
    internal const int HiddenFromPatrolLensLayer = 18;
    private const int WorldLayer = 1;
    private readonly KeeperHandMotion _motion = new();
    private Skeleton3D _rig;
    private MeshInstance3D _uniform, _leftGlove, _rightGlove;
    private KeeperHands _hands;
    private KeeperArmModifier _modifier;
    private KeeperArmTrack _left, _right;
    private KeeperMotionRig _motionRig;
    private KeeperLocomotionAnimation _locomotion;
    private KeeperUpperBodyAnimation _upper;
    private readonly KeeperBodyLayers _layers = new();
    private readonly KeeperSalvagePickup _salvage = new();
    private bool _layerReset = true;
    private PatrolPlayer _player;
    private KeeperBodySample _presented, _transferFrom;
    private (KeeperPalmPose Left, KeeperPalmPose Right) _transferPalms;
    private bool _posed, _transferSeeded, _telescopeSeated;

    public override void _EnterTree()
    {
        _player = GetParent<PatrolPlayer>();
        _player.Landed += _motion.Land;
    }

    public override void _Ready()
    {
        _rig = GetNode<Skeleton3D>("Model/Skeleton3D");
        _uniform = _rig.GetNode<MeshInstance3D>("Uniform");
        _leftGlove = _rig.GetNode<MeshInstance3D>("LeftGlove");
        _rightGlove = _rig.GetNode<MeshInstance3D>("RightGlove");
        _hands = GetNode<KeeperHands>("Hands");
        _motionRig = new(_rig);
        _locomotion = new(_player, _motionRig);
        _upper = new(_player, _hands, _locomotion);
        _modifier = new() { Name = "HandIK", Hands = _hands };
        _rig.AddChild(_modifier);
        _left = new(this, _player, KeeperHand.Left, _modifier);
        _right = new(this, _player, KeeperHand.Right, _modifier);
        GetNode<Camera3D>("../Lens").SetCullMaskValue(HiddenFromPatrolLensLayer, false);
    }

    internal void SetTelescopeSeated(bool seated)
    {
        if (_telescopeSeated == seated) return;
        _telescopeSeated = seated;
        // The optical view starts at the objective. Sleeves and gloves behind it still draw in other views.
        SetPatrolVisibility(_uniform, !seated);
        SetPatrolVisibility(_leftGlove, !seated);
        SetPatrolVisibility(_rightGlove, !seated);
    }

    private static void SetPatrolVisibility(MeshInstance3D mesh, bool visible)
    {
        mesh.SetLayerMaskValue(WorldLayer, visible);
        mesh.SetLayerMaskValue(HiddenFromPatrolLensLayer, !visible);
    }

    internal static int RequireBone(Skeleton3D rig, string name)
    {
        int index = rig.FindBone(name);
        return index >= 0 ? index : throw new InvalidOperationException($"Keeper rig is missing {name}.");
    }

    public override void _ExitTree() => _player.Landed -= _motion.Land;

    public override void _PhysicsProcess(double elapsed)
    {
        float dt = (float)elapsed;
        bool reset = _motion.SamplePhysics(_player, dt);
        _layerReset |= reset;
        _locomotion.SamplePhysics(dt, reset, _motion.SupportRelativeVelocity);
        var probes = new KeeperHandSurroundings.PhysicsStep(Engine.GetPhysicsFrames(), GlobalTransform, _player.HandPlacementSerial);
        _left.Sample(_motion, _player, probes, reset, dt);
        _right.Sample(_motion, _player, probes, reset, dt);
    }

    public override void _Process(double elapsed)
    {
        float dt = (float)elapsed;
        _motion.Advance(_player, dt);
        var rigToWorld = _rig.GetGlobalTransformInterpolated();
        PresentHands(dt, rigToWorld.Orthonormalized());
        _player.FitKeeperCollar(_motionRig, rigToWorld);
    }

    internal KeeperHandPoseSource SourceOf(KeeperHand hand) =>
        hand == KeeperHand.Left ? _left.Source : _right.Source;

    internal bool CanReachPalm(KeeperHand hand, KeeperHandContact contact, float tolerance)
    {
        var toRig = _rig.GetGlobalTransformInterpolated().Orthonormalized().AffineInverse();
        return _modifier.CanReachPalm(hand, toRig * contact.WorldPalm, contact.Grip, tolerance);
    }

    internal bool TryFitBenchGrip(KeeperHand hand, KeeperHandContact contact, out float cost)
    {
        var toRig = _rig.GetGlobalTransformInterpolated().Orthonormalized().AffineInverse();
        return _modifier.TryFitBenchGrip(hand, toRig * contact.WorldPalm, contact.Grip, contact.Pose, out cost);
    }

    // Read by regression tests to bound each procedural layer's contribution.
    internal KeeperLayerDelta LayerDelta(KeeperBodyLayerSlot slot) => _layers.Delta(slot);
    internal KeeperHandMotion Signals => _motion;

    internal void ResetRecoveryPose()
    {
        // Both legs inherit the pelvis, so recovery starts from the full bind pose.
        _rig.ResetBonePoses();
        _locomotion.ResetPresentation();
        _layerReset = true;
    }

    internal void PresentSalvagePickup(KeeperHand hand, bool afloat) => _salvage.Begin(hand, afloat);

    internal void CancelSalvagePickup() => _salvage.Cancel();

    internal void CaptureBoatTransfer()
    {
        _transferSeeded = _posed;
        _transferFrom = _presented;
        _transferPalms = _modifier.Palms;
    }

    private void PresentHands(float dt, Transform3D toWorld)
    {
        bool immersed = !_player.Piloting && _player.CurrentMedium != SurveyWalker.Medium.Land;
        var left = Contact(KeeperHand.Left, immersed);
        var right = Contact(KeeperHand.Right, immersed);
        bool bothBusy = HandsCommitted(immersed);
        _hands.SetImmersed(immersed);
        _hands.StepCarry(dt, bothBusy || ReservesHand(KeeperHand.Left, left), bothBusy || ReservesHand(KeeperHand.Right, right));
        var leftHook = AvailableHook(KeeperHand.Left, left, bothBusy);
        var rightHook = AvailableHook(KeeperHand.Right, right, bothBusy);
        var toRig = toWorld.AffineInverse();
        var neutral = KeeperCarryNeutral.Sample(_hands, _motion);
        var body = SampleBody(neutral, toRig, dt);
        bool open = !bothBusy && _locomotion.Mode == KeeperBaseMotion.Ground && !_player.InspectingHooks;
        float contact = bothBusy ? 0 : (right.HasValue ? 1f : 0) - (left.HasValue ? 1f : 0);
        var frame = _upper.Layer(body.Frame, neutral, _motion, open && !left.HasValue && !leftHook.HasValue,
            open && !right.HasValue && !rightHook.HasValue, contact, dt);
        bool transferring = _transferSeeded && _player.PresentingBoatTransfer;
        var applied = body with { Frame = frame };
        PresentBody(transferring ? TransferBody(applied, toRig) : applied);
        bool leftShields = CanShield(KeeperHand.Left, left, leftHook, bothBusy);
        bool rightShields = !leftShields && CanShield(KeeperHand.Right, right, rightHook, bothBusy);
        var a = new Intent(left, leftHook, leftShields, _upper.Arm(KeeperHand.Left, frame, neutral, _motion));
        var b = new Intent(right, rightHook, rightShields, _upper.Arm(KeeperHand.Right, frame, neutral, _motion));
        var pair = SolvePair(dt, a, b, bothBusy, toWorld, toRig);
        pair = transferring ? TransferArms(pair, toRig) : _salvage.Advance(pair, dt);
        PresentArms(pair.Left, pair.Right, toWorld.Basis, dt);
        UpdateLanternEnvironment();
    }

    private bool ReservesHand(KeeperHand hand, KeeperHandContact? contact) =>
        contact.HasValue && !_player.HandActions.RetainsHeldItem(hand);

    private void UpdateLanternEnvironment()
    {
        var lantern = _hands.FindActiveLantern(out var heldHand);
        if (lantern == null) return;
        float lift = heldHand is { } hand ? _upper.LanternLiftWeight(hand) : 0f;
        var air = _motion.Exposure;
        lantern.SetEnvironment(lift, air.WindSpeed, air.GustLoad, air.Rain, air.Sheltered,
            _player.StationDaylight, _player.ReducedFlashes || _player.Comfort.ReducedMotion);
    }

    private bool HandsCommitted(bool immersed) => immersed || _player.Piloting || _player.PresentingBoatTransfer ||
        _player.CurrentMovement == PatrolPlayer.Movement.Climbing;

    private KeeperBodySample SampleBody(KeeperCarryNeutral neutral, Transform3D toRig, float dt)
    {
        var body = _locomotion.Sample(_motion, neutral.Radio, neutral.Lantern, toRig, dt);
        var frame = _layers.Apply(body.Frame, new(_player, _motion, _locomotion, toRig, _layerReset, dt));
        _layerReset = false;
        return body with { Frame = frame };
    }

    private void PresentBody(KeeperBodySample sample)
    {
        _presented = sample;
        _posed = true;
        _motionRig.Apply(sample.Frame, sample.Left, sample.Right);
    }

    private KeeperBodySample TransferBody(KeeperBodySample goal, Transform3D toRig)
    {
        ref readonly var transfer = ref _player.BoatTransfer;
        float phase = transfer.Progress((float)Engine.GetPhysicsInterpolationFraction());
        var deck = toRig * transfer.Boat.GetGlobalTransformInterpolated();
        var gait = transfer.Gait(phase);
        var frame = _transferFrom.Frame.Blend(goal.Frame, transfer.PoseBlend(phase));
        frame = AddTransferGait(frame, gait);
        bool seated = transfer.Action == KeeperBoatAction.SitAtHelm;
        var left = transfer.Foot(KeeperHand.Left, phase, _transferFrom.Left,
            seated ? goal.Left : _motionRig.PlaceFoot(KeeperHand.Left, default), _motionRig.StandPoint(KeeperHand.Left), deck);
        var right = transfer.Foot(KeeperHand.Right, phase, _transferFrom.Right,
            seated ? goal.Right : _motionRig.PlaceFoot(KeeperHand.Right, default), _motionRig.StandPoint(KeeperHand.Right), deck);
        return new(frame, left, right);
    }

    private static KeeperMotionFrame AddTransferGait(KeeperMotionFrame frame, Vector2 gait)
    {
        const float PelvisSway = .022f, StepDip = .028f, ChestCounterRoll = .045f;
        return frame with
        {
            PelvisOffset = frame.PelvisOffset + new Vector3(gait.X * PelvisSway, -gait.Y * StepDip, 0f),
            ChestAngles = frame.ChestAngles + Vector3.Back * (gait.X * ChestCounterRoll),
        };
    }

    private (KeeperPalmPose Left, KeeperPalmPose Right) TransferArms(
        (KeeperPalmPose Left, KeeperPalmPose Right) goal, Transform3D toRig)
    {
        ref readonly var transfer = ref _player.BoatTransfer;
        float phase = transfer.Progress((float)Engine.GetPhysicsInterpolationFraction());
        var deck = toRig * transfer.Boat.GetGlobalTransformInterpolated();
        float reach = Mathf.SmoothStep(.04f, .98f, phase);
        float brace = transfer.BraceWeight(phase);
        return (TransferPalm(KeeperHand.Left, _transferPalms.Left, goal.Left, reach, deck, transfer.Brace(KeeperHand.Left), brace),
            TransferPalm(KeeperHand.Right, _transferPalms.Right, goal.Right, reach, deck, transfer.Brace(KeeperHand.Right), brace));
    }

    private KeeperPalmPose TransferPalm(KeeperHand hand, KeeperPalmPose start, KeeperPalmPose goal, float reach,
        Transform3D deck, KeeperHandContact? brace, float braceWeight)
    {
        const float WristClearance = .035f;
        var palm = start.Palm.InterpolateWith(goal.Palm, reach);
        palm.Origin.Y += WristClearance * 4f * reach * (1f - reach);
        var grip = reach < .12f ? start.Grip : reach > .72f ? goal.Grip : KeeperGrip.Relaxed;
        var pose = goal with { Palm = palm, Grip = grip };
        if (brace is not { } support || braceWeight <= 0f) return pose;
        float side = hand == KeeperHand.Left ? -1f : 1f;
        var shoulder = new Vector3(.19f * side, 1.39f + _presented.Frame.PelvisOffset.Y, .105f);
        var target = deck * support.WorldPalm;
        float weight = braceWeight * (1f - Mathf.SmoothStep(.54f, .66f, shoulder.DistanceTo(target.Origin)));
        return pose with
        {
            Palm = palm.InterpolateWith(target, weight),
            Grip = weight > .62f ? support.Grip : pose.Grip,
            Radius = weight > .62f ? support.Radius : pose.Radius,
        };
    }

    private KeeperEquipmentPose? AvailableHook(KeeperHand hand, KeeperHandContact? contact, bool busy) =>
        busy || contact.HasValue ? null : _player.InspectHand(hand);

    private bool CanShield(KeeperHand hand, KeeperHandContact? contact, KeeperEquipmentPose? hook, bool bothBusy) =>
        _motion.Shield && !bothBusy && !contact.HasValue && !hook.HasValue && _hands.GetHeld(hand) == null;

    private void PresentArms(KeeperPalmPose left, KeeperPalmPose right, Basis toWorld, float dt)
    {
        var leftBasis = left.FollowHeldSwing ? toWorld * left.Palm.Basis : (Basis?)null;
        var rightBasis = right.FollowHeldSwing ? toWorld * right.Palm.Basis : (Basis?)null;
        _hands.AdvanceDynamics(PivotAcceleration(_left, left), PivotAcceleration(_right, right),
            _motion.Wind, dt, leftBasis, rightBasis);
        _modifier.Present(_hands.SeatAnimatedGrip(KeeperHand.Left, left), _hands.SeatAnimatedGrip(KeeperHand.Right, right), dt);
    }

    private Vector3 PivotAcceleration(KeeperArmTrack arm, KeeperPalmPose pose)
    {
        const float WristAccelerationLimit = 3.6f;
        var acceleration = _motion.Acceleration + arm.PivotAcceleration;
        return pose.FollowHeldSwing ? acceleration.LimitLength(WristAccelerationLimit) : acceleration;
    }

    private readonly record struct Intent(KeeperHandContact? Contact, KeeperEquipmentPose? Hook, bool Shield,
        KeeperArmPerformance Performance);

    private (KeeperPalmPose Left, KeeperPalmPose Right) SolvePair(float dt, Intent leftIntent, Intent rightIntent,
        bool bothBusy, Transform3D toWorld, Transform3D toRig)
    {
        var leftContact = leftIntent.Contact;
        var rightContact = rightIntent.Contact;
        bool reserved = bothBusy || leftIntent.Hook.HasValue || rightIntent.Hook.HasValue;
        bool leftSupports = Support(KeeperHand.Left, ref leftContact, rightContact, reserved);
        if (leftSupports)
        {
            var right = AdvanceArm(_right, rightIntent, false, toRig, dt);
            leftContact = FollowPrimary(KeeperHand.Right, right, leftContact.Value, toWorld);
            return (AdvanceArm(_left, leftIntent with { Contact = leftContact, Shield = false }, true, toRig, dt), right);
        }
        var primary = AdvanceArm(_left, leftIntent, false, toRig, dt);
        bool rightSupports = Support(KeeperHand.Right, ref rightContact, leftContact, reserved);
        if (rightSupports) rightContact = FollowPrimary(KeeperHand.Left, primary, rightContact.Value, toWorld);
        return (primary, AdvanceArm(_right, rightIntent with { Contact = rightContact }, rightSupports, toRig, dt));
    }

    private KeeperPalmPose AdvanceArm(KeeperArmTrack arm, Intent intent, bool support, Transform3D toRig, float dt) =>
        arm.Advance(_motion, _hands, intent.Performance, toRig, intent.Contact, intent.Hook, support, intent.Shield, dt);

    private KeeperHandContact? Contact(KeeperHand hand, bool immersed)
    {
        if (immersed && !_player.IsClimbing) { _player.HandActions.Release(hand); return null; }
        if (_player.TryGetDeviceHand(hand, out var contact))
        {
            _player.HandActions.Release(hand);
            return contact;
        }
        return _player.HandActions.Sample(_player, hand, out contact) ? contact : null;
    }

    private bool Support(KeeperHand hand, ref KeeperHandContact? contact, KeeperHandContact? primary, bool immersed)
    {
        if (immersed || contact.HasValue || primary.HasValue || _hands.GetHeld(hand) != null) return false;
        var other = hand == KeeperHand.Left ? KeeperHand.Right : KeeperHand.Left;
        var item = _hands.GetHeld(other);
        if (item == null || _hands.TryGetTransfer(other, out _, out _) || !item.TryGetSupportGrip(hand, out var support)) return false;
        contact = new(support, KeeperGrip.Cylinder, item.Profile.GripRadius, 0);
        return true;
    }

    private KeeperHandContact FollowPrimary(KeeperHand hand, KeeperPalmPose primary, KeeperHandContact contact, Transform3D toWorld)
    {
        var socket = _hands.GetHeld(hand).GetParent<Node3D>().GetGlobalTransformInterpolated();
        return contact with { WorldPalm = toWorld * primary.Palm * socket.AffineInverse() * contact.WorldPalm };
    }

}
