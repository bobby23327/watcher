using Godot;

internal sealed class KeeperArmTrack
{
    private readonly KeeperHand _hand;
    private readonly float _side;
    private readonly KeeperHandSurroundings _surroundings;
    private readonly KeeperArmModifier _modifier;
    private KeeperPalmSpring _spring;
    private Transform3D _presented;
    private float _lock, _obstruction, _shield;
    private KeeperHandPoseSource _previous;
    private bool _reset = true;
    private Vector3 _reach;
    private Vector3 _lastPivot, _pivotVelocity;
    internal Vector3 PivotAcceleration { get; private set; }
    internal KeeperHandPoseSource Source { get; private set; }

    internal KeeperArmTrack(KeeperBody body, PatrolPlayer player, KeeperHand hand, KeeperArmModifier modifier)
    {
        _hand = hand;
        _side = hand == KeeperHand.Left ? -1 : 1;
        _modifier = modifier;
        _reach = modifier.RestPalm(hand).Origin;
        _surroundings = new(body, player, hand);
    }

    internal void Sample(KeeperHandMotion motion, PatrolPlayer player, KeeperHandSurroundings.PhysicsStep step, bool reset, float dt)
    {
        bool onFoot = !player.Piloting && player.CurrentMedium == SurveyWalker.Medium.Land;
        var held = player.Hands.GetHeld(_hand);
        bool free = held == null && player.CurrentMovement != PatrolPlayer.Movement.Climbing;
        _surroundings.Sample(step, dt, player.PostureHeight, onFoot, free && motion.Brace, _reach, held?.Profile);
        _reset |= reset;
    }

    internal KeeperPalmPose Advance(KeeperHandMotion motion, KeeperHands hands, KeeperArmPerformance performance,
        Transform3D toRig, KeeperHandContact? contact, KeeperEquipmentPose? inspection, bool support, bool shield, float dt)
    {
        var held = hands.GetHeld(_hand);
        _shield = Mathf.MoveToward(_shield, shield ? 1 : 0, dt / .33f);
        _obstruction = Mathf.Lerp(_obstruction, _surroundings.Obstruction, 1 - Mathf.Exp(-22f * dt));
        var pose = Intent(motion, held, performance, toRig, contact, support);
        _reach = pose.Palm.Origin;
        if (pose.Source is KeeperHandPoseSource.Carry or KeeperHandPoseSource.Relaxed)
            pose = Tuck(pose, motion.Drop);
        var equipment = hands.TransferPose(_hand) ?? inspection;
        var palm = Follow(pose, held?.Profile, equipment.HasValue, dt);
        if (equipment is { } transfer) pose = ApplyEquipment(pose, toRig, transfer, ref palm);
        _presented = palm;
        Source = pose.Source;
        SamplePivot(toRig.Basis.Transposed() * (palm.Origin - Vector3.Up * (SurveyWalker.EyeHeight - motion.Drop)), dt);
        _previous = pose.Source;
        _reset = false;
        return pose with { Palm = palm };
    }

    private Transform3D Follow(KeeperPalmPose pose, HeldItemRigProfile profile, bool moving, float dt)
    {
        bool locked = pose.Source is KeeperHandPoseSource.Device or KeeperHandPoseSource.Brace or KeeperHandPoseSource.Support;
        if (_reset) { _spring.Reset(pose.Palm); _lock = 0; }
        else if (pose.Source != _previous && _lock > 0)
        {
            _spring.Reset(_presented);
            _lock = 0;
        }
        var palm = _spring.Follow(pose.Palm, dt, profile?.Frequency ?? 4.5f,
            profile?.DampingRatio ?? .92f, profile?.Response ?? .22f);
        _lock = Mathf.MoveToward(_lock, locked && !moving ? 1 : 0, dt * 6f);
        return palm.InterpolateWith(pose.Palm, Mathf.SmoothStep(0, 1, _lock));
    }

