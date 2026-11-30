using Godot;

// Breath variation, fidgets and recovery after exertion while standing.
internal sealed class KeeperIdleLayer : IKeeperBodyLayer
{
    public KeeperMotionFrame Apply(KeeperMotionFrame frame, in KeeperLayerContext context) => frame;
}
