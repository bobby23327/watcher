using Godot;

internal struct KeeperSwimStroke
{
    private const float CruisePeriod = 1.45f, TreadPeriod = 1.52f;
    private const float RecoveryStart = .66f;
    private const float WaterBlendRate = 3.5f, DiveBlendRate = 3f, TravelResponse = 6f;
    private const float TreadPitch = -16f;
    private const float MinimumPalmSpread = .076f;

    // The palm track stores eye-relative position and cup. The wrist track stores fingertip yaw,
    // pitch and palm roll. The boot track stores standing offset and pitch. The torso track
    // follows pelvis pitch, chest pitch, chin lift and heave. Positions use metres and angles use degrees.
    private readonly record struct StrokePose(Vector4 Palm, Vector3 Wrist, Vector4 Boot, Vector4 Torso);
    private readonly record struct StrokeKey(float Phase, StrokePose Pose);

    private static readonly StrokeKey[] Cruise =
    [
        // Hold the streamlined pose, then release the hands before the legs fold.
        new(0, new(new(.096f, -.288f, -.483f, .02f), new(1, 2, 4),
            new(-.025f, .012f, .021f, -47), new(-48, -7, 1, -.022f))),
        new(.20f, new(new(.118f, -.304f, -.474f, .10f), new(10, -5, 17),
            new(-.023f, .014f, .025f, -39), new(-47, -4, 2, -.020f))),
        // Catch and press. The chest rises as the palms turn back and the heels draw up.
        new(.34f, new(new(.333f, -.347f, -.432f, .69f), new(31, -14, 53),
            new(-.012f, .051f, .060f, -24), new(-44, 1, 5, -.013f))),
        new(.50f, new(new(.410f, -.382f, -.364f, .94f), new(20, -22, 54),
            new(.027f, .133f, .142f, -5), new(-40, 5, 9, .009f))),
        // Gather in front of the chest, then shoot the hands forward while the feet push out.
        new(RecoveryStart, new(new(.151f, -.337f, -.261f, .38f), new(-28, 5, -51),
            new(.078f, .237f, .190f, 15), new(-37, 6, 10, .025f))),
        new(.77f, new(new(.101f, -.325f, -.372f, .09f), new(-14, 1, -23),
            new(.129f, .183f, .186f, 22), new(-42, -2, 5, .006f))),
        // The ankles close and extend just after the hands find the glide again.
        new(.89f, new(new(.091f, -.289f, -.477f, .03f), new(-1, 1, -1),
            new(.033f, .048f, .070f, -30), new(-48, -6, 0, -.018f)))
    ];

    internal float Water { get; private set; }
    internal float Dive { get; private set; }
    private float _cruisePhase, _treadPhase, _effort, _lift, _lookPitch, _surfaceHeight;
    private Vector2 _heading;
    private StrokePose _stroke;

    internal void Advance(PatrolPlayer player, Vector3 travel, float dt)
    {
        var medium = player.Piloting ? SurveyWalker.Medium.Land : player.CurrentMedium;
        bool swimming = medium != SurveyWalker.Medium.Land;
        bool diving = medium == SurveyWalker.Medium.Diving;
        Water = Mathf.MoveToward(Water, swimming ? 1 : 0, WaterBlendRate * dt);
        Dive = Mathf.MoveToward(Dive, diving ? 1 : 0, DiveBlendRate * dt);
        float blend = 1 - Mathf.Exp(-TravelResponse * dt);
        SampleTravel(travel, swimming, diving, blend);
        float surfaceHeight = medium == SurveyWalker.Medium.Surface ? player.WaterDepth - SurveyWalker.WaterlineAtChest : 0;
        _surfaceHeight = Mathf.Lerp(_surfaceHeight, Mathf.Clamp(surfaceHeight, -.16f, .16f), blend);
        _lookPitch = Mathf.Lerp(_lookPitch, player.VoyagePitch, blend);
        _cruisePhase = Water > 0 ? Mathf.PosMod(_cruisePhase + dt / CruisePeriod, 1) : RecoveryStart;
        _treadPhase = Water > 0 ? Mathf.PosMod(_treadPhase + dt / TreadPeriod, 1) : 0;
        if (Water > 0) _stroke = SampleStroke(_cruisePhase);
    }

    private void SampleTravel(Vector3 travel, bool swimming, bool diving, float blend)
    {
        var horizontal = new Vector2(travel.X, travel.Z);
        float speed = horizontal.Length();
        var heading = horizontal / Mathf.Max(SurveyWalker.SwimSpeed, speed);
        _heading = _heading.Lerp(swimming ? heading : Vector2.Zero, blend);
        float lift = diving ? Mathf.Clamp(travel.Y / SurveyWalker.DiveSpeed, -1, 1) : 0;
        _lift = Mathf.Lerp(_lift, lift, blend);
        float travelling = Mathf.SmoothStep(.12f, .92f * SurveyWalker.SwimSpeed, speed);
        float effort = Mathf.Max(travelling, .38f * Mathf.Abs(lift));
        _effort = Mathf.Lerp(_effort, swimming ? effort : 0, blend);
    }

    private float SwimPitch => Mathf.DegToRad(Mathf.Lerp(TreadPitch, _stroke.Torso.X, _effort))
        + Dive * (-.058f + .36f * _lift);

    internal float BodyPitch => Water * SwimPitch;

    // The trunk and feet are full swimming samples. The caller blends them with the land pose.
    internal Vector3 PelvisOffset
    {
        get
        {
            float heave = Mathf.Lerp(.009f * Mathf.Cos(2 * TreadAngle(1)), _stroke.Torso.W, _effort);
            // Bringing the shoulders forward lets the palms extend without overreaching.
            float reach = _effort * Mathf.SmoothStep(.34f, .48f, -_stroke.Palm.Z);
            return new(.018f * _heading.X, heave * (1 - .58f * Dive) + .24f * _surfaceHeight, -.024f * reach);
        }
    }

