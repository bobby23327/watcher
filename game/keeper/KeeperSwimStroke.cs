using Godot;

internal struct KeeperSwimStroke
{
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
        _effort = Mathf.Lerp(_effort, Mathf.Clamp(speed, 0, 1.25f), blend);
        _lift = Mathf.Lerp(_lift, Mathf.Clamp(travel.Y / SurveyWalker.DiveSpeed, -1, 1), blend);
        _pitch = player.VoyagePitch;
        _phase = Mathf.PosMod(_phase + dt * (2.25f + 2.35f * _effort + .45f * Mathf.Abs(_lift)), Mathf.Tau);
    }

    internal float BodyPitch => -Water * (.15f + .45f * Mathf.Clamp(_effort, 0, 1))
        - Dive * (.35f - .27f * _lift);

    internal Transform3D Palm(KeeperHand hand, float eyeHeight)
    {
        float side = hand == KeeperHand.Left ? -1 : 1;
        float phase = _phase + (side < 0 ? Mathf.Pi : 0);
        float reach = .5f + .5f * Mathf.Cos(phase), catchPhase = Mathf.Sin(phase);
        // Treading sculls near the ribs. The travelling stroke catches out front,
        // pulls underneath, then recovers around the side just above the surface.
        var tread = new Vector3(side * (.29f + .065f * catchPhase), -.215f + .056f * reach, -.29f - .12f * reach);
        var crawl = new Vector3(side * (.24f + .17f * (1-reach) + .04f * catchPhase),
            -.19f - .16f * catchPhase - .07f * Dive, -.10f - .43f * reach);
        var point = tread.Lerp(crawl, Mathf.Clamp(_effort + .30f * Dive, 0, 1));
        point.X += .115f * _heading.X * reach;
        point.Z += .21f * Mathf.Max(0, _heading.Y) * (reach - .5f);
        point.Y += .065f * Mathf.Max(0, _heading.Y) * catchPhase;
        point = new Basis(Vector3.Right, Dive * (.26f * _pitch + .29f * _lift)) * point + Vector3.Up * eyeHeight;
        var normal = new Vector3(-side * .25f - .26f * _heading.X, .48f,
            -.75f * catchPhase * (1 - 1.8f * Mathf.Max(0,_heading.Y))).Normalized();
        var fingers = new Vector3(side * .35f * (1-reach), -.32f * catchPhase, -1);
        return new(KeeperArmSolver.SurfaceBasis(hand, normal, fingers), point);
    }

    internal Vector3 Kick(float side) => new(.035f * side * Mathf.Cos(_phase),
        .15f + .095f * side * Mathf.Sin(_phase), .09f + .12f * side * Mathf.Cos(_phase));
}
