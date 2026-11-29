using Godot;

internal static class KeeperWalkAnimation
{
    internal const float Duration = 1.22f;
    internal const float Speed = .92f;
    private const float StrideLength = Speed * Duration;
    internal const float StanceEnd = .61f;
    private const float HeelRollEnd = .13f;
    private const float ToeRollStart = .43f;
    private const float HeelStrikePitch = .20f;
    private const float ToeOffPitch = -.48f;
    private const float HeelStrikeReach = .31f;
    private const float SwingClearance = .086f;
    private static readonly Vector3 LanternBesideThigh = new(.080f, -.247f, .131f);

    internal static KeeperMotionFrame Sample(float seconds, Transform3D radioCarry, Transform3D lanternCarry)
    {
        float phase = Mathf.PosMod(seconds, Duration) / Duration;
        float stride = phase * Mathf.Tau;
        float load = Mathf.Sin(stride - .12f);
        float contact = Mathf.Cos(2 * stride - .50f);
        var pelvisOffset = new Vector3(.006f - .031f * load, -.044f - .024f * contact + .004f * load,
            -.016f - .009f * Mathf.Sin(2 * stride - .28f));
        var pelvisAngles = new Vector3(-.034f + .013f * contact, -.109f * Mathf.Cos(stride - .06f), -.054f * load);
        var chestAngles = new Vector3(-.035f + .019f * contact, .161f * Mathf.Cos(stride - .18f),
            -.014f - .71f * pelvisAngles.Z);
        var gaze = new Vector3(-.052f - .015f * Mathf.Sin(2 * stride - .60f),
            .040f * Mathf.Sin(stride - .81f), .009f * load);
        var headAngles = gaze - pelvisAngles - chestAngles;
        return new(pelvisOffset, pelvisAngles, chestAngles, headAngles,
            Foot(phase, -1), Foot(Mathf.PosMod(phase + .5f, 1), 1),
            Radio(radioCarry, stride, load, pelvisOffset), Lantern(lanternCarry, stride, load, pelvisOffset));
    }

    internal static KeeperMotionFoot Foot(float phase, float side)
    {
        float z = StrideLength * phase - HeelStrikeReach;
        float x = -.018f * side;
        if (phase <= StanceEnd)
        {
            float heel = HeelStrikePitch * (1 - Mathf.SmoothStep(0, HeelRollEnd, phase));
            float toe = ToeOffPitch * Mathf.SmoothStep(ToeRollStart, StanceEnd, phase);
            return new(new(x, 0, z), heel + toe);
        }

        // Advance one stride in world space while matching the planted velocity at both ends.
        float swing = (phase - StanceEnd) / (1 - StanceEnd);
        z -= StrideLength * SmoothTravel(swing);
        float lift = Mathf.Sin(Mathf.Pi * swing);
        lift *= lift;
        float y = SwingClearance * lift * (1.23f - .46f * swing);
        x += .027f * side * lift;
        float pitch = Mathf.Lerp(ToeOffPitch, HeelStrikePitch, Mathf.SmoothStep(.09f, .86f, swing));
        pitch -= .054f * Mathf.SmoothStep(0, .12f, swing) * (1 - Mathf.SmoothStep(.12f, .38f, swing));
        return new(new(x, y, z), pitch);
    }

    private static float SmoothTravel(float t) => t * t * t * (t * (6 * t - 15) + 10);

    private static Transform3D Radio(Transform3D carry, float stride, float load, Vector3 pelvis)
    {
        float reach = Mathf.Cos(stride - .10f);
        var offset = new Vector3(-.012f * load, .018f + .51f * pelvis.Y - .009f * reach,
            -.015f + .028f * reach + .30f * pelvis.Z);
        var angles = new Vector3(.012f + .023f * Mathf.Cos(2 * stride - .70f),
            .017f - .027f * reach, -.023f + .021f * load);
        return new(Basis.FromEuler(angles) * carry.Basis, carry.Origin + offset);
    }

    private static Transform3D Lantern(Transform3D carry, float stride, float load, Vector3 pelvis)
    {
        float reach = Mathf.Cos(stride - .24f);
        float followThrough = Mathf.Sin(stride - .41f);
        float lift = .020f * reach + .013f * reach * reach;
        var offset = LanternBesideThigh + new Vector3(-.012f * load + .009f * (1 - reach * reach),
            .43f * pelvis.Y + lift, -.128f * reach + .011f * Mathf.Sin(2 * stride - .30f));
        var angles = new Vector3(-.080f + .052f * followThrough, -.650f + .192f * reach, .015f * load);
        return new(Basis.FromEuler(angles) * carry.Basis, carry.Origin + offset);
    }
}
