using Godot;
using System;
using System.Threading.Tasks;

public partial class PatrolStormTest : AsyncSceneTest
{
    private static readonly Vector3 OffshorePlatform = new(240, 40, 0);
    private Main _game;
    private PatrolPlayer _player;
    private Weather _weather;
    private float _baseFov;

    protected override async Task RunTest()
    {
        _game = GD.Load<PackedScene>("res://game/main.tscn").Instantiate<Main>();
        Root.AddChild(_game);
        _player = _game.Player;
        _baseFov = _player.Lens.Fov;
        _weather = _game.Station.Ocean;
        var floor = new StaticBody3D { Position = OffshorePlatform - Vector3.Up };
        floor.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(50, 2, 50) } });
        _game.AddChild(floor);
        var porch = _game.Start.GlobalPosition;
        float calm = await Stride(0, 0);
        float headwind = await Stride(0, HorizontalWind.GaleSpeed);
        Require(headwind < calm * 0.90f, $"Headwind travel {headwind:F2} vs calm {calm:F2}.");
        await CheckCrosswind();
        await CheckTelescope();
        await CheckShelter();
        await CheckStationaryStorm(porch);
        await CheckWindCoverExit();
        _game.QueueFree();
        await ToSignal(_game, Node.SignalName.TreeExited);
        await Task.Delay(TimeSpan.FromMilliseconds(160));
        GD.Print("Patrol gusts, shelter, telescope, impact impulse and recovery passed.");
        Quit();
    }

    private void Spawn(Vector3 position)
    {
        _game.Start.GlobalTransform = new Transform3D(Basis.Identity, position);
        _game.SpawnPlayer();
    }

    private async Task<float> Stride(float fromDegrees, float speed)
    {
        _weather.SetConditions(new AirConditions(fromDegrees, speed, 0));
        Spawn(OffshorePlatform + Vector3.Up * 0.08f);
        await Frames(24);
        float start = _player.Position.Z;
        Input.ActionPress("survey_forward");
        await Frames(96);
        Input.ActionRelease("survey_forward");
        return start - _player.Position.Z;
    }

    private async Task CheckCrosswind()
    {
        foreach (int sign in new[] { -1, 1 })
        {
            _weather.SetConditions(new AirConditions(sign > 0 ? 270 : 90, HorizontalWind.GaleSpeed, 0));
            Spawn(OffshorePlatform + Vector3.Up * 0.08f);
            await CheckPassingGust(sign);
        }
        _player.SetControlled(false);
        Require(Mathf.IsZeroApprox(_player.Lens.Rotation.Z) && Mathf.IsEqualApprox(_player.Lens.Fov, _baseFov),
            "Cursor release retained the storm camera pose.");
        _player.SetControlled(true);
    }

    private async Task CheckPassingGust(int sign)
    {
        bool feltPeak = false, feltLull = false;
        for (int frame = 0; frame < 1800 && !feltLull; frame++)
        {
            if (frame % 150 == 0)
            {
                bool forward = (frame / 150) % 2 == 0;
                Input.ActionRelease(forward ? "survey_back" : "survey_forward");
                Input.ActionPress(forward ? "survey_forward" : "survey_back");
            }
            await ToSignal(this, SignalName.PhysicsFrame);
            float widening = _player.Lens.Fov - _baseFov;
            Require(widening <= 3.51f, "Gust exceeded the FOV limit.");
            feltPeak |= sign * _player.Velocity.X > 0.16f && sign * _player.Lens.RotationDegrees.Z > 0.5f && widening > 1.9f;
            feltLull = feltPeak && Mathf.Abs(_player.Velocity.X) < 0.01f && Mathf.Abs(_player.Lens.RotationDegrees.Z) < 0.08f;
        }
        Input.ActionRelease("survey_forward");
        Input.ActionRelease("survey_back");
        Require(feltPeak && feltLull, "Patrol must feel both a downwind push and a quiet interval.");
    }

    private async Task CheckShelter()
    {
        var storm = _game.GetNode<PatrolStorm>("Storm");
        _weather.SetConditions(new AirConditions(270, HorizontalWind.GaleSpeed, 40));
        Spawn(_game.Station.Shelter.ToGlobal(new Vector3(0, 0.1f, 2.6f)));
        await Frames(90);
        Require(_game.Station.Shelter.Encloses(_player.EyePosition()), "Shelter fixture is outside the tower.");
        Require(storm.Exposure.Sheltered && storm.Exposure.Rain == 0f, "Tower cover must stop rain at the lens.");
        Require(Mathf.Abs(_player.Velocity.X) < 0.02f && Mathf.Abs(_player.Lens.Rotation.Z) < 0.001f
            && Mathf.IsEqualApprox(storm.ShelterFovOffset, -1.5f), "The service room must settle and gently narrow the view.");
        var comfort = _player.Comfort;
        _player.ApplyCameraComfort(comfort with { ReducedMotion = true });
        await Frames(18);
        Require(storm.ShelterFovOffset == 0f && Mathf.IsEqualApprox(_player.Lens.Fov, _baseFov),
            "Reduced motion must keep the chosen FOV in shelter.");
        _player.ApplyCameraComfort(comfort);
    }

    private async Task CheckTelescope()
    {
        var scope = _player.Hands.Unhook(ChestHook.MiddleLeft) as TelescopeItem
            ?? throw new InvalidOperationException("The keeper must carry a telescope on the chest.");
        _player.Hands.Equip(KeeperHand.Left, scope)?.Free();
        SendUse(true);
        await Frames(25);
        Require(scope.ViewVisible && _player.Lens.Fov < _baseFov * .25f, "Raising the telescope did not magnify the patrol view.");
        float yawPeak = 0;
        for (int i = 0; i < 1800 && yawPeak <= 0.08f; i++)
        {
            await ToSignal(this, SignalName.ProcessFrame);
            yawPeak = Mathf.Max(yawPeak, Mathf.Abs(_player.Lens.GlobalRotationDegrees.Y));
        }
        Require(yawPeak > 0.08f, "A full gale produced no observable aiming interference.");
        SendUse(false);
        await Frames(24);
        Require(_player.Lens.Fov >= _baseFov && Mathf.Abs(_player.Lens.GlobalRotationDegrees.Y) < 0.01f,
            "Lowering the telescope failed to restore the intended heading and field of view.");
    }

    private async Task CheckStationaryStorm(Vector3 porch)
    {
        var thunder = _game.Station.GetNode<StormThunder>("Soundscape/Thunder");
        var surf = _game.Station.GetNode<Surf>("Weather/Sea/Surf");
        _game.GetNode<PatrolStorm>("Storm").StandingGustDrift = 0;
        _game.Station.SetWeather(WatchStation.SeaState.Squall);
        Spawn(porch);
        await Frames(60);
        bool heardThunder = false, feltBreaker = false;
        void Peal(float strength) => heardThunder |= strength > 0.9f;
        void Breaker(Vector3 at, float speed) => feltBreaker |= speed >= 8f && at.DistanceTo(_player.EyePosition()) < 48f;
        thunder.NearPealArrived += Peal;
        surf.RockStruck += Breaker;
        thunder.OnDischarge(_player.EyePosition() + Vector3.Back * 110f, int.MaxValue);
        float height = _player.Lens.GlobalPosition.Y;
        int quietFrames = 0;
        bool feltPressure = false;
        for (int i = 0; i < 2400 && quietFrames < 24; i++)
        {
            await ToSignal(this, SignalName.ProcessFrame);
            float pitch = Mathf.Abs(_player.Lens.GlobalRotationDegrees.X);
            if (heardThunder && pitch > 0.03f) feltPressure = true;
            Require(pitch <= 4.01f &&
                Mathf.Abs(_player.Lens.GlobalPosition.Y - height) < 0.001f,
                "A pressure pulse displaced the eye or exceeded the recoil range.");
            quietFrames = heardThunder && feltBreaker && pitch < 0.01f ? quietFrames + 1 : 0;
        }
        surf.RockStruck -= Breaker;
        thunder.NearPealArrived -= Peal;
        Require(feltPressure && quietFrames == 24, "A near peal must move the view briefly and allow it to settle after the breaker.");
    }

    private async Task Frames(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(this, SignalName.PhysicsFrame);
    }

    private static void SendUse(bool pressed)
    {
        using var input = new InputEventAction { Action = "keeper_use_left", Pressed = pressed };
        Input.ParseInputEvent(input);
        Input.FlushBufferedEvents();
    }

    private async Task CheckWindCoverExit()
    {
        var wall = new StaticBody3D { Position = OffshorePlatform + new Vector3(-3f, 1.5f, 0f) };
        wall.AddChild(new CollisionShape3D { Shape = new BoxShape3D { Size = new Vector3(0.2f, 3f, 4f) } });
        _game.AddChild(wall);
        _weather.SetConditions(new AirConditions(270, 24, 0));
        Spawn(OffshorePlatform + Vector3.Up * 0.08f);
        await Frames(24);
        wall.CollisionLayer = 0;
        await CheckWindSlamMotion();
        wall.QueueFree();
    }

    private async Task CheckWindSlamMotion()
    {
        const float ObservationSeconds = 0.9f;
        const float MaximumYawDegreesPerSecond = 36f;
        const float AngleToleranceDegrees = 0.01f;
        const float MinimumPeakDegrees = 2.6f;
        float previousDelta = 0f;
        float previousYaw = _player.Lens.RotationDegrees.Y;
        float peak = 0f, maxStep = 0f;
        for (float elapsed = 0f; elapsed < ObservationSeconds;)
        {
            await ToSignal(this, SignalName.ProcessFrame);
            float yaw = _player.Lens.RotationDegrees.Y;
            float step = Mathf.Abs(yaw - previousYaw);
            Require(step <= MaximumYawDegreesPerSecond * previousDelta + AngleToleranceDegrees,
                $"Leaving wind cover caused a {step:F3}° yaw jump over {previousDelta:F3}s.");
            maxStep = Mathf.Max(maxStep, step);
            peak = Mathf.Max(peak, Mathf.Abs(yaw));
            previousYaw = yaw;
            elapsed += previousDelta;
            previousDelta = (float)_player.GetProcessDeltaTime();
        }
        Require(peak >= MinimumPeakDegrees && Mathf.Abs(previousYaw) < AngleToleranceDegrees,
            $"The wind response must rise and settle. Peak {peak:F2}°, settled yaw {previousYaw:F3}°.");
        GD.Print($"Wind cover exit peaked at {peak:F2}° with a {maxStep:F2}° maximum frame step.");
    }

    private static void Require(bool condition, string reason)
    {
        if (!condition) throw new InvalidOperationException(reason);
    }
}
