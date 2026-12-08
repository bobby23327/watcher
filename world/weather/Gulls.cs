using Godot;
using System;
using System.Collections.Generic;
using Watcher.Domain.Environment;
using Activity = Watcher.Domain.Environment.GullActivity;
using static Watcher.Domain.Environment.GullFlightDecisions;
using static GullHabitat;

[Tool]
public partial class Gulls : Node3D, IEnvironmentPlayback, ISerializationListener
{
    public const int FlockSize = 32;
    private const ulong FlockSeed = 42179;
    private const float OffshoreRadius = 145;
    private const float WingStandOffMeters = 0.07f;
    private const float EnvelopeMarginMeters = 0.015f;
    internal const float MaxBodyScale = 1.07f;
    private const float NormalStep = 1f / 24, AcceleratedStep = 1f / 12, AcceleratedRate = 4;
    private const float PreviewTerrainHeight = 17;
    private const int DecisionBatchSize = 4;
    private const int SpawnClearanceAttempts = 24;
    private const int MaxCachedWingStarts = FlockSize * 8;

    private struct Bird
    {
        public Vector3 Position, AirVelocity, Heading, CruiseAir, Wind, WindTarget, LocalRunway;
        public Vector3 LaunchTarget, LaunchDirection, LandingStart, PlayerLook, CalmExit, AlarmAway;
        public Vector3 ObstacleEscape;
        public float Pace, Endurance, RestIn, RetryIn, Bank, Lift, LiftDebt, BeatTime, YawRate;
        public float Size, Boldness, Gust, Flare, StrongLiftTime, LaunchAge, LandingPhase, LandingRate, LandingEnergy;
        public float RailGrip, CallIn, CallPose, AlarmIn;
        public float ObstacleRetryTime;
        public GullFlightCycle Motion;
        public Activity Mode;
        public GullPerch Perch;
        public Basis SupportBasis;
        public ApproachKind Approach;
        public TakeoffKind Takeoff;
        public readonly Vector3 GroundVelocity => AirVelocity + Wind;
        public readonly Vector3 Runway => Perch.Surface.ToGlobal(LocalRunway);
    }

    private float _environmentRate = 1;
    public float EnvironmentRate
    {
        set
        {
            if (!float.IsFinite(value) || value < 0) throw new ArgumentOutOfRangeException(nameof(value));
            _environmentRate = value;
            _calls?.SetPaused(value == 0);
        }
    }

    private readonly Bird[] _birds = new Bird[FlockSize];
    private readonly GullModel[] _models = new GullModel[FlockSize];
    private readonly RandomNumberGenerator _random = new() { Seed = FlockSeed };
    private readonly RandomNumberGenerator _detailRandom = new() { Seed = FlockSeed };
    private readonly Dictionary<Vector3, bool> _wingStarts = new(MaxCachedWingStarts);
    private bool _inFlightStep;
    private PhysicsShapeQueryParameters3D _sweep, _flightSweep, _largeFlightSweep, _envelopeSweep;
    private PhysicsRayQueryParameters3D _bodyRay;
    private Shape3D _sweepShape;
    private SphereShape3D _wingEnvelope;
    private CylinderShape3D _levelWings;
    private GullHabitat _habitat;
    private Weather _weather;
    private GullCalls _calls;
    private Vector2 _departureBlend;
    private float _simulatedSeconds;
    private int _nextBird, _exactSweeps, _broadPhaseSweeps, _lowApproachLandings;
    private float _touchdownVerticalSpeed;
    private bool _spawned, _allOffshore;
    private bool Accelerated => _environmentRate > AcceleratedRate;
    private Vector3 Home => _habitat?.Home ?? GlobalPosition;
    private float DepartureWeight => Mathf.Min(1, _departureBlend.X + _departureBlend.Y);
    private bool DeadCalm => _departureBlend.Y >= _departureBlend.X && _departureBlend.Y > 0;
    internal (int Exact, int BroadPhase) SweepStats => (_exactSweeps, _broadPhaseSweeps);
    internal (float TouchdownVerticalSpeed, int LowApproachLandings) LandingStats =>
        (_touchdownVerticalSpeed, _lowApproachLandings);

