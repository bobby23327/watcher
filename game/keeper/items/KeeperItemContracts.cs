using Godot;

// A held optic narrows the patrol lens while raised. Magnification is 1 when the optic is lowered.
internal interface IKeeperLensItem
{
    float Magnification { get; }
}

// A held item that authors its own palm pose, e.g. a telescope raised to the eye.
// Returning null keeps the shared carry pose.
internal interface IKeeperCarryPose
{
    Transform3D? CarryPose(KeeperHand hand, Transform3D carry, KeeperHandMotion signal);
}

// A held item that consumes discrete input while in use, e.g. a telescope ring turned by the wheel.
internal interface IKeeperItemInput
{
    bool ReceiveItemInput(InputEvent input, KeeperHand hand);
}
