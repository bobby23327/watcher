using Godot;
using Move = PatrolPlayer.Movement;

internal sealed class KeeperPatrolAnimation
{
    private static readonly Basis Reflect = new(Vector3.Left, Vector3.Up, Vector3.Back);
    private static readonly Vector3 RadioCarry = new(-.235f, 1.22f, -.245f);
    private static readonly Vector3 LanternCarry = new(.292f, 1.045f, -.175f);
    private const KeeperHand Left = KeeperHand.Left, Right = KeeperHand.Right;
    private readonly PatrolPlayer _player;
    private readonly KeeperHands _hands;
    private readonly KeeperMotionRig _rig;
    private readonly KeeperGroundSteps _steps;
    private KeeperMotionFrame _pose;
    private Transform3D _radioBase, _lanternBase;
    private float _idleTime;

    internal bool Active => _steps.Active;

    internal KeeperPatrolAnimation(PatrolPlayer player, Skeleton3D rig, KeeperHands hands)
    {
        _player = player;
        _hands = hands;
        _rig = new(rig);
        _steps = new(player, _rig);
    }

    internal void SamplePhysics(float dt, bool reset) => _steps.Sample(dt, reset);

    internal void Advance(KeeperHandMotion motion, bool leftAvailable, bool rightAvailable, float dt)
    {
        bool standing = Active && _player.CurrentMovement == Move.Standing && !_player.InspectingHooks;
        var left = _hands.PresentRadio(Left, standing && leftAvailable, _steps.Settled, dt);
        var right = _hands.PresentRadio(Right, standing && rightAvailable, _steps.Settled, dt);
        if (!Active) return;
        var radio = Find<MarineRadioItem>();
        var lantern = Find<HurricaneLanternItem>();
        _radioBase = Neutral(motion, radio, Left, RadioCarry);
        _lanternBase = Neutral(motion, lantern, Right, LanternCarry);
        float walkWeight = _steps.WalkWeight;
        _idleTime = Mathf.PosMod(_idleTime + dt * (1 - walkWeight), KeeperIdleAnimation.Duration);
        var idle = KeeperIdleAnimation.Sample(_idleTime, _radioBase, _lanternBase);
        var walk = KeeperWalkAnimation.Sample(_steps.ClipTime, _radioBase, _lanternBase);
        _pose = idle.Blend(walk, walkWeight);
        if (left.Active) ApplyCall(left, Left);
        else if (right.Active) ApplyCall(right, Right);
    }

    internal void ApplyBody(Quaternion chest, Quaternion head, Transform3D toRig)
    {
        float fraction = (float)Engine.GetPhysicsInterpolationFraction();
        _rig.Apply(_pose, _steps.Foot(Left, fraction).RelativeTo(toRig), _steps.Foot(Right, fraction).RelativeTo(toRig), chest, head);
    }

    internal Transform3D? Carry(KeeperHand hand)
    {
        if (!Active) return null;
        return _hands.GetHeld(hand) switch
        {
            MarineRadioItem radio => FitSide(hand, Left, radio, _pose.RadioPalm),
            HurricaneLanternItem lantern => FitSide(hand, Right, lantern, _pose.LanternPalm),
            _ => null,
        };
    }

    private void ApplyCall(KeeperRadioPose time, KeeperHand hand)
    {
        var call = time.Sample(_radioBase, _lanternBase);
        if (hand == Right)
            call = call with
            {
                PelvisOffset = Reflect * call.PelvisOffset, PelvisAngles = MirrorAngles(call.PelvisAngles),
                ChestAngles = MirrorAngles(call.ChestAngles), HeadAngles = MirrorAngles(call.HeadAngles),
            };
        float blend = Mathf.SmoothStep(0, .48f, time.Time) * (1 - Mathf.SmoothStep(3.95f, KeeperRadioAnimation.RecoverEnd, time.Time));
        _pose = _pose.Blend(call, blend);
    }

    private T Find<T>() where T : HandheldItem => _hands.GetHeld(Left) as T ?? _hands.GetHeld(Right) as T;

    private static Transform3D Neutral(KeeperHandMotion motion, HandheldItem item, KeeperHand hand, Vector3 origin)
    {
        if (item == null) return new(Basis.Identity, origin);
        var carry = motion.Carry(hand, item, swing: false);
        var mount = item.Profile.CarryOffsetFromEye;
        float side = hand == Left ? -1 : 1;
        return carry.Translated(origin - new Vector3(side * mount.X, SurveyWalker.EyeHeight + mount.Y, mount.Z));
    }

    private static Transform3D FitSide(KeeperHand hand, KeeperHand authored, HandheldItem item, Transform3D pose)
    {
        if (hand == authored) return pose;
        var itemBasis = pose.Basis * item.CarryBasis(authored).Inverse();
        var mirrored = Reflect * itemBasis * Reflect * item.CarryBasis(hand);
        return new(mirrored, Reflect * pose.Origin);
    }

    private static Vector3 MirrorAngles(Vector3 angles) => new(angles.X, -angles.Y, -angles.Z);
}