    internal (Vector3 Position, Vector3 Heading, bool Soaring, bool Launching, bool Perched, bool OnRail, Activity Mode) Observe(int index)
    {
        ref readonly var bird = ref _birds[index];
        bool perched = OnSupport(bird.Mode);
        return (bird.Position, bird.Heading, bird.Mode == Activity.Soaring, bird.Mode == Activity.Launching,
            perched, perched && bird.Perch.Support == GullSupport.Rail, bird.Mode);
    }

    public override void _Ready() => InitializeFlock();

    private void InitializeFlock()
    {
        _weather = GetParent() as Weather;
        _flightSweep = new PhysicsShapeQueryParameters3D { Shape = new SphereShape3D { Radius = GullModel.HalfSpan } };
        _largeFlightSweep = new PhysicsShapeQueryParameters3D { Shape = new SphereShape3D { Radius = GullModel.HalfSpan * MaxBodyScale } };
        _wingEnvelope = new SphereShape3D { Radius = GullModel.HalfSpan + WingStandOffMeters };
        _levelWings = new CylinderShape3D { Radius = GullModel.HalfSpan + 0.03f, Height = 0.36f };
        _envelopeSweep = new PhysicsShapeQueryParameters3D { Shape = _wingEnvelope, Margin = EnvelopeMarginMeters };
        _sweep = new PhysicsShapeQueryParameters3D { Shape = _levelWings, Margin = EnvelopeMarginMeters };
        _sweepShape = _levelWings;
        _bodyRay = new PhysicsRayQueryParameters3D { HitBackFaces = true };
        for (int i = 0; i < FlockSize; i++) _models[i] = new GullModel(this, i);
        _calls = new GullCalls(this);
        PhysicsInterpolationMode = PhysicsInterpolationModeEnum.Off;
    }

    void ISerializationListener.OnBeforeSerialize() { }

    void ISerializationListener.OnAfterDeserialize()
    {
        if (!Engine.IsEditorHint() || !HasNode(GullModel.NodeName(0))) return;
        SetPhysicsProcess(false);
        CallDeferred(MethodName.RebuildEditorPreview);
    }

    private void RebuildEditorPreview()
    {
        // Script reload restores the spawn flag and keeps the rig nodes, but loses the managed bird and model state.
        for (int i = 0; i < FlockSize; i++) GetNodeOrNull<Node3D>(GullModel.NodeName(i))?.Free();
        _spawned = false;
        _simulatedSeconds = 0;
        InitializeFlock();
        SetPhysicsProcess(true);
    }

    internal void BindCoast(Image heights, Node3D coast, float cellMeters)
    {
        _habitat = new GullHabitat(heights, coast, cellMeters);
        float heaviestSpan = GullModel.HalfSpan * MaxBodyScale;
        _wingEnvelope.Radius = heaviestSpan + WingStandOffMeters;
        _levelWings.Radius = heaviestSpan + 0.03f;
        _spawned = false;
    }

    public void SetDeparture(float weight) => SetDeparture(new Vector2(weight, 0));

    internal void BindAudio(ImmersionAudio audio) => _calls.BindAudio(audio);

    internal void BindSummit(GullPerchSource gallery, Node3D tower) => _habitat.BindSummit(gallery, tower);

    internal void SetDeparture(Vector2 blend)
    {
        if (!blend.IsFinite() || blend.X < 0 || blend.X > 1 || blend.Y < 0 || blend.Y > 1)
            throw new ArgumentOutOfRangeException(nameof(blend));
        _departureBlend = blend;
    }

    private void Spawn(PhysicsDirectSpaceState3D space)
    {
        _random.Seed = _detailRandom.Seed = FlockSeed;
        for (int i = 0; i < FlockSize; i++) _birds[i] = SpawnBird(space, i);
        _nextBird = 0;
        _spawned = true;
    }

