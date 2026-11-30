using Godot;
using System;

// Additive procedural layers run in this order after the base locomotion mix and before the upper-body layer.
internal enum KeeperBodyLayerSlot { Idle, Gait, Weather, HookGlance }

internal readonly record struct KeeperLayerContext(PatrolPlayer Player, KeeperHandMotion Motion,
    KeeperLocomotionAnimation Locomotion, Transform3D ToRig, bool Reset, float Dt);

// What one layer added to the frame. Tests bound these to keep the restrained style measurable.
internal readonly record struct KeeperLayerDelta(Vector3 PelvisOffset, Vector3 PelvisAngles, Vector3 ChestAngles,
    Vector3 HeadAngles)
{
    internal static KeeperLayerDelta Between(KeeperMotionFrame before, KeeperMotionFrame after) => new(
        after.PelvisOffset - before.PelvisOffset, after.PelvisAngles - before.PelvisAngles,
        after.ChestAngles - before.ChestAngles, after.HeadAngles - before.HeadAngles);
}

internal interface IKeeperBodyLayer
{
    KeeperMotionFrame Apply(KeeperMotionFrame frame, in KeeperLayerContext context);
}

internal sealed class KeeperBodyLayers
{
    private readonly IKeeperBodyLayer[] _layers =
        [new KeeperIdleLayer(), new KeeperGaitLayer(), new KeeperWeatherLayer(), new KeeperHookGlanceLayer()];
    private readonly KeeperLayerDelta[] _deltas = new KeeperLayerDelta[Enum.GetValues<KeeperBodyLayerSlot>().Length];

    internal KeeperMotionFrame Apply(KeeperMotionFrame frame, in KeeperLayerContext context)
    {
        for (int i = 0; i < _layers.Length; i++)
        {
            var next = _layers[i].Apply(frame, context);
            _deltas[i] = KeeperLayerDelta.Between(frame, next);
            frame = next;
        }
        return frame;
    }

    internal KeeperLayerDelta Delta(KeeperBodyLayerSlot slot) => _deltas[(int)slot];
}
