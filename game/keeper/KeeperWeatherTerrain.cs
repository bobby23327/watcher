using Godot;
using static KeeperWeatherPose;

// Slope lean, stair dip and balance on a rolling deck, all in rig space.
internal sealed class KeeperWeatherTerrain
{
    private const float MovingOnset = .15f, MovingFull = 1.2f;
    private const float FlatNormalTolerance = .025f, GradeLimit = .6f, DownhillShare = .5f;
    private const float SlopeResponse = 4f, RiseResponse = 5f, RiseNoiseFloor = .12f, TeleportRun = .5f;
    private const float SlopeShiftMeters = .012f;
    private static readonly float PelvisSlopeTilt = Mathf.DegToRad(8f), ChestSlopeTilt = Mathf.DegToRad(6f);
    private const float StairOnset = .15f, StairFull = .6f, StairDipMeters = .012f, StairResponse = 6f;
    private static readonly float StairPelvisPitch = Mathf.DegToRad(1.5f);
    // Hips ride part of the deck's tilt while the chest takes it back out, so the shoulders and head stay level.
    private const float DeckFollow = .4f, DeckResponse = 8f, DeckDropPerRadian = .06f;
    private static readonly float DeckTiltLimit = Mathf.DegToRad(10f);

    private Vector2 _slopeTilt, _worldDeckTilt, _rise;
    private float _stair;
    private Vector3 _lastFeet;
    private bool _tracking;

    internal KeeperWeatherPose Sample(in KeeperLayerContext context, float dt)
    {
        var player = context.Player;
        if (context.Reset) Seed();
        bool grounded = player.HasCurrentFloor && context.Locomotion.Mode == KeeperBaseMotion.Ground;
        var travel = context.Motion.SupportRelativeVelocity;
        float moving = Mathf.SmoothStep(MovingOnset, MovingFull, travel.Length()) * (grounded ? 1 : 0);
        bool deck = grounded && GodotObject.IsInstanceValid(player.SupportingBody);
        var normal = grounded ? player.GetFloorNormal() : Vector3.Up;
        var direction = travel.Normalized();
        bool tread = grounded && !deck && Planar(normal).LengthSquared() <= FlatNormalTolerance * FlatNormalTolerance;
        ObserveRise(player.GlobalPosition, tread, dt);
        var (grade, stair) = Grade(-normal.Dot(direction));
        float lean = Mathf.Clamp(grade, -GradeLimit, GradeLimit) * (grade > 0 ? 1 : DownhillShare) * moving;
        _slopeTilt = KeeperWeatherFilter.Toward(_slopeTilt, Planar(direction) * lean, SlopeResponse, dt);
        _stair = KeeperWeatherFilter.Toward(_stair, stair * moving, StairResponse, dt);
        var deckTilt = deck ? DeckTilt(player.SupportingBody) : Vector2.Zero;
        _worldDeckTilt = KeeperWeatherFilter.Toward(_worldDeckTilt, deckTilt, DeckResponse, dt);
        var basis = context.ToRig.Basis;
        return Lean(ToRig(basis, _slopeTilt), PelvisSlopeTilt, ChestSlopeTilt, SlopeShiftMeters) +
            Pitch(-StairPelvisPitch * _stair, 0, 0, StairDipMeters * _stair) + Deck(basis);
    }

    private void Seed()
    {
        _slopeTilt = _worldDeckTilt = _rise = Vector2.Zero;
        _stair = 0;
        _tracking = false;
    }

    // A tread is locally flat, so stairs only show up as rise over run.
    private (float Grade, float Stair) Grade(float normalGrade)
    {
        if (Mathf.Abs(normalGrade) > FlatNormalTolerance) return (normalGrade, 0);
        float run = _rise.X;
        if (run < RiseNoiseFloor) return (0, 0);
        float grade = _rise.Y / run;
        return (grade, Mathf.SmoothStep(StairOnset, StairFull, Mathf.Abs(grade)));
    }

    private void ObserveRise(Vector3 feet, bool tread, float dt)
    {
        var step = feet - _lastFeet;
        float run = step.Slide(Vector3.Up).Length();
        bool continuous = _tracking && tread && run < TeleportRun && Mathf.Abs(step.Y) < TeleportRun;
        _lastFeet = feet;
        _tracking = tread;
        // A slope's continuous rise must not become a height step when the next tread is flat.
        if (!continuous) _rise = Vector2.Zero;
        else if (dt > 0) _rise = KeeperWeatherFilter.Toward(_rise, new Vector2(run, step.Y) / dt, RiseResponse, dt);
    }

    private static Vector2 DeckTilt(RigidBody3D deck) =>
        Planar(deck.GetGlobalTransformInterpolated().Basis.Y.Normalized()).LimitLength(Mathf.Sin(DeckTiltLimit));

    private KeeperWeatherPose Deck(Basis toRig)
    {
        // The filter follows the deck's physical down side across quick turns of the keeper.
        var hips = TiltToward(ToRig(toRig, _worldDeckTilt) * DeckFollow);
        return new(Vector3.Down * (DeckDropPerRadian * _worldDeckTilt.Length()), hips, -hips, Vector3.Zero);
    }
}