    private Bird SpawnBird(PhysicsDirectSpaceState3D space, int index)
    {
        float angle = _random.RandfRange(0, Mathf.Tau);
        var radial = new Vector3(Mathf.Cos(angle), 0, Mathf.Sin(angle));
        var p = Home + radial * _random.RandfRange(9, 38);
        p.Y = Mathf.Max(Height(p), Home.Y + 11) + _random.RandfRange(5, 14);
        for (int lift = 0; lift < SpawnClearanceAttempts && !Clear(space, p, Basis.Identity, _wingEnvelope); lift++)
        {
            if (lift == SpawnClearanceAttempts - 1) throw new InvalidOperationException("No clear spawn volume for gull flock.");
            p.Y += 2;
        }
        var heading = radial.Cross(Vector3.Up) * (_random.Randf() > 0.45f ? 1 : -1);
        var bird = new Bird { Position = p, Heading = heading, Pace = _random.RandfRange(5.3f, 7.6f),
            Endurance = _random.RandfRange(23, 53), RestIn = _random.RandfRange(1, 32),
            Motion = new(_models[index].Profile), Size = _detailRandom.RandfRange(0.93f, MaxBodyScale),
            Boldness = _detailRandom.Randf(), CallIn = _detailRandom.RandfRange(16, 42), AlarmIn = float.PositiveInfinity };
        UpdateAirField(ref bird);
        bird.Wind = bird.WindTarget;
        bird.CruiseAir = bird.AirVelocity = heading * bird.Pace;
        bird.Motion.Advance(GullClip.Glide, angle / Mathf.Tau * bird.Motion.Duration(GullClip.Glide));
        return bird;
    }

    public override void _PhysicsProcess(double delta)
    {
        var camera = GetViewport().GetCamera3D();
        if (_spawned && _environmentRate == 0)
        {
            foreach (ref var bird in _birds.AsSpan())
                if (OnSupport(bird.Mode) && bird.Perch.Available) FollowSupport(ref bird);
            DrawFlock(camera, 0);
            return;
        }
        if (_spawned && _allOffshore && DepartureWeight >= 0.99f) return;
        var space = GetWorld3D().DirectSpaceState;
        _habitat?.RefreshClearanceFrame();
        _wingStarts.Clear();
        _inFlightStep = true;
        if (!_spawned) Spawn(space);
        SampleLaunchSpeed();
        var observer = PatrolObserver(camera);
        float elapsed = (float)delta * _environmentRate;
        if (elapsed > 0) DecideBatch(space);
        while (elapsed > 0)
        {
            float dt = Mathf.Min(elapsed, Accelerated ? AcceleratedStep : NormalStep);
            _simulatedSeconds += dt;
            for (int i = 0; i < FlockSize; i++) Advance(space, i, observer, dt);
            elapsed -= dt;
        }
        _inFlightStep = false;
        DrawFlock(camera, (float)delta);
    }

    private void DecideBatch(PhysicsDirectSpaceState3D space)
    {
        if (_nextBird == 0) SelectMobileApproaches();
        for (int count = 0; count < DecisionBatchSize; count++)
        {
            Decide(space, _nextBird);
            _nextBird = (_nextBird + 1) % FlockSize;
        }
    }

    private void Decide(PhysicsDirectSpaceState3D space, int index)
    {
        ref var bird = ref _birds[index];
        if (RequiresPerch(bird.Mode) && !bird.Perch.Available) ResumeFlight(ref bird);
        var slope = UpdateAirField(ref bird);
        bool departing = IsDeparting(bird);
        if (!departing || !DeadCalm) bird.CalmExit = Vector3.Zero;
        if (bird.Mode == Activity.Perched && departing && float.IsPositiveInfinity(bird.AlarmIn))
            ScheduleAlarm(ref bird);
        float rest = bird.Mode == Activity.Perched && float.IsFinite(bird.AlarmIn) ? float.PositiveInfinity : bird.RestIn;
        var (next, action) = Evaluate(bird.Mode, departing && bird.Mode != Activity.Perched, rest);
        bird.Mode = next;
        if (action is DepartureAction.FlyAround or DepartureAction.Launch) GoAround(space, ref bird);
        if (bird.Mode != Activity.Soaring) return;
        var radial = Flat(bird.Position - Home);
        if (departing && radial.LengthSquared() >= OffshoreRadius * OffshoreRadius)
        {
            bird.Mode = Activity.Offshore;
            bird.ObstacleEscape = Vector3.Zero;
            return;
        }
        if (bird.ObstacleEscape != Vector3.Zero) return;
        var aim = departing ? EscapeFlight(ref bird, radial) : MobilePerchCourse(bird, index) ?? RidgeFlight(bird, radial, slope);
        aim += FlockSteering(index, departing);
        bird.CruiseAir = Avoid(space, bird, aim);
        if (!departing && bird.RestIn <= 0 && bird.RetryIn <= 0 && _habitat != null)
            SeekPerch(space, index);
    }

