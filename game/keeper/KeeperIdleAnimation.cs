using Godot;
using System;

internal static class KeeperIdleAnimation
{
    internal const float Duration = 8.4f;

    private const float SettledPelvis = .022f;
    private const float ShoulderDelay = .24f, LanternDelay = .38f;

    internal static KeeperMotionFrame Sample(float seconds, Transform3D radioCarry, Transform3D lanternCarry)
    {
        if (!float.IsFinite(seconds)) throw new ArgumentOutOfRangeException(nameof(seconds));
        float time = Mathf.PosMod(seconds, Duration);
        float breath = Breath(time);
        float check = CheckRadio(time);
        float look = Window(time, 1.31f, 2.53f, 3.65f, 4.75f);
        float refocus = Window(time, 3.92f, 4.64f, 4.98f, 5.92f);
        float turn = Window(time - ShoulderDelay, 1.55f, 2.80f, 3.97f, 5.22f);
        float load = Bearing(time);
        float settle = Window(time, 4.85f, 5.51f, 5.63f, 6.58f);

        var pelvis = new Vector3(-.009f + .045f * load - .014f * settle,
            -SettledPelvis + .008f * breath - .006f * load - .012f * settle,
            .006f * check + .012f * load - .010f * settle);
        var hips = new Vector3(.028f * load - .020f * settle, -.034f * load, -.044f * load + .020f * settle);
        var chest = new Vector3(.038f * breath - .040f * check - .017f * load,
            .033f * check - .066f * turn + .022f * settle, .031f * load - .023f * settle);
        var head = new Vector3(-.028f - .111f * check + .087f * look - .016f * refocus,
            .136f * check - .385f * look + .126f * refocus, -.029f * check + .034f * look + .038f * refocus);

        return new(pelvis, hips, chest, head, default, default,
            RadioPalm(time, radioCarry), LanternPalm(time, lanternCarry));
    }

    private static Transform3D RadioPalm(float time, Transform3D carry)
    {
        float check = CheckRadio(time - .10f);
        float load = Bearing(time - .17f);
        var offset = new Vector3(.004f + .015f * check + .012f * load,
            -.027f + .024f * check + .008f * Breath(time - .28f), .019f - .023f * check + .018f * load);
        var angles = new Vector3(-.17f + .10f * check, .045f + .064f * load, .050f + .028f * check);
        return OffsetCarry(carry, offset, angles);
    }

    private static Transform3D LanternPalm(float time, Transform3D carry)
    {
        float load = Bearing(time - LanternDelay);
        float release = Window(time, 4.73f, 5.38f, 5.62f, 6.96f);
        var offset = new Vector3(.008f + .021f * load - .011f * release,
            -.025f - .016f * load + .007f * release, .017f + .023f * load - .016f * release);
        var angles = new Vector3(.021f * load - .047f * release, -.105f - .070f * load, -.043f * load + .030f * release);
        return OffsetCarry(carry, offset, angles);
    }

    private static Transform3D OffsetCarry(Transform3D carry, Vector3 offset, Vector3 angles) =>
        new(Basis.FromEuler(angles) * carry.Basis, carry.Origin + offset);

    private static float CheckRadio(float time) => Window(time, .61f, 1.21f, 1.42f, 2.07f);

    private static float Bearing(float time) => Window(time, 1.61f, 2.97f, 4.02f, 5.54f);

    private static float Breath(float time)
    {
        // A shallow breath carries over the seam. The longer exhale accompanies the scan.
        float breathTime = Mathf.PosMod(time + .82f, Duration);
        return .62f * Window(breathTime, .18f, 1.51f, 1.58f, 2.69f)
            + Window(breathTime, 2.74f, 3.55f, 3.72f, 5.62f)
            + .39f * Window(breathTime, 6.29f, 7.17f, 7.26f, 8.21f);
    }

    private static float Window(float time, float riseFrom, float riseTo, float fallFrom, float fallTo) =>
        Ease(riseFrom, riseTo, time) * (1 - Ease(fallFrom, fallTo, time));

    private static float Ease(float from, float to, float time)
    {
        // Zero acceleration at the envelope boundaries keeps the gradual handoffs smooth.
        float t = Mathf.Clamp((time - from) / (to - from), 0, 1);
        return t * t * t * (t * (6 * t - 15) + 10);
    }
}
