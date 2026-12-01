using Godot;

internal sealed class KeeperHelmPose
{
    // In seat space, the lowered elbow provides a common approach direction for all three rows.
    private static readonly Vector3 PointingElbow = new(.36f, .66f, -.015f);
    private static readonly Vector3 HandBack = new(.52f, .82f, .24f);
    private const float GripOpens = .035f, IndexLeads = .49f;
    private readonly Vector3 _indexBase, _links;

    internal KeeperHelmPose(Skeleton3D rig)
    {
        int Bone(string name) => KeeperBody.RequireBone(rig, name);
        var toHand = rig.GetBoneGlobalRest(Bone("HandR")).AffineInverse();
        _indexBase = toHand * rig.GetBoneGlobalRest(Bone("Digit0R")).Origin - KeeperArmSolver.SocketOffset(KeeperHand.Right);
        float Length(string joint) => rig.GetBoneRest(Bone(joint)).Origin.Length();
        _links = new(Length("Middle0R"), Length("Tip0R"), Length("Pad0R"));
    }

    internal Transform3D PointAt(Transform3D seat, Vector3 pad, float extension)
    {
        var fingers = (pad - seat * PointingElbow).Normalized();
        var normal = (seat.Basis * HandBack).Slide(fingers).Normalized();
        var wrist = KeeperArmSolver.SurfaceBasis(KeeperHand.Right, normal, fingers);
        var (baseLink, middle, tip) = FingerShape(0, Vector3.Down, Vector3.Left, extension);
        var index = _indexBase + baseLink * _links.X + middle * _links.Y + tip * _links.Z;
        return new(wrist, pad - wrist * index);
    }

    internal static (Vector3 Base, Vector3 Middle, Vector3 Tip) FingerShape(
        int digit, Vector3 palm, Vector3 thumbSide, float extension)
    {
        // Absolute phalanx angles keep the leather folded to one side of each hinge throughout the press.
        var (spread, angles) = digit switch
        {
            0 => (4f, new Vector3(-4, 18, 35).Lerp(new(-2, 7, 15), extension)),
            1 => (0f, new Vector3(49, 116, 153)),
            2 => (-2f, new Vector3(54, 130, 165)),
            3 => (-5f, new Vector3(58, 140, 172)),
            _ => throw new System.ArgumentOutOfRangeException(nameof(digit))
        };
        var forward = (Vector3.Forward + thumbSide * Mathf.Tan(Mathf.DegToRad(spread))).Normalized();
        var hinge = forward.Cross(palm);
        Vector3 Flex(float angle) => forward.Rotated(hinge, Mathf.DegToRad(angle));
        return (Flex(angles.X), Flex(angles.Y), Flex(angles.Z));
    }

    internal static Vector3 ThumbBesideFingers(Vector3 middleKnuckle, Vector3 palm, Vector3 thumbSide) =>
        middleKnuckle + .017f * thumbSide + .030f * palm + .009f * Vector3.Back;

    internal static KeeperHandContact Reach(KeeperHandContact lever, Transform3D seat,
        Transform3D pointing, float phase, float extension)
    {
        var held = lever.WorldPalm;
        // Open beside the rubber before lifting over its crown. Reverse the path to seat the palm before closing.
        float clear = Mathf.SmoothStep(0, .34f, phase);
        float travel = Mathf.SmoothStep(.18f, 1, phase);
        var released = held.Origin + (.057f * held.Basis.Y + .016f * seat.Basis.Z) * clear;
        var arc = seat.Basis.Y * (.061f * 4 * travel * (1 - travel));
        var position = released.Lerp(pointing.Origin, travel) + arc;
        var wrist = held.Basis.Slerp(pointing.Basis, Mathf.SmoothStep(.21f, .92f, phase));
        var grip = phase <= GripOpens ? lever.Grip : phase < IndexLeads ? KeeperGrip.Relaxed : KeeperGrip.Point;
        return new(new(wrist, position), grip, lever.Radius, grip == KeeperGrip.Point ? extension : 0);
    }

    internal static Vector3 AnkleOffset(float side, float deckHeight) =>
        new(side * .042f, deckHeight, -.30f + .029f * side);
}
