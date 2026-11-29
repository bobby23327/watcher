using Godot;
using System;
using Move = PatrolPlayer.Movement;

public partial class KeeperBody : Node3D
{
    private const int HeadLayer = 18;
    private readonly KeeperHandMotion _motion = new();
    private Skeleton3D _rig;
    private KeeperHands _hands;
    private KeeperArmModifier _modifier;
    private KeeperLimb _leftLeg, _rightLeg;
    private KeeperArmTrack _left, _right;
    private KeeperPatrolAnimation _patrol;
    private PatrolPlayer _player;
    private int _pelvis, _chest, _head;

    public override void _EnterTree()
    {
        _player = GetParent<PatrolPlayer>();
        _player.StrideTaken += _motion.Plant;
        _player.Landed += _motion.Land;
    }

    public override void _Ready()
    {
        _rig = GetNode<Skeleton3D>("Model/Skeleton3D");
        _hands = GetNode<KeeperHands>("Hands");
        (_pelvis, _chest, _head) = (RequireBone(_rig,"Pelvis"), RequireBone(_rig,"Chest"), RequireBone(_rig,"Head"));
        _leftLeg = new(_rig, KeeperHand.Left);
        _rightLeg = new(_rig, KeeperHand.Right);
        _patrol = new(_player, _rig, _hands);
        _modifier = new() { Name = "HandIK", Hands = _hands };
        _rig.AddChild(_modifier);
        _left = new(this, _player, KeeperHand.Left, _modifier.RestPalm(KeeperHand.Left));
        _right = new(this, _player, KeeperHand.Right, _modifier.RestPalm(KeeperHand.Right));
        _rig.GetNode<MeshInstance3D>("SouWester").Layers = 1u << (HeadLayer - 1);
        GetNode<Camera3D>("../Lens").SetCullMaskValue(HeadLayer, false);
    }

    internal static int RequireBone(Skeleton3D rig, string name)
    {
        int index = rig.FindBone(name);
        return index >= 0 ? index : throw new InvalidOperationException($"Keeper rig is missing {name}.");
    }

    public override void _ExitTree()
    {
        _player.StrideTaken -= _motion.Plant;
        _player.Landed -= _motion.Land;
    }

    public override void _PhysicsProcess(double elapsed)
    {
        float dt = (float)elapsed;
        bool reset = _motion.SamplePhysics(_player, dt);
        _patrol.SamplePhysics(dt, reset);
        _left.Sample(_motion, _player, reset, dt);
        _right.Sample(_motion, _player, reset, dt);
    }

    public override void _Process(double elapsed)
    {
        float dt = (float)elapsed;
        _motion.Advance(_player, dt);
        PoseTrunk();
        PresentHands(dt);
    }

    internal KeeperHandPoseSource SourceOf(KeeperHand hand) =>
        hand == KeeperHand.Left ? _left.Source : _right.Source;

    private void PresentHands(float dt)
    {
        bool immersed = !_player.Piloting && _player.CurrentMedium != SurveyWalker.Medium.Land;
        var leftContact = Contact(KeeperHand.Left, immersed);
        var rightContact = Contact(KeeperHand.Right, immersed);
        bool bothBusy = immersed || _player.Piloting || _player.CurrentMovement == Move.Climbing || _player.Observation > .01f;
        _hands.SetImmersed(immersed);
        _hands.StepCarry(dt, bothBusy || leftContact.HasValue, bothBusy || rightContact.HasValue);
        leftContact ??= _player.InspectHand(KeeperHand.Left);
        rightContact ??= _player.InspectHand(KeeperHand.Right);
        var toWorld = _rig.GetGlobalTransformInterpolated().Orthonormalized();
        var toRig = toWorld.AffineInverse();
        _patrol.Advance(_motion, !bothBusy && !leftContact.HasValue, !bothBusy && !rightContact.HasValue, dt);
        PresentFeet(dt, toRig);
        bool shield = _motion.Shield && !bothBusy;
        bool leftShields = shield && !leftContact.HasValue && _hands.GetHeld(KeeperHand.Left) == null;
        bool rightShields = shield && !leftShields;
        var pair = SolvePair(dt, new(leftContact, leftShields), new(rightContact, rightShields), bothBusy, toWorld, toRig);
        PresentArms(pair.Left, pair.Right, toWorld.Basis, dt);
    }

