using Godot;

// Anticipation, overshoot and lean around starts, stops and turns.
internal sealed class KeeperGaitLayer : IKeeperBodyLayer
{
    public KeeperMotionFrame Apply(KeeperMotionFrame frame, in KeeperLayerContext context) => frame;
}
