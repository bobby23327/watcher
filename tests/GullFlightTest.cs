using Godot;
using System;
using System.Threading.Tasks;

public partial class GullFlightTest : AsyncSceneTest
{
    private const int FlightSamplesPerSecond = 24;
    private const double FlightSampleSeconds = 1.0 / FlightSamplesPerSecond;
    private const float MaxTouchdownVerticalSpeed = 0.35f;
    private const int DepartureTimeoutSeconds = 65;
    private const float OffshoreSampleRadius = 95f;
    private const float MinDeadCalmHeight = 2f, MaxDeadCalmHeight = 26f;
    private const float MinWeatherAltitudeDifference = 8f;
    private const double MinDeadCalmDepartureSeconds = 8, MaxDeadCalmDepartureSeconds = 45;
    private const int ReturnSamplesPerSecond = 60, RealSecondsToReturn = 3;
    private const float MaxReturnRadius = 75f;
    private const float MinBroadPhaseShare = 0.60f;

    protected override async Task RunTest()
    {
        var station = GD.Load<PackedScene>("res://world/watch_station.tscn").Instantiate<WatchStation>();
        Root.AddChild(station);
        await ToSignal(this, SignalName.PhysicsFrame);
        await ToSignal(this, SignalName.PhysicsFrame);
        var flock = station.Ocean.GetNode<Gulls>("Gulls");
        flock.SetPhysicsProcess(false);
        VerifyMovingPerch(station);
        VerifyFlight(flock);
        VerifyPause(flock);
        var squall = await VerifyWeather(station, flock, WatchStation.SeaState.Squall);
        var deadCalm = await VerifyWeather(station, flock, WatchStation.SeaState.DeadCalm);
        VerifyDeadCalmDeparture(deadCalm, squall);
        GD.Print("Gull flight, rock and rail perches, pause, weather departure and accelerated return passed.");
        Quit();
    }

    private static void VerifyMovingPerch(WatchStation station)
    {
        var source = station.GetNode<GullPerchSource>("LighthouseSite/GalleryPerches");
        var habitat = new GullHabitat(station.Coast.WindSurvey.Heights, station, station.Coast.WindSurvey.CellMeters);
        var site = habitat.Sites.Find(perch => perch.Surface == source.Surface);
        var original = source.Surface.Transform;
        var start = site.Feet;
        var heading = site.Outward;
        var shift = new Vector3(2, 0, -1);
        source.Surface.GlobalPosition += shift;
        if (!site.Feet.IsEqualApprox(start + shift)) throw new InvalidOperationException("A translated support left its gull target behind.");
        source.Surface.GlobalRotate(Vector3.Up, Mathf.Pi / 2);
        if (!site.Outward.IsEqualApprox(heading.Rotated(Vector3.Up, Mathf.Pi / 2))) throw new InvalidOperationException("A rotated support retained its old launch heading.");
        source.Surface.Transform = original;
    }

    private static void VerifyFlight(Gulls flock)
    {
        bool rock = false, rail = false;
        var launch = new DepartureSamples(flock);
        var previous = new (Vector3 Position, bool Soaring)[Gulls.FlockSize];
        var space = flock.GetWorld3D().DirectSpaceState;
        using var ray = new PhysicsRayQueryParameters3D { HitBackFaces = true };
        using var wingShape = new SphereShape3D { Radius = GullModel.HalfSpan };
        using var wings = new PhysicsShapeQueryParameters3D { Shape = wingShape };
        const int naturalFlightSeconds = 100;
        for (int frame = 0; frame < FlightSamplesPerSecond * naturalFlightSeconds; frame++)
        {
            flock._PhysicsProcess(FlightSampleSeconds);
            for (int i = 0; i < Gulls.FlockSize; i++)
            {
                var bird = flock.Observe(i);
                launch.Check(i, bird.Position, bird.Heading, bird.Launching, bird.Soaring, bird.Perched, bird.OnRail);
                if (frame > 0 && previous[i].Position.DistanceSquaredTo(bird.Position) > 0.000001f)
                    VerifyClearance(space, wings, ray, previous[i].Position, bird.Position,
                        bird.Soaring && previous[i].Soaring, i, frame);
                if (bird.Perched && previous[i].Position != bird.Position) VerifySupport(space, ray, bird.Position);
                rock |= bird.Perched && !bird.OnRail;
                rail |= bird.OnRail;
                previous[i] = (bird.Position, bird.Soaring);
            }
        }
        VerifyTouchdown(flock, rock, rail);
        launch.Verify();
    }

