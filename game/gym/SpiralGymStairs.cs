using Godot;

internal sealed class SpiralGymStairs
{
    internal const float LandingHalfAngle = Mathf.Pi / 8;
    private const float TreadThickness = 0.22f;
    private const float HandrailWidth = 0.07f, PostWidth = 0.055f;
    private const int PostInterval = 3;
    private readonly TraversalGym _gym;
    private readonly GymGeometry _mesh;
    private readonly float _inner, _outer;
    private float InnerRail => _inner + _gym.InnerRailInset;
    private float OuterRail => _outer - _gym.OuterRailInset;

    internal SpiralGymStairs(TraversalGym gym, GymGeometry mesh)
    {
        _gym = gym;
        _mesh = mesh;
        _inner = gym.InnerRadius;
        _outer = _inner + gym.FlightWidth;
    }

    internal static Vector3 Radial(float radius, float angle, float height)
        => new(radius * Mathf.Cos(angle), height, radius * Mathf.Sin(angle));

    internal float MiddleRadius => (_inner + _outer) * 0.5f;
    internal float DeckEnd => _outer + _gym.LandingDepth;

    internal void Build()
    {
        for (int level = 0; level < TraversalGym.FloorCount; level++)
        {
            Landing(level);
            if (level < TraversalGym.FloorCount - 1) Flight(level);
        }
    }

    private void Flight(int level)
    {
        float arc = Mathf.Tau - 2 * LandingHalfAngle;
        for (int step = 0; step < _gym.StepsPerTurn; step++)
        {
            float a = LandingHalfAngle + arc * step / _gym.StepsPerTurn;
            float b = LandingHalfAngle + arc * (step + 1) / _gym.StepsPerTurn;
            float foot = _gym.FloorRise * (level + (float)step / _gym.StepsPerTurn);
            float top = _gym.FloorRise * (level + (step + 1f) / _gym.StepsPerTurn);
            Wedge(a, b, top, step % 2 == 0 ? GymFinish.Chalk : GymFinish.Concrete);
            Track(InnerRail, a, b, foot, top, step % PostInterval == 0);
            Track(OuterRail, a, b, foot, top, step % PostInterval == 0);
        }
    }

    private void Wedge(float a, float b, float height, GymFinish finish)
    {
        Vector3[] corners = [
            Radial(_inner, a, height), Radial(_inner, b, height),
            Radial(_outer, b, height), Radial(_outer, a, height)
        ];
        _mesh.Tread(corners, TreadThickness, finish);
    }

    private void Landing(int level)
    {
        float y = _gym.FloorRise * level;
        Vector3 inA = Radial(_inner, -LandingHalfAngle, y), inB = Radial(_inner, LandingHalfAngle, y);
        Vector3 outA = Radial(_outer, -LandingHalfAngle, y), outB = Radial(_outer, LandingHalfAngle, y);
        _mesh.Tread([inA, inB, outB, outA], TreadThickness, GymFinish.Teal);
        _mesh.Tread([outA, outB, new(DeckEnd,y,outB.Z), new(DeckEnd,y,outA.Z)], TreadThickness, GymFinish.Teal);
        Vector3 innerA = Radial(InnerRail, -LandingHalfAngle, y), innerB = Radial(InnerRail, LandingHalfAngle, y);
        Vector3 outerA = Radial(OuterRail, -LandingHalfAngle, y), outerB = Radial(OuterRail, LandingHalfAngle, y);
        LandingRail(innerA, innerB);
        if (level == 0) return;
        LandingRail(outerA, new(DeckEnd,y,outerA.Z));
        LandingRail(outerB, new(DeckEnd,y,outerB.Z));
        EndRail(level, y, outerB.Z);
        if (level == TraversalGym.FloorCount - 1) LandingRail(innerB, outerB);
    }

    private void EndRail(int level, float y, float edge)
    {
        if (level == TraversalGym.FloorCount - 1)
        {
            LandingRail(new(DeckEnd,y,-edge),new(DeckEnd,y,edge));
            return;
        }
        float gate = TraversalGym.LadderOpening / 2;
        LandingRail(new(DeckEnd,y,-edge),new(DeckEnd,y,-gate));
        LandingRail(new(DeckEnd,y,gate),new(DeckEnd,y,edge));
    }

    private void Track(float radius, float a, float b, float low, float high, bool post)
    {
        var start = Radial(radius, a, low);
        var end = Radial(radius, b, high);
        _mesh.Beam(start + Vector3.Up * _gym.RailingHeight, end + Vector3.Up * _gym.RailingHeight,
            HandrailWidth, HandrailWidth, GymFinish.Ochre);
        if (post) Post(start);
    }

    private void LandingRail(Vector3 a, Vector3 b)
    {
        _mesh.Beam(a + Vector3.Up * _gym.RailingHeight, b + Vector3.Up * _gym.RailingHeight,
            HandrailWidth, HandrailWidth, GymFinish.Ochre);
        Post(a);
        Post(b);
    }

    private void Post(Vector3 point)
    {
        _mesh.Box(point + Vector3.Up * (_gym.RailingHeight * 0.5f),
            new(PostWidth, _gym.RailingHeight, PostWidth), GymFinish.Rail);
    }
}