    private bool IsDeparting(in Bird bird) => ShouldDepart(DepartureWeight, bird.Pace);

    private static bool RequiresPerch(Activity mode) => mode is not (Activity.Soaring or Activity.Offshore);

    private float Height(Vector3 p) => _habitat?.Height(p) ?? Home.Y + PreviewTerrainHeight;

    private void Advance(PhysicsDirectSpaceState3D space, int index, PlayerObservation? observer, float dt)
    {
        ref var bird = ref _birds[index];
        bird.RetryIn -= dt;
        bird.RestIn -= dt;
        if (bird.Mode == Activity.Offshore) return;
        if (RequiresPerch(bird.Mode) && !bird.Perch.Available) ResumeFlight(ref bird);
        RespondToPerchDisturbance(space, ref bird, dt);
        var previousGround = bird.GroundVelocity;
        bird.Wind = bird.Wind.MoveToward(bird.WindTarget, WindResponse * dt);
        if (OnSupport(bird.Mode)) FollowSupport(ref bird);
        if (bird.Mode == Activity.Settling && bird.Motion.Finished) bird.Mode = Activity.Perched;
        UpdateSocial(space, ref bird, index, observer, dt);
        if (bird.Mode == Activity.PushOff)
        {
            float planted = bird.Motion.PlantedSeconds(dt);
            bird.Heading = TurnToward(bird.Heading, bird.LaunchDirection, planted * 3.8f);
            bird.Motion.Advance(GullClip.Takeoff, planted);
            dt -= planted;
            if (dt <= 0) return;
            Launch(space, ref bird);
        }
        if (bird.Mode == Activity.Soaring) Fly(space, ref bird, previousGround, dt);
        else if (bird.Mode == Activity.Turning) TurnForLaunch(space, ref bird, dt);
        else if (!OnSupport(bird.Mode)) Manoeuvre(space, index, dt);
        Animate(ref bird, dt);
    }

    private static Basis Facing(Vector3 heading)
    {
        if (Mathf.Abs(heading.Y) > 0.995f) heading = (heading + Vector3.Back * 0.12f).Normalized();
        return Basis.LookingAt(heading, Vector3.Up, true);
    }

    private static void FollowSupport(ref Bird bird)
    {
        bird.Position = Seat(bird.Perch, bird.Size);
        if (!bird.Perch.Tilts) return;
        var basis = bird.Perch.Surface.GlobalBasis.Orthonormalized();
        if (basis == bird.SupportBasis) return;
        bird.Heading = basis * (bird.SupportBasis.Transposed() * bird.Heading);
        bird.SupportBasis = basis;
    }

    internal float WingTravelFraction(PhysicsDirectSpaceState3D space, Vector3 from, Vector3 motion)
    {
        return CanSkipSweep(space, from, motion) ? 1 : ExactWingTravel(space, from, motion);
    }

    private bool CanSkipSweep(PhysicsDirectSpaceState3D space, Vector3 from, Vector3 motion)
    {
        if (!_inFlightStep || _habitat?.CanSkipWingSweep(space, from, motion) != true) return false;
        _broadPhaseSweeps++;
        return true;
    }

    private float ExactWingTravel(PhysicsDirectSpaceState3D space, Vector3 from, Vector3 motion) =>
        CastWingMotion(space, WingSweepAt(space, from), motion);

    private PhysicsShapeQueryParameters3D WingSweepAt(PhysicsDirectSpaceState3D space, Vector3 from)
    {
        var pose = new Transform3D(Basis.Identity, from);
        if (EnvelopeStartsClear(space, pose))
        {
            _envelopeSweep.Transform = pose;
            return _envelopeSweep;
        }
        // Jolt skips colliders overlapping the starting shape. A smaller physical envelope can still test remaining travel.
        _flightSweep.Transform = pose;
        if (_habitat == null) return _flightSweep;
        _largeFlightSweep.Transform = pose;
        return _largeFlightSweep;
    }

