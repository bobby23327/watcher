using Godot;
using System;

internal sealed class KeeperPanelMotion
{
    private static readonly Vector3 ElbowGuide = new(.419f, .647f, -.008f);
    private static readonly Vector3 HandBack = new(.52f, .82f, .24f);
    private const float OpenGrip = .045f, StartPoint = .42f, HoverShape = .66f;
    private readonly Vector3 _indexBase;
    private readonly (Vector3 First, Vector3 Second, Vector3 Last) _indexRest;

    internal KeeperPanelMotion(Skeleton3D rig)
    {
        int Bone(string name) => KeeperBody.RequireBone(rig, name);
        var toHand = rig.GetBoneGlobalRest(Bone("HandR")).AffineInverse();
        _indexBase = toHand * rig.GetBoneGlobalRest(Bone("Digit0R")).Origin - KeeperArmSolver.SocketOffset(KeeperHand.Right);
        _indexRest = (rig.GetBoneRest(Bone("Middle0R")).Origin, rig.GetBoneRest(Bone("Tip0R")).Origin,
            rig.GetBoneRest(Bone("Pad0R")).Origin);
    }

    internal KeeperHandContact Contact(KeeperHandContact throttle, Transform3D seat, Vector3 pad, float phase, float extension)
    {
        float formed = Mathf.SmoothStep(StartPoint, .83f, phase);
        float shape = Mathf.Lerp(HoverShape, 1, extension) * formed;
        var point = PointAt(seat, pad, shape);
        var lever = throttle.WorldPalm;
        // Let the opening glove clear the lever crown before carrying the elbow forward.
        float clear = Mathf.SmoothStep(.09f, .37f, phase);
        var released = lever.Origin + (.059f * lever.Basis.Y + .014f * seat.Basis.Z) * clear;
        float travel = Mathf.SmoothStep(.18f, 1, phase);
        var arc = seat.Basis.Y * (.052f * 4 * travel * (1 - travel));
        var position = released.Lerp(point.Origin, travel) + arc;
        var wrist = lever.Basis.Slerp(point.Basis, Mathf.SmoothStep(.17f, .94f, phase));
        var grip = phase <= OpenGrip ? throttle.Grip : phase <= StartPoint ? KeeperGrip.Relaxed : KeeperGrip.Point;
        return new(new(wrist, position), grip, throttle.Radius, shape);
    }

    private Transform3D PointAt(Transform3D seat, Vector3 pad, float shape)
    {
        var fingers = (pad - seat * ElbowGuide).Normalized();
        var normal = (seat.Basis * HandBack).Slide(fingers).Normalized();
        var wrist = KeeperArmSolver.SurfaceBasis(KeeperHand.Right, normal, fingers);
        var (first, second, last) = PointingLinks(0, Vector3.Down, Vector3.Left, shape, _indexRest);
        return new(wrist, pad - wrist * (_indexBase + first + second + last));
    }

    internal static (Vector3 First, Vector3 Second, Vector3 Last) PointingLinks(int digit, Vector3 palm,
        Vector3 thumbSide, float shape, (Vector3 First, Vector3 Second, Vector3 Last) rest)
    {
        float straighten = Mathf.SmoothStep(HoverShape, 1, shape);
        var (spread, flex) = digit switch
        {
            0 => (4f, new Vector3(-3, 17, 33).Lerp(new(-2, 7, 15), straighten)),
            1 => (0f, new Vector3(45, 105, 151)),
            2 => (-2f, new Vector3(49, 118, 159)),
            3 => (-5f, new Vector3(54, 127, 166)),
            _ => throw new ArgumentOutOfRangeException(nameof(digit))
        };
        float weight = Mathf.SmoothStep(0, HoverShape, shape);
        var forward = (Vector3.Forward + thumbSide * Mathf.Tan(Mathf.DegToRad(spread))).Normalized();
        var hinge = forward.Cross(palm);
        Vector3 Link(Vector3 original, float angle) =>
            original.Normalized().Slerp(forward.Rotated(hinge, Mathf.DegToRad(angle)), weight) * original.Length();
        return (Link(rest.First, flex.X), Link(rest.Second, flex.Y), Link(rest.Last, flex.Z));
    }
}