    private static void VerifyTouchdown(Gulls flock, bool rock, bool rail)
    {
        if (!rock || !rail) throw new InvalidOperationException($"Natural touchdown missing: rock={rock}, rail={rail}.");
        var (verticalSpeed, lowApproaches) = flock.LandingStats;
        GD.Print($"Low-approach landings={lowApproaches}, maximum touchdown vertical speed={verticalSpeed:F3} m/s.");
        if (lowApproaches == 0)
            throw new InvalidOperationException("No natural low approach reached its perch.");
        if (!float.IsFinite(verticalSpeed) || Mathf.Abs(verticalSpeed) > MaxTouchdownVerticalSpeed)
            throw new InvalidOperationException($"Vertical touchdown speed {verticalSpeed:F3} m/s exceeded {MaxTouchdownVerticalSpeed:F2} m/s.");
    }

    private static void VerifyPause(Gulls flock)
    {
        var old = new Vector3[Gulls.FlockSize];
        var actor = flock.GetNode<AnimationPlayer>("Gull00/AnimationPlayer");
        double poseTime = actor.CurrentAnimationPosition;
        for (int i = 0; i < old.Length; i++) old[i] = flock.Observe(i).Position;
        flock.EnvironmentRate = 0;
        flock._PhysicsProcess(1);
        for (int i = 0; i < old.Length; i++)
            if (flock.Observe(i).Position != old[i]) throw new InvalidOperationException("Paused bird moved.");
        if (actor.CurrentAnimationPosition != poseTime) throw new InvalidOperationException("Paused bird kept animating.");
        flock.EnvironmentRate = 1;
    }

    private sealed class DepartureSamples
    {
        private const float Dt = (float)FlightSampleSeconds;
        private readonly Vector3[] _last = new Vector3[Gulls.FlockSize], _velocity = new Vector3[Gulls.FlockSize],
            _heading = new Vector3[Gulls.FlockSize];
        private readonly bool[] _launch = new bool[Gulls.FlockSize], _rail = new bool[Gulls.FlockSize];
        private readonly float[] _watch = new float[Gulls.FlockSize];
        private int _rockCount, _railCount;
        private float _maxCourse, _maxHeading;
        private readonly AnimationPlayer[] _players = new AnimationPlayer[Gulls.FlockSize];
        private readonly System.Collections.Generic.HashSet<string> _seen = new();
        private readonly double _toeOff;

        internal DepartureSamples(Gulls flock)
        {
            for (int i = 0; i < _players.Length; i++)
                _players[i] = flock.GetNode<AnimationPlayer>($"Gull{i:D2}/AnimationPlayer");
            _toeOff = _players[0].GetAnimation("takeoff").GetMarkerTime("toe_off");
        }

        internal void Check(int i, Vector3 p, Vector3 facing, bool launching, bool soaring, bool perched, bool rail)
        {
            if (perched) _rail[i] = rail;
            CheckCue(i, perched);
            if (_launch[i] && soaring)
            {
                _watch[i] = 0.75f;
                if (_rail[i]) _railCount++; else _rockCount++;
            }
            var velocity = (p - _last[i]) / Dt;
            if (_watch[i] > 0 && soaring && Mathf.Min(velocity.Length(), _velocity[i].Length()) > 3)
            {
                _maxCourse = Mathf.Max(_maxCourse, Mathf.RadToDeg(_velocity[i].AngleTo(velocity)));
                _maxHeading = Mathf.Max(_maxHeading, Mathf.RadToDeg(_heading[i].AngleTo(facing)));
                if (_velocity[i].DistanceTo(velocity) > 12 * Dt)
                    throw new InvalidOperationException($"Bird {i} changed velocity abruptly on departure at {p}: {_velocity[i]} to {velocity}.");
            }
            _watch[i] -= Dt;
            _last[i] = p;
            _heading[i] = facing;
            _velocity[i] = velocity;
            _launch[i] = launching;
        }