    private bool EnvelopeStartsClear(PhysicsDirectSpaceState3D space, Transform3D pose)
    {
        if (_inFlightStep && _wingStarts.TryGetValue(pose.Origin, out bool clear)) return clear;
        _envelopeSweep.Transform = pose;
        _envelopeSweep.Motion = Vector3.Zero;
        using var overlaps = (Godot.Collections.Array)space.IntersectShape(_envelopeSweep, 1);
        clear = overlaps.Count == 0;
        if (_inFlightStep && _wingStarts.Count < MaxCachedWingStarts) _wingStarts.Add(pose.Origin, clear);
        return clear;
    }

    private float CastWingMotion(PhysicsDirectSpaceState3D space, PhysicsShapeQueryParameters3D wings, Vector3 motion)
    {
        _exactSweeps++;
        wings.Motion = motion;
        float safe = space.CastMotion(wings)[0];
        if (wings == _largeFlightSweep && safe > 0)
            return Mathf.Min(safe, CastWingMotion(space, _flightSweep, motion));
        if (wings != _flightSweep || safe <= 0) return safe;
        // A concave cliff can already overlap the wing shape. The body still needs its own unobstructed path.
        var origin = wings.Transform.Origin;
        _bodyRay.From = origin;
        _bodyRay.To = origin + motion * safe;
        using var hit = space.IntersectRay(_bodyRay);
        return hit.Count == 0 ? safe : 0;
    }

    private float Sweep(PhysicsDirectSpaceState3D space, Vector3 from, Vector3 motion, Basis basis, Shape3D shape)
    {
        SelectSweepShape(shape);
        _sweep.Transform = new Transform3D(basis, from);
        return CastWingMotion(space, _sweep, motion);
    }

    private bool Clear(PhysicsDirectSpaceState3D space, Vector3 at, Basis basis, Shape3D shape)
    {
        SelectSweepShape(shape);
        _sweep.Transform = new Transform3D(basis, at);
        _sweep.Motion = Vector3.Zero;
        using var overlaps = (Godot.Collections.Array)space.IntersectShape(_sweep, 1);
        return overlaps.Count == 0;
    }

    private void SelectSweepShape(Shape3D shape)
    {
        if (_sweepShape == shape) return;
        _sweep.Shape = _sweepShape = shape;
    }

    private void DrawFlock(Camera3D camera, float delta)
    {
        var inverse = GlobalTransform.AffineInverse();
        var view = GullView.FromCamera(camera);
        bool any = false;
        for (int i = 0; i < FlockSize; i++)
        {
            ref readonly var bird = ref _birds[i];
            any |= bird.Mode != Activity.Offshore;
            PresentBird(_models[i], bird, inverse, view, delta);
        }
        if (Visible != any) Visible = any;
        _allOffshore = !any;
    }

    private void PresentBird(GullModel model, in Bird bird, Transform3D inverse, in GullView view, float delta)
    {
        if (bird.Mode == Activity.Offshore) { model.Hide(); return; }
        float fade = 1 - Mathf.SmoothStep(OffshoreRadius - 20, OffshoreRadius, Flat(bird.Position - Home).Length());
        if (fade <= 0.001f) { model.Hide(); return; }
        var basis = OnSupport(bird.Mode) && bird.Perch.Tilts && bird.Perch.Available
            ? Basis.LookingAt(bird.Heading.Slide(bird.Perch.Up).Normalized(), bird.Perch.Up, true)
            : Facing(bird.Heading) * new Basis(Vector3.Back, bird.Bank);
        var placement = inverse * new Transform3D(basis.Scaled(Vector3.One * (bird.Size * fade)), bird.Position);
        var look = basis.Transposed() * bird.PlayerLook;
        float sweep = bird.Mode == Activity.Soaring
            ? Mathf.SmoothStep(bird.Pace, bird.Pace + 5, bird.AirVelocity.Length() + bird.Gust * 2) : 0;
        float tilt = bird.PlayerLook == Vector3.Zero ? 0
            : Mathf.Max(0, Mathf.Sin(_simulatedSeconds * (1.7f + bird.Boldness) + bird.Boldness * Mathf.Tau));
        var trim = new GullTrim(sweep, bird.Flare, look, tilt, Mathf.Sin(Mathf.Pi * bird.CallPose / CallPoseSeconds));
        bool shadow = bird.Mode != Activity.Soaring || bird.Position.Y - Height(bird.Position) <= ShadowClearance;
        model.GripRail(bird.RailGrip);
        model.Present(bird.Motion, placement, bird.Bank, true, bird.Position, view, delta, trim, shadow);
    }
}
