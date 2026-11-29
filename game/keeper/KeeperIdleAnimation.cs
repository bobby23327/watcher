using Godot;
using System;

internal static class KeeperIdleAnimation
{
    internal const float Duration = 8.4f;

    private const float PelvisBend = .019f;
    private const float ShoulderFollow = .16f;
    private const float HipFollow = .25f;
    private const float RadioFollow = .34f;
    private const float LanternFollow = .43f;
    private const float BreathLead = .90f;

    internal static KeeperMotionFrame Sample(float seconds, Transform3D radioCarry, Transform3D lanternCarry)
    {
        if (!float.IsFinite(seconds)) throw new ArgumentOutOfRangeException(nameof(seconds));
        float time = Mathf.PosMod(seconds, Duration);
        float breath = Breath(time);
        float anticipation = Envelope(time, .95f, 1.55f, 1.68f, 2.16f);
        float look = Horizon(time);
        float focus = Envelope(time, 2.28f, 2.80f, 3.18f, 3.94f);
        float shoulders = Horizon(time - ShoulderFollow);
        float weight = Horizon(time - HipFollow);
        float settle = Envelope(time, 4.06f, 4.88f, 5.02f, 5.96f);

        var pelvis = new Vector3(.028f * weight - .009f * settle,
            -PelvisBend + .008f * breath - .008f * anticipation - .009f * settle,
            .008f * anticipation - .011f * weight + .008f * settle);
        var hips = new Vector3(.025f * anticipation - .021f * weight + .027f * settle,
            -.028f * weight, -.028f * weight + .010f * settle);
        var chest = new Vector3(.031f * breath - .025f * anticipation + .021f * shoulders - .035f * settle,
            .016f * anticipation - .061f * shoulders, .024f * shoulders + .010f * settle);
        var head = new Vector3(.062f * look + .024f * focus - .059f * anticipation - .046f * settle,
            .049f * anticipation - .410f * look - .047f * focus, .029f * look - .021f * anticipation);

        return new(pelvis, hips, chest, head, default, default,
            RadioPalm(time, radioCarry), LanternPalm(time, lanternCarry));
    }

    private static Transform3D RadioPalm(float time, Transform3D carry)
    {
        float follow = Horizon(time - RadioFollow);
        float breath = Breath(time - RadioFollow);
        float resettle = Envelope(time, 3.83f, 4.48f, 4.63f, 5.62f);
        var offset = new Vector3(.020f * follow + .004f * resettle,
            .009f * breath - .006f * follow - .014f * resettle, .018f * follow + .012f * resettle);
        var angles = new Vector3(-.028f * follow + .043f * resettle, -.054f * follow, -.026f * resettle);
        return OffsetCarry(carry, offset, angles);
    }

    private static Transform3D LanternPalm(float time, Transform3D carry)
    {
        float follow = Horizon(time - LanternFollow);
        float breath = Breath(time - LanternFollow);
        float resettle = Envelope(time, 4.48f, 5.10f, 5.24f, 6.42f);
        var offset = new Vector3(.030f * follow - .012f * resettle,
            .005f * breath - .014f * follow - .017f * resettle, .008f * follow + .018f * resettle);
        var angles = new Vector3(.018f * follow - .026f * resettle, -.040f * follow, -.037f * follow + .026f * resettle);
        return OffsetCarry(carry, offset, angles);
    }

    private static Transform3D OffsetCarry(Transform3D carry, Vector3 offset, Vector3 angles) =>
        new(Basis.FromEuler(angles) * carry.Basis, carry.Origin + offset);

    private static float Horizon(float time) => Envelope(time, 1.66f, 2.41f, 3.53f, 4.65f);

    private static float Breath(float time)
    {
        // The first inhale crosses the loop seam and the second has a shallower peak.
        float phase = Mathf.PosMod(time + BreathLead, Duration);
        return Envelope(phase, .17f, 1.70f, 1.79f, 3.13f) + .69f * Envelope(phase, 4.88f, 6.72f, 6.76f, 8.05f);
    }

    private static float Envelope(float time, float riseFrom, float riseTo, float fallFrom, float fallTo) =>
        Ease(riseFrom, riseTo, time) * (1 - Ease(fallFrom, fallTo, time));

    private static float Ease(float from, float to, float time)
    {
        // Zero acceleration at the envelope boundaries keeps the gradual handoffs smooth.
        float t = Mathf.Clamp((time - from) / (to - from), 0, 1);
        return t * t * t * (t * (6 * t - 15) + 10);
    }
}
