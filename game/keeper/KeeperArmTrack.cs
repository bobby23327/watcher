using Godot;

internal sealed class KeeperArmTrack
{
    private readonly KeeperHand _hand;
    private readonly float _side;
    private readonly Basis _relaxedWrist;
    private readonly KeeperHandSurroundings _surroundings;
    private KeeperPalmSpring _spring;
    private float _lock;
    private KeeperHandPoseSource _previous;
    private bool _reset = true;
    private Vector3 _reach;
    private Vector3 _lastPivot, _pivotVelocity;
    internal Vector3 PivotAcceleration { get; private set; }
    internal KeeperHandPoseSource Source { get; private set; }

    internal KeeperArmTrack(KeeperBody body, PatrolPlayer player, KeeperHand hand, Transform3D rest)
    {
        _hand = hand;
        _side = hand == KeeperHand.Left ? -1 : 1;
        _reach = rest.Origin;
        _relaxedWrist = KeeperArmSolver.SurfaceBasis(hand, new(_side * .18f, .96f, -.20f),
            new(-_side * .06f, -.20f, -1));
        _surroundings = new(body, player, hand);
    }

    internal void Sample(KeeperHandMotion motion, PatrolPlayer player, bool reset, float dt)
    {
        bool onFoot = !player.Piloting && player.CurrentMedium == SurveyWalker.Medium.Land;
        var held = player.Hands.GetHeld(_hand);
        bool free = held == null && player.CurrentMovement != PatrolPlayer.Movement.Climbing;
        _surroundings.Sample(dt, player.PostureHeight, onFoot, free && motion.Brace, _reach, held?.Profile);
        _reset |= reset;
    }

    internal KeeperPalmPose Advance(KeeperHandMotion motion, KeeperHands hands, Transform3D toRig,
        KeeperHandContact? contact, bool support, bool shield, float dt, Transform3D? patrolPalm = null)
    {
        var held = hands.GetHeld(_hand);
        var pose = Intent(motion, held, toRig, contact, support, shield, patrolPalm);
        _reach = pose.Palm.Origin;
        if (pose.Source is KeeperHandPoseSource.Carry or KeeperHandPoseSource.Relaxed)
            pose = Tuck(pose, motion.Drop);
        var profile = held?.Profile;
        if (_reset) _spring.Reset(pose.Palm);
        var palm = _spring.Follow(pose.Palm, dt, profile?.Frequency ?? 4.0f,
            profile?.DampingRatio ?? .92f, profile?.Response ?? .22f);
        bool moving = hands.TryGetTransfer(_hand, out var docking, out float transfer);
        bool locked = pose.Source is KeeperHandPoseSource.Device or KeeperHandPoseSource.Brace or KeeperHandPoseSource.Support;
        if (pose.Source != _previous) _lock = 0;
        _lock = Mathf.MoveToward(_lock, locked && !moving ? 1 : 0, dt * 6);
        palm = palm.InterpolateWith(pose.Palm, Mathf.SmoothStep(0, 1, _lock));
        Source = moving ? KeeperHandPoseSource.Transfer : pose.Source;
        if (moving)
        {
            palm = palm.InterpolateWith(toRig * docking, transfer);
            if (held == null)
                pose = pose with { Grip = KeeperGrip.Palm, ShapeWeight = Mathf.SmoothStep(.12f, .85f, transfer) };
        }
        SamplePivot(toRig.Basis.Transposed() * (palm.Origin - Vector3.Up * (SurveyWalker.EyeHeight-motion.Drop)), dt);
        _previous = pose.Source;
        _reset = false;
        return pose with { Palm = palm, Source = Source, FollowHeldSwing = pose.FollowHeldSwing && !moving };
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

    private KeeperPalmPose Intent(KeeperHandMotion motion, HandheldItem held, Transform3D toRig,
        KeeperHandContact? contact, bool support, bool shield, Transform3D? patrolPalm)
    {
        if (contact is { } c) return new(toRig * c.WorldPalm, c.Grip, c.Radius, c.Press,
            support ? KeeperHandPoseSource.Support : KeeperHandPoseSource.Device);
        if (motion.Swim.Water > .04f)
            return motion.Swim.Palm(_hand, SurveyWalker.EyeHeight - motion.Drop);
        if (held != null)
            return new(patrolPalm ?? motion.Carry(_hand, held), held.Profile.Grip, held.Profile.GripRadius, held.ThumbPress,
                KeeperHandPoseSource.Carry, held.TryGetUsePoint(_hand, out var pad) ? pad : null,
                FollowHeldSwing: patrolPalm.HasValue && held is HurricaneLanternItem);
        if (_surroundings.TryBrace(out var rail))
            return new(toRig * rail, KeeperGrip.Palm, Source: KeeperHandPoseSource.Brace);
        if (shield)
        {
            var basis = KeeperArmSolver.SurfaceBasis(_hand, Vector3.Back, new(-_side*.9f,.18f,-.3f));
            return new(new(basis, new(_side*.215f, 1.52f-motion.Drop, -.255f)), KeeperGrip.Palm, Source: KeeperHandPoseSource.Shield);
        }
        var swing = new Basis(Vector3.Right, .13f * _side * motion.Swing);
        var rest = new Transform3D(swing * _relaxedWrist, new(_side*.285f, 1.08f-motion.Drop+.014f*motion.Breath,
            -.16f + _side*.09f*motion.Swing));
        return new(rest, KeeperGrip.Relaxed);
    }

    private KeeperPalmPose Tuck(KeeperPalmPose pose, float drop)
    {
        float amount = _surroundings.Obstruction;
        var rest = new Vector3(_side*.215f, 1.03f - drop, -.095f);
        var rotation = new Basis(Vector3.Right, -.48f * amount) * pose.Palm.Basis;
        return pose with { Palm = new(rotation, pose.Palm.Origin.Lerp(rest, amount)) };
    }
}
