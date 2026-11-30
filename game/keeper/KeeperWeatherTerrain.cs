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

    private Vector2 _slopeTilt, _deckTilt, _rise;
    private float _stair;
    private Vector3 _lastFeet;
    private bool _tracking;

    internal KeeperWeatherPose Sample(in KeeperLayerContext context, float dt)
    {
        var player = context.Player;
        if (context.Reset) Seed();
        bool grounded = player.HasCurrentFloor && context.Locomotion.Mode == KeeperBaseMotion.Ground;
        var travel = (player.GetRealVelocity() - player.GetPlatformVelocity()).Slide(Vector3.Up);
        float moving = Mathf.SmoothStep(MovingOnset, MovingFull, travel.Length()) * (grounded ? 1 : 0);
        bool deck = grounded && GodotObject.IsInstanceValid(player.SupportingBody);
        ObserveRise(player, grounded && !deck, dt);
        var (grade, stair) = moving > 0 ? Grade(player, travel.Normalized()) : (0f, 0f);
        float lean = Mathf.Clamp(grade, -GradeLimit, GradeLimit) * (grade > 0 ? 1 : DownhillShare) * moving;
        _slopeTilt = KeeperWeatherFilter.Toward(_slopeTilt, Planar(travel.Normalized()) * lean, SlopeResponse, dt);
        _stair = KeeperWeatherFilter.Toward(_stair, stair * moving, StairResponse, dt);
        var deckTilt = deck ? DeckTilt(player.SupportingBody, context.ToRig.Basis) : Vector2.Zero;
        _deckTilt = KeeperWeatherFilter.Toward(_deckTilt, deckTilt, DeckResponse, dt);
        var basis = context.ToRig.Basis;
        return Lean(ToRig(basis, _slopeTilt), PelvisSlopeTilt, ChestSlopeTilt, SlopeShiftMeters) +
            Pitch(-StairPelvisPitch * _stair, 0, 0, StairDipMeters * _stair) + Deck();
    }

    private void Seed()
    {
        _slopeTilt = _deckTilt = _rise = Vector2.Zero;
        _stair = 0;
        _tracking = false;
    }

    // A tread is locally flat, so stairs only show up as rise over run.
    private (float Grade, float Stair) Grade(PatrolPlayer player, Vector3 direction)
    {
        float normalGrade = -player.GetFloorNormal().Dot(direction);
        if (Mathf.Abs(normalGrade) > FlatNormalTolerance) return (normalGrade, 0);
        float run = _rise.X;
        if (run < RiseNoiseFloor) return (0, 0);
        float grade = _rise.Y / run;
        return (grade, Mathf.SmoothStep(StairOnset, StairFull, Mathf.Abs(grade)));
    }

    private void ObserveRise(PatrolPlayer player, bool fixedGround, float dt)
    {
        var feet = player.GlobalPosition;
        var step = feet - _lastFeet;
        float run = step.Slide(Vector3.Up).Length();
        bool valid = _tracking && fixedGround && dt > 0 && run < TeleportRun && Mathf.Abs(step.Y) < TeleportRun;
        _lastFeet = feet;
        _tracking = fixedGround;
        var rate = valid ? new Vector2(run, step.Y) / dt : Vector2.Zero;
        _rise = KeeperWeatherFilter.Toward(_rise, rate, RiseResponse, dt);
    }

    // The deck's up axis in rig space leans toward the side that has dropped.
    private static Vector2 DeckTilt(RigidBody3D deck, Basis toRig) =>
        Planar(toRig * deck.GlobalBasis.Y.Normalized()).LimitLength(Mathf.Sin(DeckTiltLimit));

    private KeeperWeatherPose Deck()
    {
        var hips = TiltToward(_deckTilt * DeckFollow);
        return new(Vector3.Down * (DeckDropPerRadian * _deckTilt.Length()), hips, -hips, Vector3.Zero);
    }
}
