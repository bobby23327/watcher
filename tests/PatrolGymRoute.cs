using Godot;
using System;
using System.Threading.Tasks;

public partial class PatrolGymRoute : AsyncSceneTest
{
    private const string ScenePath = "res://game/gym/3C_Metrics_Gym.tscn";
    private const string Forward = "survey_forward", Sprint = "survey_fast";
    private const string LookLeft = "patrol_look_left", LookRight = "patrol_look_right";
    private const float LookAheadRadians = 0.28f, DeckTolerance = 0.10f;
    private const float StallSeconds = 0.45f, MaxUnsupportedSeconds = 0.065f;
    private const float MinimumTravelPerSecond = 0.10f, FlightTimeoutSeconds = 12f;
    private TraversalGym _gym;
    private PatrolPlayer _player;
    private float _radius, _travelAngle;
    private int _longestUnsupported;

    protected override async Task RunTest()
    {
        if (Array.Exists(OS.GetCmdlineUserArgs(), arg => arg == "--physics-120")) Engine.PhysicsTicksPerSecond = 120;
        _gym = GD.Load<PackedScene>(ScenePath).Instantiate<TraversalGym>();
        Root.AddChild(_gym);
        _player = _gym.GetNode<PatrolPlayer>("Player");
        _radius = _gym.InnerRadius + _gym.FlightWidth * 0.5f;
        await Settle();
        _travelAngle = CurrentAngle();
        await RunPair(1, 1, 2);
        await Settle();
        await TurnForDescent();
        await RunPair(-1, 1, 0);
        await Settle();
        RequireLanding(0);
        GD.Print($"Patrol gym ({Engine.PhysicsTicksPerSecond} Hz): continuous sprint crossed both flights in both directions; longest unsupported streak {_longestUnsupported} ticks.");
        _gym.QueueFree();
        await ToSignal(this, SignalName.ProcessFrame);
        Quit();
    }

    private async Task RunPair(int direction, int middle, int end)
    {
        Input.ActionPress(Sprint);
        Input.ActionPress(Forward);
        try
        {
            await RunToLanding(direction, middle);
            await RunToLanding(direction, end);
        }
        finally
        {
            Input.ActionRelease(Forward);
            Input.ActionRelease(Sprint);
            ReleaseLook();
        }
    }

    private async Task RunToLanding(int direction, int level)
    {
        int idle = 0, air = 0;
        int rate = Engine.PhysicsTicksPerSecond;
        for (int tick = 0; tick < rate * FlightTimeoutSeconds; tick++)
        {
            Aim(direction);
            float previous = CurrentAngle();
            await ToSignal(this, SignalName.PhysicsFrame);
            float change = Mathf.AngleDifference(previous, CurrentAngle());
            _travelAngle += change;
            idle = direction * change * _radius * rate < MinimumTravelPerSecond ? idle + 1 : 0;
            air = _player.IsOnFloor() ? 0 : air + 1;
            _longestUnsupported = Math.Max(_longestUnsupported, air);
            if (air > rate * MaxUnsupportedSeconds || idle > rate * StallSeconds)
                throw new InvalidOperationException($"Spiral to floor {level} stalled or lost support: {_player.Position}, {idle} stalled ticks, {air} airborne ticks.");
            if (direction * (_travelAngle - level * Mathf.Tau) < 0) continue;
            RequireLanding(level);
            return;
        }
        throw new TimeoutException($"Could not reach floor {level} from {_player.Position}.");
    }

    private float CurrentAngle() => Mathf.Atan2(_player.Position.Z, _player.Position.X);

    private void RequireLanding(int level)
    {
        string name = level switch { 0 => "StairEntry", 1 => "MiddleLanding", 2 => "UpperLanding", _ => throw new ArgumentOutOfRangeException(nameof(level)) };
        var deck = _gym.GetNode<Marker3D>($"Markers/{name}").Position;
        if (!_player.IsOnFloor() || Mathf.Abs(_player.Position.Y - deck.Y) > DeckTolerance)
            throw new InvalidOperationException($"Expected support at {name}, got {_player.Position}.");
        GD.Print($"Patrol gym reached {name} at {_player.Position}.");
    }

    private float Aim(int direction)
    {
        float angle = CurrentAngle() + direction * LookAheadRadians;
        var target = new Vector3(Mathf.Cos(angle) * _radius, _player.Position.Y, Mathf.Sin(angle) * _radius);
        var towards = target - _player.Position;
        float desired = Mathf.Atan2(-towards.X, -towards.Z);
        float delta = Mathf.AngleDifference(_player.Rotation.Y, desired);
        var profile = _player.ViewProfile;
        float maxTurn = Mathf.DegToRad(profile.LookDegreesPerSecond) / Engine.PhysicsTicksPerSecond;
        float ratio = Mathf.Min(1, Mathf.Abs(delta) / maxTurn);
        float strength = Mathf.Lerp(profile.LookDeadzone, 1f, Mathf.Pow(ratio, 1f / profile.LookExponent));
        Input.ActionRelease(delta > 0 ? LookRight : LookLeft);
        Input.ActionPress(delta > 0 ? LookLeft : LookRight, strength);
        return Mathf.Abs(delta);
    }

    private static void ReleaseLook()
    {
        Input.ActionRelease(LookLeft);
        Input.ActionRelease(LookRight);
    }

    private async Task Settle()
    {
        for (int i = 0; i < Engine.PhysicsTicksPerSecond / 2; i++)
            await ToSignal(this, SignalName.PhysicsFrame);
    }

    private async Task TurnForDescent()
    {
        const float tolerance = 0.04f;
        for (int tick = 0; tick < Engine.PhysicsTicksPerSecond * 3; tick++)
        {
            if (Aim(-1) < tolerance) return;
            await ToSignal(this, SignalName.PhysicsFrame);
        }
        throw new TimeoutException("Right-stick look could not align the player for the return flight.");
    }
}
