using Godot;

internal readonly record struct KeeperCarryNeutral(Transform3D Radio, Transform3D Lantern)
{
    internal static KeeperCarryNeutral Sample(KeeperHands hands, KeeperHandMotion motion) =>
        Sample(motion, Find<MarineRadioItem>(hands), Find<HurricaneLanternItem>(hands));

    internal static KeeperCarryNeutral Sample(KeeperHandMotion motion, HandheldItem radio, HandheldItem lantern) =>
        new(Neutral(motion, KeeperHand.Left, new(-.235f, 1.22f, -.245f), radio),
            Neutral(motion, KeeperHand.Right, new(.292f, 1.045f, -.175f), lantern));

    private static T Find<T>(KeeperHands hands) where T : HandheldItem =>
        hands.GetHeld(KeeperHand.Left) as T ?? hands.GetHeld(KeeperHand.Right) as T;

    private static Transform3D Neutral(KeeperHandMotion motion, KeeperHand authored,
        Vector3 origin, HandheldItem item)
    {
        if (item == null) return new(Basis.Identity, origin - Vector3.Up * motion.Drop);
        var source = item.HasGrip(authored) ? authored : authored == KeeperHand.Left ? KeeperHand.Right : KeeperHand.Left;
        var offset = item.Profile.CarryOffsetFromEye;
        var carry = motion.Carry(source, item);
        if (source != authored)
        {
            var flip = new Basis(Vector3.Left, Vector3.Up, Vector3.Back);
            carry = new(flip * carry.Basis * item.CarryBasis(source).Inverse() * flip, flip * carry.Origin);
        }
        float authoredSide = authored == KeeperHand.Left ? -1 : 1;
        return carry.Translated(origin - new Vector3(authoredSide * offset.X, SurveyWalker.EyeHeight + offset.Y, offset.Z));
    }
}

internal readonly record struct KeeperArmPerformance(Transform3D? Carry, Transform3D Rest);

internal sealed class KeeperUpperBodyAnimation(PatrolPlayer player, KeeperHands hands, KeeperLocomotionAnimation motion)
{
    private const KeeperHand Left = KeeperHand.Left, Right = KeeperHand.Right;
    private static readonly Basis Reflect = new(Vector3.Left, Vector3.Up, Vector3.Back);
    private KeeperRadioPose _leftCall, _rightCall;
    private KeeperLanternLift _leftLift, _rightLift;
    private Vector3 _load, _voiceChest, _voiceHead;
    private float _storm, _contact, _ground;

    internal KeeperMotionFrame Layer(KeeperMotionFrame frame, KeeperCarryNeutral neutral, KeeperHandMotion signal,
        bool leftAvailable, bool rightAvailable, float contact, float dt)
    {
        _leftCall = hands.PresentRadio(Left, leftAvailable, motion.ReadyForCall, dt);
        _rightCall = hands.PresentRadio(Right, rightAvailable, motion.ReadyForCall, dt);
        _leftLift.Advance(hands.GetHeld(Left) as HurricaneLanternItem, leftAvailable, dt);
        _rightLift.Advance(hands.GetHeld(Right) as HurricaneLanternItem, rightAvailable, dt);
        frame = MixVoice(frame, neutral, dt);
        return AddBalance(frame, signal, contact, dt);
    }

    internal KeeperArmPerformance Arm(KeeperHand hand, KeeperMotionFrame frame, KeeperCarryNeutral neutral,
        KeeperHandMotion signal)
    {
        var item = hands.GetHeld(hand);
        var call = hand == Left ? _leftCall : _rightCall;
        var lift = hand == Left ? _leftLift : _rightLift;
        var carry = item switch
        {
            MarineRadioItem radio => FitSide(hand, Left, radio, RadioPalm(frame, neutral, call)),
            HurricaneLanternItem lantern => LanternPalm(hand, frame.LanternPalm, lantern, lift, signal),
            null => (Transform3D?)null,
            _ => signal.Carry(hand, item),
        };
        return new(carry, FreeArm(hand, signal));
    }

    private Transform3D LanternPalm(KeeperHand hand, Transform3D pose, HurricaneLanternItem lantern,
        KeeperLanternLift lift, KeeperHandMotion signal)
    {
        const float DeckClearance = .116f;
        var carry = FitSide(hand, Right, lantern, pose);
        if (motion.Mode == KeeperBaseMotion.Ground)
            carry.Origin.Y = Mathf.Max(carry.Origin.Y, lantern.Profile.BelowGrip + DeckClearance);
        return lift.Pose(hand, carry, lantern.CarryBasis(hand), signal.Drop, signal.Aim);
    }

    private static Transform3D RadioPalm(KeeperMotionFrame frame, KeeperCarryNeutral neutral, KeeperRadioPose call) =>
        call.Active ? frame.RadioPalm.InterpolateWith(call.Sample(neutral.Radio, neutral.Lantern).RadioPalm, CallWeight(call))
            : frame.RadioPalm;

