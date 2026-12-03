using Godot;
using System;
using Move = PatrolPlayer.Movement;

internal sealed class KeeperLocomotionAnimation(PatrolPlayer player, KeeperMotionRig rig)
{
    private const float SeatFootWidth = .042f, SeatFootReach = .30f, SeatFootStagger = .029f;
    private const float CallGaitThreshold = .65f, HeadAimResponse = 19f;
    private static readonly float HeadAimYawLimit = Mathf.DegToRad(85f);
    private const KeeperHand Left = KeeperHand.Left, Right = KeeperHand.Right;
    private readonly KeeperGroundSteps _ground = new(player, rig);
    private readonly KeeperPoseMixer _mixer = new();
    private float _idleTime, _modeTime;
    private Vector2 _headAim;
    private bool _reset = true;

    internal KeeperBaseMotion Mode { get; private set; }
    internal float Gait => _ground.WalkWeight;
    internal float Phase => _ground.Phase;
    internal Vector3 Travel => _ground.Travel;
    internal float Sprint => _ground.SprintWeight;
    internal float Crouch => _ground.CrouchWeight;
    internal bool ReadyForCall => Mode == KeeperBaseMotion.Ground &&
        (_ground.Settled || player.CurrentMovement is (Move.Walking or Move.Sprinting) && Gait > CallGaitThreshold);

    internal void ResetPresentation()
    {
        _ground.ResetPresentation();
        _reset = true;
    }

    internal void SamplePhysics(float dt, bool reset, Vector3 supportRelativeVelocity)
    {
        _reset |= reset;
        _ground.Sample(dt, reset, supportRelativeVelocity);
    }

    internal KeeperBodySample Sample(KeeperHandMotion motion, Transform3D radio, Transform3D lantern,
        Transform3D toRig, float dt)
    {
        var mode = SelectMode();
        _modeTime = mode != Mode || _reset ? 0 : _modeTime + dt;
        Mode = mode;
        if (!player.InspectingHooks || Gait > .08f)
            _idleTime = Mathf.PosMod(_idleTime + dt * (1 - .80f * Gait), KeeperIdleAnimation.Duration);
        var idle = KeeperIdleAnimation.Sample(_idleTime, radio, lantern);
        var target = mode switch
        {
            KeeperBaseMotion.Ground => Ground(idle, radio, lantern, motion.Drop, toRig),
            KeeperBaseMotion.Air => Air(motion, radio, lantern),
            KeeperBaseMotion.Ladder => Ladder(radio, lantern, toRig),
            KeeperBaseMotion.Water => Swim(idle, motion),
            KeeperBaseMotion.Helm => Seated(idle, motion),
            _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unsupported Keeper motion."),
        };
        target = target with { Frame = Look(target.Frame, motion.HeadLead, toRig, dt) };
        var current = _mixer.Advance(mode, target, _reset, dt);
        _reset = false;
        return current with { Frame = KeeperTraversalMotion.Land(current.Frame, motion.LandAge, motion.LandStrength) };
    }

    private KeeperBaseMotion SelectMode()
    {
        if (player.Piloting) return player.LeavingHelm ? KeeperBaseMotion.Ground : KeeperBaseMotion.Helm;
        if (player.CurrentMovement == Move.Climbing) return KeeperBaseMotion.Ladder;
        if (player.CurrentMedium != SurveyWalker.Medium.Land) return KeeperBaseMotion.Water;
        return player.CurrentMovement switch
        {
            Move.Standing or Move.Walking or Move.Sprinting or Move.Crouching => KeeperBaseMotion.Ground,
            Move.Airborne => KeeperBaseMotion.Air,
            _ => throw new InvalidOperationException($"Unexpected land motion {player.CurrentMovement}."),
        };
    }

    private KeeperBodySample Ground(KeeperMotionFrame idle, Transform3D radio, Transform3D lantern, float drop, Transform3D toRig)
    {
        var walk = KeeperWalkAnimation.Sample(_ground.ClipTime, radio, lantern);
        var gait = idle.Blend(walk, Gait);
        var run = KeeperGroundPerformance.Sprint(walk, Phase, Travel);
        var crouch = KeeperGroundPerformance.Crouch(gait, Phase, Travel, Gait);
        var frame = gait.Blend(run, Sprint * Gait).Blend(crouch, Crouch);
        float turn = _ground.Turn * (1 - Gait);
        frame = frame with
        {
            PelvisOffset = frame.PelvisOffset + new Vector3(.022f * turn, -drop, .032f * drop),
            PelvisAngles = frame.PelvisAngles + new Vector3(0, .075f * turn, -.03f * turn),
            ChestAngles = frame.ChestAngles + new Vector3(0, .13f * turn, .02f * turn),
        };
        if (!_ground.Active) return Authored(frame);
        float fraction = (float)Engine.GetPhysicsInterpolationFraction();
        return new(frame, _ground.Foot(Left, fraction).RelativeTo(toRig), _ground.Foot(Right, fraction).RelativeTo(toRig));
    }

