using Godot;

// While the keeper inspects the chest hooks, the head (and a little of the chest) turns toward the hook being
// worked on. The camera stays where the player aims it; only the body shows the glance.
internal sealed class KeeperHookGlanceLayer : IKeeperBodyLayer
{
    internal const float MaxHeadYaw = 12f * Mathf.Pi / 180f, MaxHeadPitch = 8f * Mathf.Pi / 180f;
    private const float ChestShare = .25f, Gain = .8f, Response = 9f;
    private Vector2 _glance;

    public KeeperMotionFrame Apply(KeeperMotionFrame frame, in KeeperLayerContext context)
    {
        var goal = Target(context);
        _glance = context.Reset ? goal : _glance.Lerp(goal, 1 - Mathf.Exp(-Response * context.Dt));
        if (_glance.IsZeroApprox()) return frame;
        float chest = ChestShare * _glance.Y;
        return frame with
        {
            ChestAngles = frame.ChestAngles + Vector3.Up * chest,
            HeadAngles = frame.HeadAngles + new Vector3(_glance.X, _glance.Y - chest, 0),
        };
    }

    // Angular offset of the hook from the rack centre the camera already looks at, measured in the view plane
    // because the eye sits almost straight above the rack, where horizontal headings are ill-conditioned.
    private static Vector2 Target(in KeeperLayerContext context)
    {
        var player = context.Player;
        float weight = player.HookGlanceWeight;
        if (weight <= 0 || player.HookGlanceTarget is not { } hook) return Vector2.Zero;
        var eye = context.ToRig * player.Lens.GetGlobalTransformInterpolated().Origin;
        var rack = context.ToRig * player.HookRackCenter;
        var offset = context.ToRig * hook - rack;
        float distance = eye.DistanceTo(rack);
        var screenUp = Vector3.Right.Cross((rack - eye) / distance);
        float yaw = Mathf.Atan2(-offset.X, distance), pitch = Mathf.Atan2(offset.Dot(screenUp), distance);
        return new Vector2(Mathf.Clamp(pitch * Gain, -MaxHeadPitch, MaxHeadPitch),
            Mathf.Clamp(yaw * Gain, -MaxHeadYaw, MaxHeadYaw)) * weight;
    }
}