    private static KeeperPalmPose ApplyEquipment(KeeperPalmPose pose, Transform3D toRig, KeeperEquipmentPose transfer,
        ref Transform3D palm)
    {
        palm = palm.InterpolateWith(toRig * transfer.WorldPalm, transfer.Weight);
        return pose with
        {
            Grip = transfer.Grip, Radius = transfer.Radius, ShapeWeight = transfer.ShapeWeight, Press = 0,
            UsePad = null, Source = KeeperHandPoseSource.Transfer, FollowHeldSwing = false,
        };
    }

    // The carrier contributes acceleration at the eye. The changing world-space
    // eye-to-palm vector adds the shoulder's turn and the arm's own walking arc.
    private void SamplePivot(Vector3 offset, float dt)
    {
        if (_reset || dt <= 0) { PivotAcceleration = _pivotVelocity = Vector3.Zero; }
        else
        {
            var speed = ((offset - _lastPivot) / dt).LimitLength(4f);
            var next = _pivotVelocity.Lerp(speed, 1 - Mathf.Exp(-12f * dt));
            PivotAcceleration = ((next - _pivotVelocity) / dt).LimitLength(15f);
            _pivotVelocity = next;
        }
        _lastPivot = offset;
    }

    private KeeperPalmPose Intent(KeeperHandMotion motion, HandheldItem held, KeeperArmPerformance performance,
        Transform3D toRig, KeeperHandContact? contact, bool support)
    {
        if (contact is { } c) return new(_modifier.PresentContact(_hand, toRig * c.WorldPalm, c.Grip, c.Pose), c.Grip, c.Radius, c.Press,
            support ? KeeperHandPoseSource.Support : KeeperHandPoseSource.Device);
        _modifier.EndBenchGrip(_hand);
        var land = LandIntent(motion, held, performance, toRig);
        float water = Mathf.SmoothStep(0, 1, motion.Swim.Water);
        if (water <= 0) return land;
        var swim = motion.Swim.Palm(_hand, SurveyWalker.EyeHeight - motion.Drop);
        var form = water < .5f ? land : swim;
        return form with { Palm = land.Palm.InterpolateWith(swim.Palm, water) };
    }

    private KeeperPalmPose LandIntent(KeeperHandMotion motion, HandheldItem held, KeeperArmPerformance performance,
        Transform3D toRig)
    {
        if (held != null)
            return new(performance.Carry ?? motion.Carry(_hand, held), held.Profile.Grip, held.Profile.GripRadius, held.ThumbPress,
                KeeperHandPoseSource.Carry, held.TryGetUsePoint(_hand, out var pad) ? pad : null,
                FollowHeldSwing: held is HurricaneLanternItem);
        if (_surroundings.TryBrace(out var rail))
            return new(toRig * rail, KeeperGrip.Palm, Source: KeeperHandPoseSource.Brace);
        if (_shield <= 0) return new(performance.Rest, KeeperGrip.Relaxed);
        var basis = KeeperArmSolver.SurfaceBasis(_hand, new(_side * .23f, .21f, .95f), new(-_side * .9f, .30f, -.21f));
        var cover = new Transform3D(basis, new(_side * .171f, 1.51f - motion.Drop, -.251f));
        float lift = Mathf.SmoothStep(0, 1, _shield);
        var palm = performance.Rest.InterpolateWith(cover, lift);
        palm.Origin += new Vector3(_side * .05f, 0, -.08f) * (4 * lift * (1 - lift));
        return new(palm, KeeperGrip.Palm, Source: KeeperHandPoseSource.Shield, ShapeWeight: lift);
    }

    private KeeperPalmPose Tuck(KeeperPalmPose pose, float drop)
    {
        float amount = _obstruction;
        var rest = new Vector3(_side * .25f, 1.03f - drop, .045f);
        var rotation = new Basis(Vector3.Right, -.48f * amount) * pose.Palm.Basis;
        return pose with { Palm = new(rotation, pose.Palm.Origin.Lerp(rest, amount)) };
    }
}
