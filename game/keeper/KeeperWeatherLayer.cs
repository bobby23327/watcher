using Godot;

// Wind lean, gust stagger, cold hunch, slope and deck balance.
internal sealed class KeeperWeatherLayer : IKeeperBodyLayer
{
    // Looking steeply down past this band would let extra torso pose expose the collar's inside edge.
    private const float YieldStartAim = -.3f, YieldFullAim = -.65f;
    // Ladder, swim, air and helm poses own the trunk; the reaction eases out instead of snapping off.
    private const float GroundPresenceResponse = 6f;
    private readonly KeeperWeatherAir _air = new();
    private readonly KeeperWeatherTerrain _terrain = new();
    private float _groundPresence;

    public KeeperMotionFrame Apply(KeeperMotionFrame frame, in KeeperLayerContext context)
    {
        float dt = context.Dt;
        if (!float.IsFinite(dt) || dt < 0)
            throw new System.ArgumentOutOfRangeException(nameof(context), dt, "Weather layer needs a finite frame time.");
        var (stance, hunch) = _air.Sample(context, dt);
        var terrain = _terrain.Sample(context, dt);
        float ground = context.Locomotion.Mode == KeeperBaseMotion.Ground ? 1 : 0;
        _groundPresence = context.Reset ? ground : KeeperWeatherFilter.Toward(_groundPresence, ground, GroundPresenceResponse, dt);
        float yield = 1 - Mathf.SmoothStep(YieldStartAim, YieldFullAim, context.Motion.Aim);
        return (stance + hunch + terrain).Scaled(_groundPresence * yield).Bounded().AddTo(frame);
    }
}
