using Godot;

internal static class KeeperRadioAnimation
{
    internal const float Duration = 5.20f;
    private const float RaiseStart = .48f, AimArrival = 1.29f;
    internal const float TransmitStart = 1.38f, TransmitEnd = 2.58f, LowerStart = 2.76f;
    private const float ListenArrival = 3.35f, RecoverStart = 3.95f;
    internal const float RecoverEnd = 4.78f;

    // The grille sits below the lips and the antenna rolls outward to clear the brim.
    private static readonly Vector3 AimPosition = new(-.211f, 1.434f, -.146f);
    private static readonly Vector3 AimAngles = new(.92f, .19f, .44f);

    internal static KeeperMotionFrame Sample(float seconds, Transform3D radioCarry, Transform3D lanternCarry)
    {
        float glance = Window(seconds, .18f, RaiseStart, .61f, 1.13f);
        float lean = Window(seconds, .36f, AimArrival, LowerStart, ListenArrival);
        float listen = Window(seconds, 2.69f, ListenArrival, RecoverStart, RecoverEnd);
        float phrase = Accent(seconds, 1.52f, 1.73f, 1.94f) + .65f * Accent(seconds, 2.07f, 2.30f, 2.53f);
        float nod = Accent(seconds, 3.43f, 3.64f, 3.88f);
        var pelvis = new Vector3(.018f, -.009f, .013f) * glance + new Vector3(-.022f, -.014f, -.021f) * lean
            + new Vector3(.020f, -.010f, .008f) * listen;
        var hips = new Vector3(-.015f, .033f, -.032f) * glance + new Vector3(-.012f, -.042f, .035f) * lean
            + new Vector3(-.019f, -.032f, -.025f) * listen;
        var chest = new Vector3(-.057f, .044f, .025f) * glance + new Vector3(-.058f, -.090f, .055f) * lean
            + new Vector3(-.018f, -.054f, .019f) * listen + new Vector3(-.019f, .010f, .005f) * phrase;
        var head = new Vector3(-.24f, .28f, .05f) * glance + new Vector3(-.085f, .255f, .010f) * lean
            + new Vector3(.035f, -.245f, .12f) * listen + new Vector3(-.035f, .012f, .004f) * phrase
            + new Vector3(-.11f, .018f, -.013f) * nod;

        return new(pelvis, hips, chest, head, default, default,
            RadioTarget(seconds, radioCarry, glance, phrase), LanternTarget(seconds, lanternCarry, glance),
            Transmit: seconds >= TransmitStart && seconds < TransmitEnd);
    }

    private static Transform3D RadioTarget(float seconds, Transform3D carry, float glance, float phrase)
    {
        var aim = new Transform3D(
            Basis.FromEuler(AimAngles + new Vector3(.019f, .023f, -.014f) * phrase),
            AimPosition + new Vector3(-.004f, .006f, -.006f) * phrase);
        if (seconds < LowerStart)
        {
            var gather = Offset(carry, new Vector3(.11f, -.04f, .04f) * glance, new Vector3(-.012f, -.023f, .016f) * glance);
            return ArcedBlend(gather, aim, Mathf.SmoothStep(RaiseStart, AimArrival, seconds), new(-.048f, 0, -.055f));
        }

        var listenPosition = carry.Origin.Lerp(new(-.276f, 1.284f, -.282f), .66f);
        var lowered = new Transform3D(Basis.FromEuler(new(.24f, .13f, .09f)) * carry.Basis, listenPosition);
        if (seconds < RecoverStart)
            return ArcedBlend(aim, lowered, Mathf.SmoothStep(LowerStart, ListenArrival, seconds), new(-.029f, -.016f, -.046f));

        return ArcedBlend(lowered, carry, Mathf.SmoothStep(RecoverStart, RecoverEnd, seconds), new(-.014f, -.012f, -.013f));
    }

    private static Transform3D LanternTarget(float seconds, Transform3D carry, float glance)
    {
        float trail = Window(seconds, .57f, 1.41f, 2.80f, 3.53f);
        float settle = Window(seconds, 2.95f, 3.57f, 4.01f, RecoverEnd);
        var position = new Vector3(.010f, -.006f, .009f) * glance + new Vector3(.024f, -.021f, .020f) * trail
            + new Vector3(-.019f, .008f, -.027f) * settle;
        var angles = new Vector3(-.06f, .024f, -.061f) * trail + new Vector3(.048f, -.019f, .071f) * settle;
        return Offset(carry, angles, position);
    }

    private static Transform3D ArcedBlend(Transform3D from, Transform3D to, float weight, Vector3 arc)
    {
        if (weight <= 0) return from;
        if (weight >= 1) return to;
        return from.InterpolateWith(to, weight).Translated(arc * (4 * weight * (1 - weight)));
    }

    private static Transform3D Offset(Transform3D pose, Vector3 angles, Vector3 position) =>
        new(Basis.FromEuler(angles) * pose.Basis, pose.Origin + position);

    private static float Window(float seconds, float enter, float arrive, float leave, float exit) =>
        Mathf.SmoothStep(enter, arrive, seconds) - Mathf.SmoothStep(leave, exit, seconds);

    private static float Accent(float seconds, float enter, float peak, float exit) =>
        Window(seconds, enter, peak, peak, exit);
}
