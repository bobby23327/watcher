using Godot;

// The offset moves the planted heel or toe as the boot rolls around it.
internal readonly record struct KeeperMotionFoot(Vector3 Offset, float Pitch)
{
    internal KeeperMotionFoot Blend(KeeperMotionFoot to, float weight) =>
        new(Offset.Lerp(to.Offset, weight), Mathf.LerpAngle(Pitch, to.Pitch, weight));
}

internal readonly record struct KeeperMotionFrame(
    Vector3 PelvisOffset, Vector3 PelvisAngles, Vector3 ChestAngles, Vector3 HeadAngles,
    KeeperMotionFoot LeftFoot, KeeperMotionFoot RightFoot,
    Transform3D RadioPalm, Transform3D LanternPalm, bool Transmit = false)
{
    internal KeeperMotionFrame Blend(KeeperMotionFrame to, float weight) => new(
        PelvisOffset.Lerp(to.PelvisOffset, weight), PelvisAngles.Lerp(to.PelvisAngles, weight),
        ChestAngles.Lerp(to.ChestAngles, weight), HeadAngles.Lerp(to.HeadAngles, weight),
        LeftFoot.Blend(to.LeftFoot, weight), RightFoot.Blend(to.RightFoot, weight),
        RadioPalm.InterpolateWith(to.RadioPalm, weight),
        LanternPalm.InterpolateWith(to.LanternPalm, weight));
}
