using Godot;
using System;
using System.Threading.Tasks;

public partial class GullFlightTest : AsyncSceneTest
{
    protected override async Task RunTest()
    {
        var station = GD.Load<PackedScene>("res://world/watch_station.tscn").Instantiate<WatchStation>();
        Root.AddChild(station);
        await ToSignal(this, SignalName.PhysicsFrame);
        await ToSignal(this, SignalName.PhysicsFrame);
        var flock = station.Ocean.GetNode<Gulls>("Gulls");
        flock.SetPhysicsProcess(false);
        VerifyFlight(flock);
        VerifyPause(flock);
        await VerifyWeather(station, flock, WatchStation.SeaState.Squall);
        await VerifyWeather(station, flock, WatchStation.SeaState.DeadCalm);
        GD.Print("Gull flight, rock and rail perches, pause, departure and return passed.");
        Quit();
    }

    private static void VerifyFlight(Gulls flock)
    {
        bool rock = false, rail = false;
        var launch = new DepartureSamples(flock);
        var old = new Vector3[Gulls.FlockSize];
        var soaring = new bool[Gulls.FlockSize];
        var space = flock.GetWorld3D().DirectSpaceState;
        using var ray = new PhysicsRayQueryParameters3D { HitBackFaces = true };
        using var wingShape = new SphereShape3D { Radius = GullModel.HalfSpan };
        using var wings = new PhysicsShapeQueryParameters3D { Shape = wingShape };
        for (int frame = 0; frame < 24 * 100; frame++)
        {
            flock._PhysicsProcess(1.0 / 24);
            for (int i = 0; i < Gulls.FlockSize; i++)
            {
                var bird = flock.Observe(i);
                launch.Check(i, bird.Position, bird.Heading, bird.Launching, bird.Soaring, bird.Perched, bird.OnRail);
                if (frame > 0 && old[i].DistanceSquaredTo(bird.Position) > 0.000001f)
                    VerifyClearance(space, wings, ray, old[i], bird.Position, bird.Soaring && soaring[i]);
                if (bird.Perched && old[i] != bird.Position) VerifySupport(space, ray, bird.Position);
                rock |= bird.Perched && !bird.OnRail;
                rail |= bird.OnRail;
                old[i] = bird.Position;
                soaring[i] = bird.Soaring;
            }
        }
        if (!rock || !rail) throw new InvalidOperationException($"Natural touchdown missing: rock={rock}, rail={rail}.");
        launch.Verify();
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
        private const float Dt = 1f / 24;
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
                    throw new InvalidOperationException($"Bird {i} changed velocity abruptly on departure at {p}.");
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
        PhysicsRayQueryParameters3D ray, Vector3 from, Vector3 to, bool soaring)
    {
        ray.From = from;
        ray.To = to;
        if (space.IntersectRay(ray).Count != 0) throw new InvalidOperationException($"Body crossed geometry at {to}.");
        if (!soaring) return;
        wings.Transform = new Transform3D(Basis.Identity, from);
        wings.Motion = to - from;
        if (space.CastMotion(wings)[0] < 1) throw new InvalidOperationException($"Wing crossed geometry at {to}.");
    }

    private static void VerifySupport(PhysicsDirectSpaceState3D space, PhysicsRayQueryParameters3D ray, Vector3 body)
    {
        var feet = body - Vector3.Up * GullModel.FootHeight;
        ray.From = feet + Vector3.Up * 0.05f;
        ray.To = feet - Vector3.Up * 0.05f;
        if (space.IntersectRay(ray).Count == 0) throw new InvalidOperationException($"No support under feet at {feet}.");
    }

    private async Task VerifyWeather(WatchStation station, Gulls flock, WatchStation.SeaState weather)
    {
        station.Ocean.TransitionSeconds = 0.1f;
        station.SetWeather(weather);
        for (int i = 0; i < 12; i++) await ToSignal(this, SignalName.ProcessFrame);
        for (int i = 0; i < 24 * 65 && flock.Visible; i++) flock._PhysicsProcess(1.0 / 24);
        if (flock.Visible)
            throw new InvalidOperationException($"Flock failed to leave in {weather}.");
        station.SetWeather(WatchStation.SeaState.BlueHour);
        for (int i = 0; i < 12; i++) await ToSignal(this, SignalName.ProcessFrame);
        station.Clock.SetRateMultiplier(IslandClock.MaxRate);
        for (int i = 0; i < 60 * 3; i++) flock._PhysicsProcess(1.0 / 60);
        station.Clock.SetRateMultiplier(IslandClock.StandardRate);
        for (int i = 0; i < Gulls.FlockSize; i++)
            if (GullHabitat.Flat(flock.Observe(i).Position - flock.GlobalPosition).Length() > 75)
                throw new InvalidOperationException($"Bird {i} failed to return after {weather}.");
    }
}
