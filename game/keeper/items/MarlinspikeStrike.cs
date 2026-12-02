using Godot;

internal sealed class MarlinspikeStrike
{
    internal const float ImpactSeconds = .18f;
    internal const float TotalSeconds = .34f;
    internal const float ReachMeters = 1.65f;
    private const float DrawSeconds = .095f;
    private const float DrawTilt = -.32f, ImpactTilt = 1.38f;
    private readonly MarlinspikeItem _item;
    private readonly Transform3D _rest, _drawn, _extended;
    private float _elapsed;

    internal PatrolPlayer Player { get; }
    internal KeeperHand Hand { get; }

    internal MarlinspikeStrike(PatrolPlayer player, KeeperHand hand, MarlinspikeItem item)
    {
        (Player, Hand, _item) = (player, hand, item);
        _rest = player.Lens.GetCameraTransform().AffineInverse() * player.Hands.PalmTransform(hand).Orthonormalized();
        float side = hand == KeeperHand.Left ? -1 : 1;
        _drawn = Pose(new(side * .29f, -.20f, -.23f), DrawTilt);
        _extended = Pose(new(side * .08f, -.12f, -.70f), ImpactTilt);
    }

    internal bool Advance(float delta)
    {
        if (!Player.CanSwingMarlinspike(Hand, _item)) return false;
        float previous = _elapsed;
        _elapsed += delta;
        if (previous < ImpactSeconds && _elapsed >= ImpactSeconds &&
            SupplyTargetRay.TryHit(Player, ReachMeters, out var hit) && hit.Collider is BreakableSupplyCrate crate)
            crate.Strike(hit.Point);
        return _elapsed < TotalSeconds;
    }

    internal KeeperHandContact Contact()
    {
        var palm = Player.Lens.GetCameraTransform() * Swing();
        return new(palm, _item.Profile.Grip, _item.Profile.GripRadius, 0);
    }

    private Transform3D Pose(Vector3 position, float tilt) =>
        new(new Basis(Vector3.Right, tilt) * _item.CarryBasis(Hand), position);

    private Transform3D Swing()
    {
        if (_elapsed <= DrawSeconds) return Blend(_rest, _drawn, 0, DrawSeconds);
        if (_elapsed <= ImpactSeconds) return Blend(_drawn, _extended, DrawSeconds, ImpactSeconds);
        return Blend(_extended, _rest, ImpactSeconds, TotalSeconds);
    }

    private Transform3D Blend(Transform3D from, Transform3D to, float start, float end) =>
        from.InterpolateWith(to, Mathf.SmoothStep(start, end, _elapsed));
}