    private KeeperBodySample Ladder(Transform3D radio, Transform3D lantern, Transform3D toRig)
    {
        var frame = KeeperTraversalMotion.Ladder(player.InterpolatedClimbPhase, radio, lantern);
        frame = frame with { PelvisAngles = frame.PelvisAngles + Vector3.Up * player.LadderFacingOffset };
        KeeperFootPose Foot(KeeperHand hand, KeeperMotionFoot fallback) =>
            player.TryGetLadderFoot(hand, out var world) ? world.RelativeTo(toRig) : rig.PlaceFoot(hand, fallback);
        return new(frame, Foot(Left, frame.LeftFoot), Foot(Right, frame.RightFoot));
    }

    private KeeperBodySample Air(KeeperHandMotion motion, Transform3D radio, Transform3D lantern)
    {
        var frame = KeeperTraversalMotion.Air(_modeTime, motion.Travel, radio, lantern);
        return new(frame, TurnFoot(Left, frame.LeftFoot, 0), TurnFoot(Right, frame.RightFoot, 0));
    }

    private KeeperBodySample Seated(KeeperMotionFrame idle, KeeperHandMotion motion)
    {
        var frame = idle with
        {
            PelvisOffset = new(.004f * motion.Breath, -motion.Drop + .027f, .04f),
            PelvisAngles = new(-.08f, 0, .008f * motion.Breath),
            ChestAngles = new(-.10f + .016f * motion.Breath, 0, 0),
            HeadAngles = new(.055f, 0, 0),
            LeftFoot = SeatedFoot(Left),
            RightFoot = SeatedFoot(Right),
        };
        return Authored(frame);
    }

    private KeeperMotionFoot SeatedFoot(KeeperHand hand)
    {
        float side = hand == Left ? -1 : 1;
        float z = -SeatFootReach + SeatFootStagger * side;
        return new(new(side * SeatFootWidth, player.KeeperSeatFootrest, z), 0);
    }

    private KeeperBodySample Swim(KeeperMotionFrame idle, KeeperHandMotion motion)
    {
        var stroke = motion.Swim;
        float pitch = stroke.BodyPitch;
        var rotation = new Basis(Vector3.Right, pitch);
        var eye = Vector3.Up * player.PostureHeight;
        var rest = rig.PelvisRest;
        var swimming = idle with
        {
            PelvisOffset = eye + rotation * (rest - eye) - rest + rotation * (stroke.PelvisOffset * stroke.Water),
            PelvisAngles = new(pitch, 0, 0),
            ChestAngles = stroke.ChestAngles * stroke.Water,
            HeadAngles = stroke.HeadAngles * stroke.Water,
            LeftFoot = stroke.Foot(-1),
            RightFoot = stroke.Foot(1),
        };
        var pitchAroundEye = new Transform3D(rotation, eye - rotation * eye);
        return new(swimming, TurnFoot(Left, swimming.LeftFoot, stroke.FootYaw(-1)).RelativeTo(pitchAroundEye),
            TurnFoot(Right, swimming.RightFoot, stroke.FootYaw(1)).RelativeTo(pitchAroundEye));
    }

    private KeeperFootPose TurnFoot(KeeperHand hand, KeeperMotionFoot foot, float yaw)
    {
        var pose = rig.PlaceFoot(hand, foot);
        return new(new(new Basis(Vector3.Up, yaw), pose.Sole.Origin), foot.Pitch, ContactRoll: 0);
    }

    private KeeperMotionFrame Look(KeeperMotionFrame frame, float lead, Transform3D toRig, float dt)
    {
        if (Mode == KeeperBaseMotion.Water)
        {
            _headAim = Vector2.Zero;
            return frame;
        }
        var forward = toRig.Basis * -player.Lens.GetGlobalTransformInterpolated().Basis.Z;
        float pitch = Mathf.Asin(Mathf.Clamp(forward.Y, -1, 1));
        float bodyYaw = Mode == KeeperBaseMotion.Ladder ? player.LadderFacingOffset : 0;
        float yaw = Mathf.AngleDifference(bodyYaw, Mathf.Atan2(-forward.X, -forward.Z) + lead);
        float gain = Mode == KeeperBaseMotion.Ladder ? .32f : .77f;
        var target = new Vector2(pitch, Mathf.Clamp(yaw, -HeadAimYawLimit, HeadAimYawLimit)) * gain;
        _headAim = _headAim.Lerp(target, _reset ? 1 : 1 - Mathf.Exp(-HeadAimResponse * dt));
        float chest = .30f * _headAim.Y;
        return frame with
        {
            ChestAngles = frame.ChestAngles + Vector3.Up * chest,
            HeadAngles = frame.HeadAngles + new Vector3(_headAim.X, _headAim.Y - chest, 0),
        };
    }

    private KeeperBodySample Authored(KeeperMotionFrame frame) =>
        new(frame, rig.PlaceFoot(Left, frame.LeftFoot), rig.PlaceFoot(Right, frame.RightFoot));
}
