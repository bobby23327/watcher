using Godot;

internal static class KeeperTraversalMotion
{
    private const float FullBraceFallSpeed = 6f;
    private const float LandingCompressionSeconds = .075f;
    private const float LandingRecoverySeconds = .39f;

    internal static KeeperMotionFrame Ladder(float phase, Transform3D radio, Transform3D lantern)
    {
        float reach = Mathf.Sin(phase);
        float load = Mathf.Cos(phase);
        float draw = Mathf.Cos(phase * 2 - .55f);
        return new(
            new(-.024f * load, -.053f + .017f * draw, -.060f + .013f * draw),
            new(-.071f, -.058f * reach, .048f * load),
            new(-.14f - .044f * draw, .091f * reach, -.063f * load),
            new(.096f + .028f * draw, -.028f * reach, -.024f * load),
            LadderBoot(-1, reach), LadderBoot(1, reach), radio, lantern);
    }

    internal static KeeperMotionFrame Air(float seconds, Vector3 travel, Transform3D radio, Transform3D lantern)
    {
        float released = Mathf.SmoothStep(0, .18f, seconds);
        float rising = Mathf.SmoothStep(.10f, SurveyWalker.JumpSpeed, travel.Y);
        float fall = Mathf.SmoothStep(.14f, FullBraceFallSpeed, -travel.Y);
        float tuck = released * (1 - Mathf.SmoothStep(.60f, 3.65f, -travel.Y));
        float brace = released * Mathf.SmoothStep(1.05f, 4.05f, -travel.Y);
        var direction = (travel.Slide(Vector3.Up) / 3.6f).LimitLength(1f);
        float pitch = .081f * rising - .12f * brace;
        float sway = direction.X * released;
        return new(
            new(-.018f * sway, -.038f * tuck - .018f * fall, -.033f * brace),
            new(pitch, -.046f * tuck, .052f * sway + .035f * tuck),
            new(-.092f * rising - .13f * brace, .072f * tuck, -.093f * sway - .040f * tuck),
            new(.10f * brace - .040f * rising, -.019f * tuck, .035f * sway),
            AirBoot(-1, direction, tuck, brace), AirBoot(1, direction, tuck, brace),
            FloatPalm(radio, -1, tuck, fall), FloatPalm(lantern, 1, tuck, fall));
    }

    internal static KeeperMotionFrame Land(KeeperMotionFrame current, float age, float strength)
    {
        float absorb = strength * Mathf.SmoothStep(0, LandingCompressionSeconds, age) *
            (1 - Mathf.SmoothStep(LandingCompressionSeconds, .26f, age));
        float recover = strength * Mathf.SmoothStep(.17f, .25f, age) *
            (1 - Mathf.SmoothStep(.25f, LandingRecoverySeconds, age));
        return current with
        {
            PelvisOffset = current.PelvisOffset + new Vector3(0, -.115f * absorb + .016f * recover, .035f * absorb),
            PelvisAngles = current.PelvisAngles + Vector3.Right * (.12f * absorb),
            ChestAngles = current.ChestAngles + Vector3.Right * (-.30f * absorb + .052f * recover),
            HeadAngles = current.HeadAngles + Vector3.Right * (-.074f * absorb + .10f * recover),
        };
    }

    private static KeeperMotionFoot LadderBoot(float side, float reach) =>
        new(new(.010f * side, .155f + .075f * side * reach, -.242f + .026f * side * reach), -.060f);

    private static KeeperMotionFoot AirBoot(float side, Vector3 direction, float tuck, float brace)
    {
        var offset = new Vector3(side * (.022f * tuck + .052f * brace),
            (.115f + .049f * side) * tuck + .023f * brace, .095f * side * tuck - .044f * brace);
        offset += direction * (.075f * tuck + .120f * brace);
        return new(offset, (.23f - .08f * side) * tuck - .16f * brace);
    }

    private static Transform3D FloatPalm(Transform3D palm, float side, float tuck, float fall)
    {
        var offset = new Vector3(side * (.052f * tuck + .10f * fall),
            .082f * tuck + .044f * fall, -.026f * tuck - .034f * fall);
        var wrist = Basis.FromEuler(new(-.14f * tuck + .10f * fall, side * .085f * fall, side * .09f * tuck));
        return new(wrist * palm.Basis, palm.Origin + offset);
    }
}
