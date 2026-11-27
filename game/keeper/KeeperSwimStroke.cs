using Godot;

internal struct KeeperSwimStroke
{
    // One palm in eye space. The two nearly extended poses give the kick a short glide.
    private static readonly Vector3[] PalmPath =
    [
        new(.105f, -.18f, -.29f), new(.085f, -.17f, -.475f), new(.10f, -.16f, -.505f),
        new(.27f, -.17f, -.465f), new(.385f, -.195f, -.355f), new(.245f, -.205f, -.27f)
    ];
    // Heels draw up during the insweep, turn out, then snap together as the hands extend.
    private static readonly Vector3[] AnklePath =
    [
        new(.105f, .24f, .21f), new(.16f, .105f, .11f), new(.008f, .025f, .035f),
        new(.008f, .025f, .035f), new(.025f, .075f, .08f), new(.07f, .18f, .16f)
    ];
    // Yaw of the fingertips, pitch of the fingertips, outward roll of the palm (degrees).
    // The samples coincide with gather, extension, glide, catch, wide pull and insweep on PalmPath.
    private static readonly Vector3[] WristAngles =
    [
        new(-16, 4, -40), new(-5, 1, -15), new(3, -2, 4),
        new(20, -12, 40), new(12, -24, 51), new(-25, -10, -13)
    ];
    internal float Water { get; private set; }
    internal float Dive { get; private set; }
    private float _phase, _effort, _lift, _pitch;
    private Vector2 _heading;

    internal void Advance(PatrolPlayer player, Vector3 travel, float dt)
    {
        var medium = player.Piloting ? SurveyWalker.Medium.Land : player.CurrentMedium;
        Water = Mathf.MoveToward(Water, medium == SurveyWalker.Medium.Land ? 0 : 1, 3.5f * dt);
        Dive = Mathf.MoveToward(Dive, medium == SurveyWalker.Medium.Diving ? 1 : 0, 3f * dt);
        float blend = 1 - Mathf.Exp(-5 * dt);
        var horizontal = new Vector2(travel.X, travel.Z);
        _heading = _heading.Lerp(horizontal.Normalized(), blend);
        float speed = (horizontal.Length() + .4f * Mathf.Abs(travel.Y) * Dive) / SurveyWalker.SwimSpeed;
        _effort = Mathf.Lerp(_effort, Mathf.Clamp(speed, 0, 1), blend);
        _lift = Mathf.Lerp(_lift, Mathf.Clamp(travel.Y / SurveyWalker.DiveSpeed, -1, 1), blend);
        _pitch = player.VoyagePitch;
        _phase = Mathf.PosMod(_phase + dt * (2.25f + 2.1f * _effort + .35f * Mathf.Abs(_lift)), Mathf.Tau);
    }

    internal float BodyPitch => -Water * (.15f + .45f * Mathf.Clamp(_effort, 0, 1))
        - Dive * (.35f - .27f * _lift);

    internal KeeperPalmPose Palm(KeeperHand hand, float eyeHeight)
    {
        float side = hand == KeeperHand.Left ? -1 : 1;
        float sweep = Mathf.Sin(_phase), draw = Mathf.Cos(_phase);
        var tread = new Vector3(.29f + .055f * sweep, -.22f + .024f * draw, -.32f - .05f * draw);
        var point = tread.Lerp(SamplePath(PalmPath), _effort);
        point.X *= side;
        point.X += .07f * _heading.X * _effort;
        point.Z += .055f * Mathf.Max(0, _heading.Y) * _effort;
        // The prone shoulders sit farther behind the eyes than they do at the surface.
        point += new Vector3(0, -.025f, .047f) * Dive;
        var pitch = new Basis(Vector3.Right, Dive * (.26f * _pitch + .29f * _lift));
        var angles = new Vector3(14 * sweep, -10, 28 * sweep).Lerp(SamplePath(WristAngles), _effort);
        var fingers = Vector3.Forward.Rotated(Vector3.Right, Mathf.DegToRad(angles.Y))
            .Rotated(Vector3.Up, Mathf.DegToRad(-side * angles.X));
        var palmFace = Vector3.Down.Slide(fingers).Normalized().Rotated(fingers, Mathf.DegToRad(-side * angles.Z));
        var basis = KeeperArmSolver.SurfaceBasis(hand, -palmFace, fingers);
        float catchLoad = .5f + .5f * Mathf.Cos(_phase - 4 * Mathf.Tau / PalmPath.Length);
        float cup = Mathf.Lerp(.34f + .14f * sweep, catchLoad * catchLoad, _effort);
        return new(new(pitch * basis, pitch * point + Vector3.Up * eyeHeight), KeeperGrip.Swim,
            Source: KeeperHandPoseSource.Swim, SwimCup: cup);
    }

    internal Vector3 Kick(float side)
    {
        var tread = new Vector3(.035f * side * Mathf.Cos(_phase), .15f + .095f * side * Mathf.Sin(_phase),
            .09f + .12f * side * Mathf.Cos(_phase));
        var kick = SamplePath(AnklePath);
        kick.X *= side;
        return tread.Lerp(kick, _effort);
    }

    private Vector3 SamplePath(Vector3[] points)
    {
        float progress = _phase * (points.Length / Mathf.Tau);
        int i = (int)progress, n = points.Length;
        return points[i % n].CubicInterpolate(points[(i + 1) % n], points[(i + n - 1) % n],
            points[(i + 2) % n], progress - i);
    }
}
