using Godot;

// Wind lean, gust stagger, cold hunch, slope and deck balance.
internal sealed class KeeperWeatherLayer : IKeeperBodyLayer
{
    public KeeperMotionFrame Apply(KeeperMotionFrame frame, in KeeperLayerContext context) => frame;
}