    internal Vector3 ChestAngles => new(
        Mathf.DegToRad(Mathf.Lerp(2, _stroke.Torso.Y, _effort)) * (1 - .45f * Dive),
        -.11f * _heading.X, .022f * Mathf.Sin(TreadAngle(1)) * (1 - _effort) - .07f * _heading.X);

    internal Vector3 HeadAngles
    {
        get
        {
            float breathe = Mathf.DegToRad(_stroke.Torso.Z) * _effort * (1 - .78f * Dive);
            var chest = ChestAngles;
            float pitch = -.77f * SwimPitch - .68f * chest.X + .59f * _lookPitch + breathe;
            return new(Mathf.Clamp(pitch, -.42f, .88f), -.05f * _heading.X, -.35f * chest.Z);
        }
    }

    internal KeeperPalmPose Palm(KeeperHand hand, float eyeHeight)
    {
        float side = hand == KeeperHand.Left ? -1 : 1;
        float angle = TreadAngle(side), sweep = Mathf.Sin(angle), press = Mathf.Cos(angle);
        var tread = new Vector3(.276f + .068f * sweep, -.378f + .029f * press, -.307f - .045f * press);
        var stroke = new Vector3(_stroke.Palm.X, _stroke.Palm.Y, _stroke.Palm.Z);
        var point = tread.Lerp(stroke, _effort);
        point.X = side * Mathf.Max(MinimumPalmSpread, point.X) + .046f * _heading.X * _effort;
        point.Y += .48f * _surfaceHeight + .018f * Dive * (1 - Mathf.Abs(_lift));
        point.Z += .044f * Mathf.Max(0, _heading.Y) * _effort + .020f * Dive * Mathf.Max(0, -_lift);
        var pitch = new Basis(Vector3.Right, Dive * (.13f * _lookPitch + .21f * _lift));
        var wrist = new Vector3(11 + 24 * sweep, -12 - 8 * press, 24 + 29 * sweep).Lerp(_stroke.Wrist, _effort);
        float cup = Mathf.Lerp(.32f + .19f * press, Mathf.Clamp(_stroke.Palm.W, 0, 1), _effort);
        return new(new(pitch * PalmBasis(hand, side, wrist), pitch * point + Vector3.Up * eyeHeight),
            KeeperGrip.Swim, Source: KeeperHandPoseSource.Swim, SwimCup: cup);
    }

    private static Basis PalmBasis(KeeperHand hand, float side, Vector3 angles)
    {
        var fingers = Vector3.Forward.Rotated(Vector3.Right, Mathf.DegToRad(angles.Y))
            .Rotated(Vector3.Up, Mathf.DegToRad(-side * angles.X));
        var face = Vector3.Down.Slide(fingers).Normalized().Rotated(fingers, Mathf.DegToRad(-side * angles.Z));
        return KeeperArmSolver.SurfaceBasis(hand, -face, fingers);
    }

    internal KeeperMotionFoot Foot(float side)
    {
        float angle = TreadAngle(side), sweep = Mathf.Sin(angle), lift = Mathf.Cos(angle);
        var tread = new Vector3(.063f + .047f * sweep, .146f + .083f * lift, .084f + .084f * sweep);
        var stroke = new Vector3(_stroke.Boot.X, _stroke.Boot.Y, _stroke.Boot.Z);
        var offset = tread.Lerp(stroke, _effort);
        offset.X *= side;
        float pitch = Mathf.DegToRad(Mathf.Lerp(17 * sweep - 10 * lift, _stroke.Boot.W, _effort));
        return new(offset, pitch);
    }

    internal float FootYaw(float side)
    {
        float tread = .18f + .14f * Mathf.Cos(TreadAngle(side));
        float spread = Mathf.SmoothStep(.01f, .13f, _stroke.Boot.X);
        return -side * Mathf.Lerp(tread, .48f * spread, _effort);
    }

    private float TreadAngle(float side) => _treadPhase * Mathf.Tau + (side < 0 ? Mathf.Pi : 0);

    private static StrokePose SampleStroke(float phase)
    {
        int count = Cruise.Length, index = count - 1;
        while (phase < Cruise[index].Phase) index--;
        var previous = Cruise[(index + count - 1) % count];
        var start = Cruise[index];
        var end = Cruise[(index + 1) % count];
        var following = Cruise[(index + 2) % count];
        float before = previous.Phase - start.Phase;
        float duration = end.Phase - start.Phase;
        float after = following.Phase - start.Phase;
        if (before > 0) before -= 1;
        if (duration < 0) duration += 1;
        if (after < 0) after += 1;
        float weight = (phase - start.Phase) / duration;
        Vector4 Curve(Vector4 from, Vector4 to, Vector4 pre, Vector4 post) =>
            from.CubicInterpolateInTime(to, pre, post, weight, duration, before, after);
        return new(Curve(start.Pose.Palm, end.Pose.Palm, previous.Pose.Palm, following.Pose.Palm),
            start.Pose.Wrist.CubicInterpolateInTime(end.Pose.Wrist, previous.Pose.Wrist, following.Pose.Wrist,
                weight, duration, before, after),
            Curve(start.Pose.Boot, end.Pose.Boot, previous.Pose.Boot, following.Pose.Boot),
            Curve(start.Pose.Torso, end.Pose.Torso, previous.Pose.Torso, following.Pose.Torso));
    }
}
