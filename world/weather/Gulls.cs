using Godot;
using System;
using static GullHabitat;

[Tool]
public partial class Gulls : Node3D, IEnvironmentPlayback
{
    public const int FlockSize = 32;
    private const float NeighbourRadius = 10, SeparationRadius = 2.8f, OffshoreRadius = 145;
    private const float DecisionInterval = 0.17f, MaxStep = 1f / 24;
    private enum Activity { Soaring, Entering, Landing, Settling, Perched, Turning, PushOff, Launching, Offshore }

    private sealed class Bird
    {
        public Vector3 Position, Velocity, Heading, Cruise, Runway;
        public float Pace, Endurance, RestIn, RetryIn, Bank, Lift, LiftDebt, BeatTime, YawRate;
        public GullModel Model;
        public Activity Mode;
        public GullPerch Perch;
    }

    private struct Neighbours
    {
        public Vector3 Alignment, Toward, Separation;
        public float Weight;
    }

    private float _environmentRate = 1;
    public float EnvironmentRate
    {
        set => _environmentRate = float.IsFinite(value) && value >= 0
            ? value : throw new ArgumentOutOfRangeException(nameof(value));
    }
    private readonly Bird[] _birds = new Bird[FlockSize];
    private readonly GullModel[] _models = new GullModel[FlockSize];
    private readonly Neighbours[] _near = new Neighbours[FlockSize];
    private readonly RandomNumberGenerator _random = new() { Seed = 42179 };
    private PhysicsShapeQueryParameters3D _sweep;
    private SphereShape3D _wings;
    private CylinderShape3D _levelWings;
    private GullHabitat _habitat;
    private Weather _weather;
    private float _departure, _nextDecision;
    private bool _spawned, _allOffshore;
    private Vector3 Home => _habitat?.Home ?? GlobalPosition;

    internal (Vector3 Position, Vector3 Heading, bool Soaring, bool Launching, bool Perched, bool OnRail) Observe(int index)
    {
        var b = _birds[index];
        bool perched = OnSupport(b.Mode);
        return (b.Position, b.Heading, b.Mode == Activity.Soaring, b.Mode == Activity.Launching,
            perched, perched && b.Perch.Support == GullSupport.Rail);
    }

    private static bool OnSupport(Activity mode) =>
        mode is Activity.Settling or Activity.Perched or Activity.Turning or Activity.PushOff;

    public override void _Ready()
    {
        _weather = GetParent() as Weather;
        _wings = new SphereShape3D { Radius = GullModel.HalfSpan + 0.07f };
        _levelWings = new CylinderShape3D { Radius = GullModel.HalfSpan + 0.03f, Height = 0.36f };
        _sweep = new PhysicsShapeQueryParameters3D { Shape = _wings, Margin = 0.015f };
        for (int i = 0; i < FlockSize; i++) _models[i] = new GullModel(this, i);
        PhysicsInterpolationMode = PhysicsInterpolationModeEnum.Off;
    }

    internal void BindCoast(Image heights, Transform3D coast, CollisionShape3D gallery, params CollisionShape3D[] rocks)
    {
        _habitat = new GullHabitat(heights, coast, gallery, rocks);
        _spawned = false;
    }

    public void SetDeparture(float weight)
    {
        if (!float.IsFinite(weight) || weight < 0 || weight > 1) throw new ArgumentOutOfRangeException(nameof(weight));
        _departure = weight;
    }