    private void PresentFeet(float dt, Transform3D toRig)
    {
        if (_patrol.Active)
        {
            _patrol.ApplyBody(_rig.GetBonePoseRotation(_chest), _rig.GetBonePoseRotation(_head), toRig);
            return;
        }
        float blend = 1 - Mathf.Exp(-15f * dt);
        PoseLeg(_leftLeg, -1, blend);
        PoseLeg(_rightLeg, 1, blend);
    }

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

    private readonly record struct Intent(KeeperHandContact? Contact, bool Shield);

    private (KeeperPalmPose Left, KeeperPalmPose Right) SolvePair(float dt, Intent leftIntent, Intent rightIntent,
        bool bothBusy, Transform3D toWorld, Transform3D toRig)
    {
        var leftContact = leftIntent.Contact;
        var rightContact = rightIntent.Contact;
        var leftPalm = _patrol.Carry(KeeperHand.Left);
        var rightPalm = _patrol.Carry(KeeperHand.Right);
        bool leftSupports = Support(KeeperHand.Left, ref leftContact, rightContact, bothBusy);
        if (leftSupports)
        {
            var right = _right.Advance(_motion, _hands, toRig, rightContact, false, rightIntent.Shield, dt, rightPalm);
            leftContact = FollowPrimary(KeeperHand.Right, right, leftContact.Value, toWorld);
            return (_left.Advance(_motion, _hands, toRig, leftContact, true, false, dt), right);
        }
        var primary = _left.Advance(_motion, _hands, toRig, leftContact, false, leftIntent.Shield, dt, leftPalm);
        bool rightSupports = Support(KeeperHand.Right, ref rightContact, leftContact, bothBusy);
        if (rightSupports) rightContact = FollowPrimary(KeeperHand.Left, primary, rightContact.Value, toWorld);
        return (primary, _right.Advance(_motion, _hands, toRig, rightContact, rightSupports, rightIntent.Shield, dt, rightPalm));
    }

    private KeeperHandContact? Contact(KeeperHand hand, bool immersed)
    {
        if (immersed) { _player.HandActions.Release(hand); return null; }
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

    private void PoseTrunk()
    {
        float swim = _motion.Swim.BodyPitch;
        var rest = _rig.GetBoneRest(_pelvis).Origin;
        // Rotate the swimming body about eye level, keeping the anatomical shoulders near the lens.
        float neck = SurveyWalker.EyeHeight - rest.Y;
        var swimHip = new Vector3(0, neck * (1-Mathf.Cos(swim)), -neck*Mathf.Sin(swim));
        var hip = new Vector3(.009f*_motion.Swing, -_motion.Drop, .036f*_motion.Drop);
        _rig.SetBonePosePosition(_pelvis, rest + hip + swimHip);
        _rig.SetBonePoseRotation(_pelvis, Quaternion.FromEuler(new(swim, -.047f*_motion.Swing, .014f*_motion.Swing)));
        var bend = .014f*_motion.Breath - .15f*_motion.Drop - .027f*_motion.Amplitude + .15f*Mathf.Max(0,-_motion.Aim);
        _rig.SetBonePoseRotation(_chest, Quaternion.FromEuler(new(bend, .094f*_motion.Swing, -.026f*_motion.Swing)));
        _rig.SetBonePoseRotation(_head, Quaternion.FromEuler(new(_motion.Aim*.65f - swim*.72f, 0, 0)));
    }

    private void PoseLeg(KeeperLimb leg, float side, float blend)
    {
        float swing = side * _motion.Swing;
        float lift = Mathf.Max(0, side * Mathf.Sin(_motion.Stride)) * _motion.Amplitude;
        var direction = new Vector3(_motion.Travel.X, 0, _motion.Travel.Z).Normalized();
        var ankle = direction * (.245f * swing) + Vector3.Up * (.085f * lift);
        ankle.Z -= .048f + .055f * side;
        if (_player.Piloting) ankle = new(0, .13f, -.28f);
        else if (_player.CurrentMovement == Move.Climbing)
            ankle = new(0, .14f + .11f * side * Mathf.Sin(_player.ClimbPhase), -.12f);
        else if (_player.CurrentMovement == Move.Airborne) ankle = new(0, .06f+.025f*side, -.035f*side);
        ankle = ankle.Lerp(_motion.Swim.Kick(side), _motion.Swim.Water);
        leg.Step(_motion.Drop, ankle, .085f*swing + .39f*_motion.Swim.Water, blend);
    }
}
