using Godot;

// Head and chest glance toward the chest hook being used.
internal sealed class KeeperHookGlanceLayer : IKeeperBodyLayer
{
    public KeeperMotionFrame Apply(KeeperMotionFrame frame, in KeeperLayerContext context) => frame;
}