        private void CheckCue(int i, bool perched)
        {
            var player = _players[i];
            string clip = player.AssignedAnimation;
            _seen.Add(clip);
            if (clip != "takeoff" || !player.IsPlaying()) return;
            double time = player.CurrentAnimationPosition;
            if (time < _toeOff - 0.001 && !perched || time > _toeOff + Dt && perched)
                throw new InvalidOperationException($"Bird {i}: perch contact disagrees with the keyed toe-off at {time:F3}s.");
        }

        internal void Verify()
        {
            GD.Print($"Rock launches={_rockCount}, rail launches={_railCount}, largest step in course={_maxCourse:F2}°, facing={_maxHeading:F2}° at 24 Hz.");
            if (_rockCount == 0 || _railCount == 0 || _maxCourse > 6 || _maxHeading > 6)
                throw new InvalidOperationException("Expected smooth takeoffs from both support types.");
            if (!_seen.IsSupersetOf(new[] { "perch", "turn", "takeoff", "flap", "glide", "land", "settle" }))
                throw new InvalidOperationException($"Missing live gull animation. Saw {string.Join(", ", _seen)}.");
        }
    }

    private static void VerifyClearance(PhysicsDirectSpaceState3D space, PhysicsShapeQueryParameters3D wings,
        PhysicsRayQueryParameters3D ray, Vector3 from, Vector3 to, bool soaring, int index, int frame)
    {
        ray.From = from;
        ray.To = to;
        using var hit = space.IntersectRay(ray);
        if (hit.Count != 0)
            throw new InvalidOperationException($"Bird {index} crossed {hit["collider"]} from {from} to {to} at frame {frame}.");
        if (!soaring) return;
        wings.Transform = new Transform3D(Basis.Identity, from);
        wings.Motion = to - from;
        float safe = space.CastMotion(wings)[0];
        if (safe < 1) throw new InvalidOperationException($"Wing {index} crossed geometry at frame {frame} from {from} to {to} (safe={safe:F5}).");
    }

    private static void VerifySupport(PhysicsDirectSpaceState3D space, PhysicsRayQueryParameters3D ray, Vector3 body)
    {
        var feet = body - Vector3.Up * GullModel.FootHeight;
        ray.From = feet + Vector3.Up * 0.05f;
        ray.To = feet - Vector3.Up * 0.05f;
        if (space.IntersectRay(ray).Count == 0) throw new InvalidOperationException($"No support under feet at {feet}.");
    }

    private async Task<(double Seconds, float Height)> VerifyWeather(WatchStation station, Gulls flock,
        WatchStation.SeaState weather)
    {
        station.Ocean.TransitionSeconds = 0.1f;
        await SettleWeather(station, weather);
        var departure = MeasureDeparture(station, flock, weather);
        await SettleWeather(station, WatchStation.SeaState.BlueHour);
        VerifyAcceleratedReturn(station, flock, weather);
        return departure;
    }

    private async Task SettleWeather(WatchStation station, WatchStation.SeaState weather)
    {
        if (station.SetWeather(weather) != Error.Ok)
            throw new InvalidOperationException($"Could not set weather to {weather}.");
        const int transitionFrames = 12;
        for (int i = 0; i < transitionFrames; i++) await ToSignal(this, SignalName.ProcessFrame);
    }