    private KeeperMotionFrame MixVoice(KeeperMotionFrame frame, KeeperCarryNeutral neutral, float dt)
    {
        var voiced = AddRadio(AddRadio(frame, _leftCall, Left, neutral), _rightCall, Right, neutral);
        float weight = 1 - Mathf.Exp(-18f * dt);
        _voiceChest = _voiceChest.Lerp(voiced.ChestAngles - frame.ChestAngles, weight);
        _voiceHead = _voiceHead.Lerp(voiced.HeadAngles - frame.HeadAngles, weight);
        return frame with { ChestAngles = frame.ChestAngles + _voiceChest, HeadAngles = frame.HeadAngles + _voiceHead };
    }

    private static KeeperMotionFrame AddRadio(KeeperMotionFrame frame, KeeperRadioPose call, KeeperHand hand,
        KeeperCarryNeutral neutral)
    {
        const float VoiceHeadWeight = .50f;
        if (!call.Active) return frame;
        var voice = call.Sample(neutral.Radio, neutral.Lantern);
        float blend = CallWeight(call);
        float side = hand == Left ? 1 : -1;
        return frame with
        {
            ChestAngles = frame.ChestAngles + MirrorAngles(voice.ChestAngles, side) * blend,
            HeadAngles = frame.HeadAngles + MirrorAngles(voice.HeadAngles, side) * (VoiceHeadWeight * blend),
        };
    }

    private static float CallWeight(KeeperRadioPose call) =>
        Mathf.SmoothStep(0, .48f, call.Time) * (1 - Mathf.SmoothStep(3.95f, KeeperRadioAnimation.RecoverEnd, call.Time));

    private KeeperMotionFrame AddBalance(KeeperMotionFrame frame, KeeperHandMotion signal, float contact, float dt)
    {
        var local = player.GlobalBasis.Orthonormalized().Transposed();
        float response = 1 - Mathf.Exp(-8f * dt);
        _load = _load.Lerp(local * signal.Acceleration.LimitLength(5), response);
        _storm = Mathf.Lerp(_storm, signal.Shield ? 1 : 0, response);
        _contact = Mathf.Lerp(_contact, contact, response);
        _ground = Mathf.Lerp(_ground, motion.Mode == KeeperBaseMotion.Ground ? 1 : 0, response);
        float hook = player.HookReachEffort(Right) - player.HookReachEffort(Left);
        float lamp = _rightLift.Weight - _leftLift.Weight;
        float reach = .042f * Mathf.Abs(_contact) + .038f * Mathf.Abs(hook);
        var chest = new Vector3(.01f * _load.Z - .047f * _storm - reach,
            .064f * _contact + .049f * hook + .042f * lamp,
            -.012f * _load.X - .025f * _contact + .030f * hook - .038f * lamp) * _ground;
        if (player.Piloting) chest += player.HelmReachAngles;
        return frame with { ChestAngles = frame.ChestAngles + chest, HeadAngles = frame.HeadAngles - .6f * chest };
    }

    private Transform3D FreeArm(KeeperHand hand, KeeperHandMotion signal)
    {
        float side = hand == Left ? -1 : 1;
        float cycle = side * Mathf.Cos(motion.Phase - .24f) * motion.Gait;
        float forward = -motion.Travel.Z / Mathf.Max(.12f, motion.Travel.Length());
        float swing = cycle * forward * Mathf.Lerp(.35f, .69f, motion.Sprint);
        float bend = motion.Crouch;
        var shoulder = new Vector3(side * .185f, 1.39f - signal.Drop, .093f);
        var neutral = new Vector3(side * (.272f + .036f * bend), .95f - signal.Drop + .095f * bend,
            -.065f - .074f * bend);
        var rotate = new Basis(Vector3.Right, swing * (1 - .55f * bend));
        var point = shoulder + rotate * (neutral - shoulder) + Vector3.Up * (.007f * signal.Breath);
        if (motion.Mode == KeeperBaseMotion.Air) point += new Vector3(side * .090f, .14f, -.13f);
        var rest = KeeperArmSolver.SurfaceBasis(hand, new(side * .84f, .44f, .17f),
            new(-side * .12f, -.95f, -.30f));
        return new(rotate * rest, point);
    }

    private static Transform3D FitSide(KeeperHand hand, KeeperHand authored, HandheldItem item, Transform3D pose)
    {
        if (hand == authored) return pose;
        var itemBasis = item.HasGrip(authored) ? pose.Basis * item.CarryBasis(authored).Inverse() : pose.Basis;
        var mirrored = Reflect * itemBasis * Reflect * item.CarryBasis(hand);
        return new(mirrored.Orthonormalized(), Reflect * pose.Origin);
    }

    private static Vector3 MirrorAngles(Vector3 angles, float side) => new(angles.X, side * angles.Y, side * angles.Z);
}
