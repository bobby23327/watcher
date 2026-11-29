using Godot;

internal static class KeeperRadioAnimation
{
    internal const float Duration = 5.20f;
    private const float RaiseStart = .48f, AimArrival = 1.29f;
    internal const float TransmitStart = 1.38f, TransmitEnd = 2.58f, LowerStart = 2.76f;
    private const float ListenArrival = 3.35f, RecoverStart = 3.95f;
    internal const float RecoverEnd = 4.78f;

    // The grille sits below the lips and the antenna rolls outward to clear the brim.
    private static readonly Vector3 AimPosition = new(-.211f, 1.439f, -.160f);
    private static readonly Vector3 AimAngles = new(.89f, .24f, .43f);

    internal static KeeperMotionFrame Sample(float seconds, Transform3D radioCarry, Transform3D lanternCarry)
    {
        float gather = Window(seconds, .08f, .41f, .60f, .99f);
        float tuck = Window(seconds, .63f, AimArrival, 2.64f, ListenArrival);
        float listen = Window(seconds, 2.90f, 3.54f, 4.00f, RecoverEnd);
        float phrase = Accent(seconds, 1.50f, 1.64f, 1.91f) + .78f * Accent(seconds, 2.00f, 2.37f, 2.56f);
        float acknowledge = Accent(seconds, 3.55f, 3.78f, 4.02f);
        var pelvis = new Vector3(.023f, -.010f, .008f) * gather + new Vector3(-.019f, -.020f, -.016f) * tuck
            + new Vector3(.015f, -.012f, .010f) * listen;
        var hips = new Vector3(-.013f, .035f, -.037f) * gather + new Vector3(.014f, -.028f, .035f) * tuck
            + new Vector3(-.024f, -.035f, -.019f) * listen;
        var chest = new Vector3(-.065f, .052f, -.017f) * gather + new Vector3(-.048f, -.054f, .044f) * tuck
            + new Vector3(.019f, -.091f, .022f) * listen + new Vector3(-.028f, .014f, .009f) * phrase;
        var head = new Vector3(-.208f, .184f, .021f) * gather + new Vector3(-.108f, .247f, .030f) * tuck
            + new Vector3(.028f, -.190f, .066f) * listen + new Vector3(-.042f, .018f, -.012f) * phrase
            + new Vector3(-.117f, -.016f, .024f) * acknowledge;

        return new(pelvis, hips, chest, head, default, default,
            RadioTarget(seconds, radioCarry, gather, phrase), LanternTarget(seconds, lanternCarry, gather),
            Transmit: seconds >= TransmitStart && seconds < TransmitEnd);
    }

    private static Transform3D RadioTarget(float seconds, Transform3D carry, float gather, float phrase)
    {
        var rest = Offset(carry, new(.010f, -.026f, .019f), new(-.030f, -.049f, 0));
        var aim = new Transform3D(
            Basis.FromEuler(AimAngles + new Vector3(.026f, -.017f, -.018f) * phrase),
            AimPosition + new Vector3(.004f, -.005f, -.005f) * phrase);
        if (seconds < LowerStart)
        {
            var prepared = Offset(rest, new Vector3(.042f, -.021f, -.024f) * gather,
                new Vector3(.037f, .080f, -.038f) * gather);
            float lift = Mathf.SmoothStep(RaiseStart, AimArrival, seconds);
            float roll = Mathf.SmoothStep(.66f, 1.24f, seconds);
            // Keep the antenna clear of the collar as the wrist rolls into aim.
            return FollowArc(prepared, aim, lift, roll, new(-.047f, .075f, -.068f), new(-.062f, -.041f, -.037f));
        }

        var listenPosition = rest.Origin.Lerp(new(-.280f, 1.267f, -.225f), .70f);
        var lowered = new Transform3D(Basis.FromEuler(new(.23f, .093f, .067f)) * carry.Basis, listenPosition);
        if (seconds < RecoverStart)
        {
            float down = Mathf.SmoothStep(LowerStart, ListenArrival, seconds);
            return FollowArc(aim, lowered, down, down, new(-.037f, -.024f, -.049f), new(-.053f, .025f, -.016f));
        }

        float restore = Mathf.SmoothStep(RecoverStart, RecoverEnd, seconds);
        return FollowArc(lowered, rest, restore, restore, new(-.026f, -.037f, -.015f), new(-.018f, -.009f, .013f));
    }

    private static Transform3D LanternTarget(float seconds, Transform3D carry, float gather)
    {
        float counterweight = Window(seconds, .61f, 1.40f, 2.91f, 3.60f);
        float release = Window(seconds, 3.09f, 3.61f, 3.96f, RecoverEnd);
        var position = new Vector3(.009f, -.053f, .043f) + new Vector3(.012f, .007f, -.013f) * gather
            + new Vector3(.021f, -.019f, .036f) * counterweight + new Vector3(-.013f, .005f, -.022f) * release;
        var angles = new Vector3(.017f, -.16f, 0) + new Vector3(-.042f, -.056f, -.036f) * counterweight
            + new Vector3(.041f, .025f, .034f) * release;
        return Offset(carry, position, angles);
    }

    private static Transform3D FollowArc(Transform3D from, Transform3D to, float travel, float roll,
        Vector3 exit, Vector3 approach) => new(from.Basis.Slerp(to.Basis, roll),
        from.Origin.BezierInterpolate(from.Origin + exit, to.Origin + approach, to.Origin, travel));

    private static Transform3D Offset(Transform3D pose, Vector3 position, Vector3 angles) =>
        new(Basis.FromEuler(angles) * pose.Basis, pose.Origin + position);

    private static float Window(float seconds, float enter, float arrive, float leave, float exit) =>
        Mathf.SmoothStep(enter, arrive, seconds) - Mathf.SmoothStep(leave, exit, seconds);

    private static float Accent(float seconds, float enter, float peak, float exit) =>
        Window(seconds, enter, peak, peak, exit);
}
