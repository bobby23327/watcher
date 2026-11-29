using Godot;

// The offset moves the planted heel or toe as the boot rolls around it.
internal readonly record struct KeeperMotionFoot(Vector3 Offset, float Pitch);

internal readonly record struct KeeperMotionFrame(
    Vector3 PelvisOffset, Vector3 PelvisAngles, Vector3 ChestAngles, Vector3 HeadAngles,
    KeeperMotionFoot LeftFoot, KeeperMotionFoot RightFoot,
    Transform3D RadioPalm, Transform3D LanternPalm, bool Transmit = false);
