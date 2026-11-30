using Godot;

// Brass draw telescope. Raised with the holding hand's use key like the radio's PTT.
[GlobalClass]
public partial class TelescopeItem : HandheldItem, IKeeperLensItem, IKeeperCarryPose, IKeeperItemInput
{
    [Export(PropertyHint.Range, "1,12,0.1")] public float RaisedMagnification { get; set; } = 6;

    public float Magnification => IsUsing ? RaisedMagnification : 1;

    Transform3D? IKeeperCarryPose.CarryPose(KeeperHand hand, Transform3D carry, KeeperHandMotion signal) => null;

    bool IKeeperItemInput.ReceiveItemInput(InputEvent input, KeeperHand hand) => false;
}