    private void Spawn(PhysicsDirectSpaceState3D space)
    {
        for (int i = 0; i < FlockSize; i++)
        {
            float angle = _random.RandfRange(0, Mathf.Tau);
            var radial = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
            var p = Home + radial * _random.RandfRange(9, 38);
            p.Y = Mathf.Max(Height(p), Home.Y + 11) + _random.RandfRange(5, 14);
            while (!Clear(space, p, Basis.Identity, _wings)) p.Y += 2;
            var heading = radial.Cross(Vector3.Up) * (_random.Randf() > 0.45f ? 1 : -1);
            var b = new Bird { Position = p, Heading = heading, Pace = _random.RandfRange(5.3f, 7.6f),
                Endurance = _random.RandfRange(23, 53), RestIn = _random.RandfRange(1, 32), Model = _models[i] };
            b.Cruise = b.Velocity = heading * b.Pace;
            b.Model.Advance(GullClip.Glide, angle / Mathf.Tau * b.Model.Length(GullClip.Glide));
            _birds[i] = b;
        }
        _nextDecision = 0;
        _spawned = true;
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_spawned && (_environmentRate == 0 || _allOffshore && _departure >= 0.99f)) return;
        var space = GetWorld3D().DirectSpaceState;
        if (!_spawned) Spawn(space);
        var wind2 = _weather?.Conditions.Velocity ?? Vector2.Zero;
        var wind = new Vector3(wind2.X, 0, wind2.Y);
        float elapsed = (float)delta * _environmentRate;
        while (elapsed > 0)
        {
            float dt = Mathf.Min(elapsed, MaxStep);
            Step(space, wind, dt);
            elapsed -= dt;
        }
        DrawFlock();
    }

    private void Step(PhysicsDirectSpaceState3D space, Vector3 wind, float dt)
    {
        _nextDecision -= dt;
        if (_nextDecision <= 0)
        {
            FindNeighbours();
            for (int i = 0; i < FlockSize; i++) Decide(space, _birds[i], _near[i], wind);
            _nextDecision += DecisionInterval;
        }
        foreach (var b in _birds) Advance(space, b, dt);
    }

    private void FindNeighbours()
    {
        Array.Clear(_near);
        for (int i = 0; i < FlockSize; i++)
        {
            if (_birds[i].Mode != Activity.Soaring) continue;
            for (int j = i + 1; j < FlockSize; j++)
            {
                if (_birds[j].Mode != Activity.Soaring) continue;
                var offset = _birds[j].Position - _birds[i].Position;
                float distance = offset.Length();
                if (distance >= NeighbourRadius || distance < 0.001f) continue;
                float w = 1 - distance / NeighbourRadius;
                var repel = -offset / distance * Mathf.Max(0, 1 - distance / SeparationRadius);
                AddNeighbour(ref _near[i], _birds[j].Velocity, offset, repel, w);
                AddNeighbour(ref _near[j], _birds[i].Velocity, -offset, -repel, w);
            }
        }
    }

    private static void AddNeighbour(ref Neighbours near, Vector3 velocity, Vector3 offset, Vector3 repel, float w)
    {
        near.Alignment += velocity * w;
        near.Toward += offset * w;
        near.Separation += repel;
        near.Weight += w;
    }

    private void Decide(PhysicsDirectSpaceState3D space, Bird b, Neighbours near, Vector3 wind)
    {
        bool departing = _departure > (b.Pace - 5) * 0.16f + 0.10f;
        if (b.Mode == Activity.Offshore && !departing) b.Mode = Activity.Soaring;
        if (b.Mode == Activity.Perched && (departing || b.RestIn <= 0)) b.Mode = Activity.Turning;
        if (departing && b.Mode == Activity.Entering) GoAround(b, space);
        if (departing && b.Mode == Activity.Landing) Launch(b);
        if (b.Mode != Activity.Soaring) return;
        var radial = Flat(b.Position - Home);
        if (departing && radial.Length() >= OffshoreRadius)
        {
            b.Mode = Activity.Offshore;
            return;
        }
        var aim = departing ? radial.Normalized() * b.Pace + Vector3.Up * Mathf.Clamp(Home.Y + 45 - b.Position.Y, -1, 2)
            : RidgeFlight(b, radial, wind);
        if (near.Weight > 0)
            aim += (near.Alignment / near.Weight - b.Velocity) * 0.34f
                + near.Toward / near.Weight * 0.26f + near.Separation * 6;
        b.Cruise = Avoid(space, b, aim);
        if (!departing && b.RestIn <= 0 && b.RetryIn <= 0 && _habitat != null) SeekPerch(space, b, wind);
    }

    private float Height(Vector3 p) => _habitat?.Height(p) ?? Home.Y + 17;

    private Vector3 RidgeFlight(Bird b, Vector3 radial, Vector3 wind)
    {
        const float sample = 4;
        var p = b.Position;
        var slope = new Vector3(Height(p + Vector3.Right * sample) - Height(p - Vector3.Right * sample), 0,
            Height(p + Vector3.Back * sample) - Height(p - Vector3.Back * sample)) / (2 * sample);
        var contour = slope.Cross(Vector3.Up).Normalized();
        if (contour.Dot(b.Heading) < 0) contour = -contour;
        var aim = Flat(b.Heading) * 4 + contour * Mathf.Min(slope.Length() * 3, 4);
        aim -= radial.Normalized() * Mathf.Clamp((radial.Length() - 27) * 0.32f, 0, 13);
        aim += wind.LimitLength(12) * 0.12f;
        b.Lift = Mathf.Clamp(wind.Dot(slope) * 0.27f, -1, 2);
        float level = Mathf.Max(Home.Y + 18, Height(p + Flat(b.Heading) * 4) + b.Pace + 2);
        return aim.Normalized() * b.Pace + Vector3.Up * Mathf.Clamp((level - p.Y) * 0.57f + b.Lift, -2.1f, 3.3f);
    }

    private Vector3 Avoid(PhysicsDirectSpaceState3D space, Bird b, Vector3 desired)
    {
        float look = Mathf.Max(7, b.Velocity.Length() * 2.0f);
        var route = (b.Velocity.Normalized() + desired.Normalized()).Normalized() * look;
        if (Sweep(space, b.Position, route, Basis.Identity, _wings) >= 1) return desired;
        var forward = b.Heading;
        var side = Vector3.Up.Cross(forward).Normalized();
        var best = Vector3.Up;
        float bestScore = float.NegativeInfinity;
        foreach (var offset in AvoidanceDirections)
        {
            var dir = (forward * offset.Z + side * offset.X + Vector3.Up * offset.Y).Normalized();
            float clear = Sweep(space, b.Position, dir * look, Basis.Identity, _wings);
            float score = clear * 5 + dir.Dot(desired.Normalized());
            if (score > bestScore) { best = dir; bestScore = score; }
        }
        return best * b.Pace;
    }

    private static readonly Vector3[] AvoidanceDirections = {
        new(-0.9f, 0.15f, 0.7f), new(0.9f, 0.15f, 0.7f), new(0, 0.9f, 0.7f),
        new(-1, 0.4f, 0), new(1, 0.4f, 0), Vector3.Up };

    private void Advance(PhysicsDirectSpaceState3D space, Bird b, float dt)
    {
        b.RetryIn -= dt;
        b.RestIn -= dt;
        if (b.Mode == Activity.Offshore) return;
        if (b.Mode == Activity.Settling && b.Model.Finished) b.Mode = Activity.Perched;
        if (b.Mode == Activity.PushOff)
        {
            float planted = Mathf.Clamp((float)(b.Model.ToeOff - b.Model.Time), 0, dt);
            b.Model.Advance(GullClip.Takeoff, planted);
            dt -= planted;
            if (dt <= 0) return;
            Launch(b);
        }
        if (b.Mode == Activity.Soaring) Fly(space, b, dt);
        else if (b.Mode == Activity.Turning) TurnForLaunch(b, dt);
        else if (!OnSupport(b.Mode)) Manoeuvre(space, b, dt);
        Animate(b, dt);
    }

    private void Fly(PhysicsDirectSpaceState3D space, Bird b, float dt)
    {
        var velocity = Steer(b, dt);
        float downstroke = b.Model.LiftFromStroke();
        velocity += (Vector3.Up * 1.7f + Flat(b.Heading) * 0.8f) * downstroke * dt;
        var motion = velocity * dt;
        float safe = Sweep(space, b.Position, motion, Basis.Identity, _wings);
        b.Position += motion * safe;
        if (safe < 1)
        {
            b.Cruise = Avoid(space, b, b.Cruise);
            Orient(b, velocity, dt);
            b.Velocity *= safe;
            return;
        }
        Orient(b, velocity, dt);
    }

    private static Vector3 Steer(Bird b, float dt)
    {
        const float maxBank = 0.68f, gravity = 9.81f;
        float speed = Mathf.MoveToward(b.Velocity.Length(), b.Cruise.Length(), 3.8f * dt);
        var heading = b.Velocity.LengthSquared() > 0.01f ? b.Velocity.Normalized() : b.Heading;
        var goal = b.Cruise.Normalized();
        float yaw = Mathf.Atan2(heading.X, heading.Z);
        float error = Mathf.AngleDifference(yaw, Mathf.Atan2(goal.X, goal.Z));
        float turnLimit = Mathf.Min(1.65f, gravity * Mathf.Tan(maxBank) / Mathf.Max(speed, 1));
        b.YawRate = Mathf.MoveToward(b.YawRate, Mathf.Clamp(error * 2.4f, -turnLimit, turnLimit), 2.2f * dt);
        yaw += b.YawRate * dt;
        float pitch = Mathf.MoveToward(Mathf.Asin(Mathf.Clamp(heading.Y, -1, 1)),
            Mathf.Asin(Mathf.Clamp(goal.Y, -1, 1)), 0.85f * dt);
        return new Vector3(Mathf.Sin(yaw) * Mathf.Cos(pitch), Mathf.Sin(pitch), Mathf.Cos(yaw) * Mathf.Cos(pitch)) * speed;
    }

    private static void Orient(Bird b, Vector3 velocity, float dt)
    {
        var direction = velocity.Normalized();
        var previous = b.Velocity.LengthSquared() > 0.01f ? b.Velocity.Normalized() : b.Heading;
        float turn = Flat(previous).Cross(Flat(direction)).Y;
        float bank = Mathf.Clamp(Mathf.Atan2(-turn * b.Velocity.Length(), 9.81f * dt), -0.68f, 0.68f);
        b.Bank = Mathf.Lerp(b.Bank, bank, 1 - Mathf.Exp(-4 * dt));
        if (direction.LengthSquared() > 0.5f)
        {
            float angle = b.Heading.AngleTo(direction);
            b.Heading = b.Heading.Slerp(direction, Mathf.Min(1, 2.4f * dt / Mathf.Max(angle, 0.001f))).Normalized();
        }
        b.Velocity = velocity;
    }

    private static Basis Facing(Vector3 heading)
    {
        if (Mathf.Abs(heading.Y) > 0.995f) heading = (heading + Vector3.Back * 0.12f).Normalized();
        return Basis.LookingAt(heading, Vector3.Up, true);
    }

    private float Sweep(PhysicsDirectSpaceState3D space, Vector3 from, Vector3 motion, Basis basis, Shape3D shape)
    {
        _sweep.Shape = shape;
        _sweep.Transform = new Transform3D(basis, from);
        _sweep.Motion = motion;
        return space.CastMotion(_sweep)[0];
    }

    private bool Clear(PhysicsDirectSpaceState3D space, Vector3 at, Basis basis, Shape3D shape)
    {
        _sweep.Shape = shape;
        _sweep.Transform = new Transform3D(basis, at);
        _sweep.Motion = Vector3.Zero;
        return space.IntersectShape(_sweep, 1).Count == 0;
    }

    private void DrawFlock()
    {
        var inverse = GlobalTransform.AffineInverse();
        bool any = false;
        for (int i = 0; i < FlockSize; i++)
        {
            var b = _birds[i];
            float scale = 1 - Mathf.SmoothStep(OffshoreRadius - 20, OffshoreRadius, Flat(b.Position - Home).Length());
            any |= b.Mode != Activity.Offshore;
            var basis = Facing(b.Heading) * new Basis(Vector3.Back, b.Bank);
            b.Model.Present(inverse * new Transform3D(basis.Scaled(Vector3.One * scale), b.Position), b.Bank,
                b.Mode != Activity.Offshore && scale > 0.001f);
        }
        Visible = any;
        _allOffshore = !any;
    }
}