    private static (double Seconds, float Height) MeasureDeparture(WatchStation station, Gulls flock,
        WatchStation.SeaState weather)
    {
        var samples = new OffshoreHeights(station.GlobalPosition);
        int frame = 0;
        while (frame < DepartureTimeoutSeconds * FlightSamplesPerSecond && flock.Visible)
        {
            flock._PhysicsProcess(FlightSampleSeconds);
            samples.Record(flock);
            frame++;
        }
        if (flock.Visible)
        {
            for (int i = 0; i < Gulls.FlockSize; i++)
            {
                var bird = flock.Observe(i);
                if (bird.Mode != Watcher.Domain.Environment.GullActivity.Offshore)
                    GD.Print($"Bird {i} in {bird.Mode} at {bird.Position} heading {bird.Heading}.");
            }
            throw new InvalidOperationException($"Flock failed to leave in {weather} within {DepartureTimeoutSeconds}s.");
        }
        float height = samples.Average(weather);
        double seconds = frame * FlightSampleSeconds;
        GD.Print($"{weather} departure took {seconds:F1}s, mean height at {OffshoreSampleRadius:F0}m was {height:F1} m.");
        return (seconds, height);
    }

    private static void VerifyDeadCalmDeparture((double Seconds, float Height) calm, (double Seconds, float Height) squall)
    {
        if (calm.Seconds < MinDeadCalmDepartureSeconds || calm.Seconds > MaxDeadCalmDepartureSeconds)
            throw new InvalidOperationException($"Dead calm departure took {calm.Seconds:F1}s. Expected {MinDeadCalmDepartureSeconds}–{MaxDeadCalmDepartureSeconds}s.");
        if (calm.Height < MinDeadCalmHeight || calm.Height > MaxDeadCalmHeight || squall.Height - calm.Height < MinWeatherAltitudeDifference)
            throw new InvalidOperationException($"Expected a low dead calm departure and a higher squall departure. Heights were {calm.Height:F1}m and {squall.Height:F1}m.");
    }

    private sealed class OffshoreHeights(Vector3 origin)
    {
        private readonly bool[] _sampled = new bool[Gulls.FlockSize];
        private int _count;
        private float _heightSum;

        internal void Record(Gulls flock)
        {
            for (int i = 0; i < _sampled.Length; i++)
            {
                if (_sampled[i]) continue;
                var bird = flock.Observe(i);
                var offset = bird.Position - origin;
                if (!bird.Soaring || GullHabitat.Flat(offset).LengthSquared() < OffshoreSampleRadius * OffshoreSampleRadius)
                    continue;
                _sampled[i] = true;
                _count++;
                _heightSum += offset.Y;
            }
        }

        internal float Average(WatchStation.SeaState weather)
        {
            if (_count != Gulls.FlockSize || !float.IsFinite(_heightSum))
                throw new InvalidOperationException($"{weather} departure captured {_count}/{Gulls.FlockSize} valid offshore height samples.");
            return _heightSum / _count;
        }
    }

    private static void VerifyAcceleratedReturn(WatchStation station, Gulls flock, WatchStation.SeaState weather)
    {
        var before = flock.SweepStats;
        station.Clock.SetRateMultiplier(IslandClock.MaxRate);
        try
        {
            for (int i = 0; i < ReturnSamplesPerSecond * RealSecondsToReturn; i++)
                flock._PhysicsProcess(1.0 / ReturnSamplesPerSecond);
        }
        finally { station.Clock.SetRateMultiplier(IslandClock.StandardRate); }
        for (int i = 0; i < Gulls.FlockSize; i++)
            if (GullHabitat.Flat(flock.Observe(i).Position - station.GlobalPosition).LengthSquared() > MaxReturnRadius * MaxReturnRadius)
                throw new InvalidOperationException($"Bird {i} failed to return after {weather}.");
        var after = flock.SweepStats;
        VerifySweepBudget(after.Exact - before.Exact, after.BroadPhase - before.BroadPhase, weather);
    }

    private static void VerifySweepBudget(int exact, int broadPhase, WatchStation.SeaState weather)
    {
        GD.Print($"20× return after {weather}: exact sweeps={exact}, broad-phase clearances={broadPhase}.");
        if (exact <= 0 || broadPhase < (exact + broadPhase) * MinBroadPhaseShare)
            throw new InvalidOperationException($"Expected near-field sweeps and at least {MinBroadPhaseShare:P0} broad-phase clearances during 20× return.");
    }
}
