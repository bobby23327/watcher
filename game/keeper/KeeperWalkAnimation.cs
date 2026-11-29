using Godot;

internal static class KeeperWalkAnimation
{
    internal const float Duration = 1.22f;
    internal const float Speed = .92f;
    private const float StrideLength = Speed * Duration;
    internal const float StanceEnd = .61f;
    private const float HeelRollEnd = .13f;
    private const float ToeRollStart = .43f;
    private const float HeelStrikePitch = .218f;
    private const float ToeOffPitch = -.455f;
    private const float HeelStrikeReach = .32f;
    private const float SwingClearance = .083f;
    private static readonly Vector3 LanternBesideThigh = new(.060f, -.247f, .164f);

    internal static KeeperMotionFrame Sample(float seconds, Transform3D radioCarry, Transform3D lanternCarry)
    {
        float phase = Mathf.PosMod(seconds, Duration) / Duration;
        float other = Mathf.PosMod(phase + .5f, 1);
        float stride = phase * Mathf.Tau;
        float bearing = Support(phase) - Support(other);
        float impact = Absorb(phase) + .81f * Absorb(other);
        float rise = Passing(phase) + .89f * Passing(other);
        float turn = Mathf.Cos(stride - .18f);
        var pelvisOffset = new Vector3(.008f - .039f * bearing, -.056f - .022f * impact + .027f * rise,
            -.016f + .013f * impact - .011f * rise);
        var pelvisAngles = new Vector3(-.035f - .019f * impact + .025f * rise,
            -.094f * turn, -.053f * bearing);
        var chestAngles = new Vector3(-.021f - .030f * impact + .016f * rise,
            .138f * Mathf.Cos(stride - .45f) - .018f, .034f * bearing - .012f);
        var gaze = new Vector3(-.052f - .014f * impact + .009f * rise,
            .025f * Mathf.Sin(stride - .78f), -.011f * bearing);
        var headAngles = gaze - pelvisAngles - chestAngles;
        return new(pelvisOffset, pelvisAngles, chestAngles, headAngles,
            Foot(phase, -1), Foot(other, 1),
            Radio(radioCarry, stride, bearing, pelvisOffset), Lantern(lanternCarry, stride, bearing, pelvisOffset));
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

        // Match the planted velocity at toe-off and heel-strike while traveling one stride.
        float swing = (phase - StanceEnd) / (1 - StanceEnd);
        z -= StrideLength * SmoothTravel(swing);
        float lift = Mathf.Sin(Mathf.Pi * swing);
        lift *= lift;
        float y = SwingClearance * lift * (1.27f - .54f * swing);
        x += (.021f + .006f * side) * side * lift;
        float pitch = Mathf.Lerp(ToeOffPitch, HeelStrikePitch, Mathf.SmoothStep(.04f, .86f, swing));
        pitch -= .042f * Window(swing, 0, .10f, .13f, .31f);
        return new(new(x, y, z), pitch);
    }

    private static float Support(float phase) => Window(phase, .025f, .19f, .29f, StanceEnd);

    private static float Absorb(float phase) => Window(phase, 0, .082f, .11f, .24f);

    private static float Passing(float phase) => Window(phase, .13f, .28f, .34f, .51f);

    private static float Window(float phase, float start, float rise, float fall, float end) =>
        Mathf.SmoothStep(start, rise, phase) - Mathf.SmoothStep(fall, end, phase);

    private static float SmoothTravel(float t) => t * t * t * (t * (6 * t - 15) + 10);

    private static Transform3D Radio(Transform3D carry, float stride, float bearing, Vector3 pelvis)
    {
        float reach = Mathf.Cos(stride - .37f);
        var offset = new Vector3(.010f - .015f * bearing, -.016f + .24f * pelvis.Y + .011f * reach,
            .018f + .041f * reach + .25f * pelvis.Z);
        var angles = new Vector3(-.026f - .032f * reach, -.059f - .045f * reach, -.015f + .036f * bearing);
        return new(Basis.FromEuler(angles) * carry.Basis, carry.Origin + offset);
    }

    private static Transform3D Lantern(Transform3D carry, float stride, float bearing, Vector3 pelvis)
    {
        float phase = stride - .49f;
        float reach = Mathf.Cos(phase);
        float followThrough = Mathf.Sin(phase);
        var offset = LanternBesideThigh + new Vector3(-.013f * bearing + .012f * followThrough * followThrough,
            .36f * pelvis.Y + .010f * reach + .016f * reach * reach,
            -.118f * reach + .022f * Mathf.Sin(2 * phase));
        var angles = new Vector3(-.073f + .088f * followThrough, -.584f + .175f * reach, -.025f * bearing);
        return new(Basis.FromEuler(angles) * carry.Basis, carry.Origin + offset);
    }
}
