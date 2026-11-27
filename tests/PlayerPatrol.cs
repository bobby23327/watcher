using Godot;
using System;
using System.Linq;
using System.Threading.Tasks;

public partial class PlayerPatrol : AsyncSceneTest
{
    public const string GameScene = "res://game/main.tscn";
    public const string Forward = "survey_forward";
    public const string Back = "survey_back";
    public const string Left = "survey_left";
    public const string Right = "survey_right";
    public const string Rise = "survey_rise";
    public const string Dive = "survey_descend";
    public const string Fast = "survey_fast";
    public const float ArrivalRadius = 0.24f;
    public const float WalkTimeout = 12.0f;
    public const float SpawnClearance = 0.12f;
    public const float FloorSettleTime = 0.35f;
    public const float MaxBrakingDistance = 0.45f;
    public const float MaxStoppedSpeed = 0.03f;
    public const float SpeedRatioTolerance = 0.08f;
    public const float PaceSampleTime = 0.38f;
    public const float MinHopHeight = 0.16f;
    public const float MaxHopHeight = 1.0f;
    public const float HopSampleTime = 1.4f;
    public const float HopPressTime = 0.05f;
    public const float SurfSettleTime = 6.0f;
    public const float DiveHoldTime = 2.0f;
    public const float AscentHoldTime = 4.0f;
    private static readonly Vector3 StrandStart = new(-63.5f, 2.043f, 41.5f);
    private static readonly Vector2[] SwimTransect =
        [new(-63.5f, 41.5f), new(-63.5f, 49.5f), new(-63.5f, 52.5f), new(-63.5f, 55.5f), new(-63.5f, 61.5f)];
    private Main _game;
    private Marker3D _start;
    private SurveyWalker _player;
    private Camera3D _camera;
    private WatchStation _station;
    private int _failures = 0;
    private Godot.Collections.Array<AudioStreamPlayer> _voices;
    private Godot.Collections.Dictionary<string, bool> _usedClips = new();

    protected override async Task RunTest()
    {
        await StartPatrol();
        if (OS.GetCmdlineUserArgs().Contains("--daylight-only"))
            await CheckDaylightPatrol();
        else
            await CheckFullPatrol();
        await FinishPatrol();
    }

    private async Task CheckFullPatrol()
    {
        ListenForGroundSounds();
        CheckSpawn();
        var island = _station.GetNode<WindowStationIsland>("BasaltIsland");
        await WalkTo(Horizontal(island.ToGlobal(island.Layout["route"].AsVector3Array()[1])));
        await CheckPaces();
        await CheckDoorway();
        await CheckHop();
        await CheckStairs();
        await CheckDeveloperReturn();
        await CheckSurveyRemoval();
        await CheckBridge();
        await CheckShore();
        PhysicsFrame -= RecordGroundSounds;
        CheckGroundSounds();
    }

    private async Task FinishPatrol()
    {
        var spectator = new Camera3D { Transform = _camera.GlobalTransform };
        _game.AddChild(spectator);
        spectator.MakeCurrent();
        _player.Free();
        await ToSignal(this, SceneTree.SignalName.PhysicsFrame);
        _game.QueueFree();
        await ToSignal(_game, Node.SignalName.TreeExited);
        // Fixed-step physics can finish a patrol before the audio thread retires the final peal.
        await Task.Delay(TimeSpan.FromMilliseconds(160));
        GD.Print(string.Format("Player patrol finished with {0} failure(s).", _failures));
        Quit(_failures > 0 ? 1 : 0);
    }

    private async Task CheckDaylightPatrol()
    {
        CheckSpawn();
        await CheckWalkingDuringStoryHold();
        CheckDaylightPreviewInPatrol();
        using var hold = _station.Clock.BeginStoryTimeHold();
        await CheckSurveyRemoval();
        Check(hold.IsActive, "Removing the tour released a story-owned lock.");
    }

    private async Task StartPatrol()
    {
        string configuredScene = (string)ProjectSettings.GetSetting("application/run/main_scene");
        if (ChangeSceneToFile(configuredScene) != Error.Ok)
            throw new InvalidOperationException($"Cannot start {configuredScene}.");
        await ToSignal(this, SceneTree.SignalName.SceneChanged);
        if (CurrentScene.Get("patrol_scene").AsString() != GameScene)
            throw new InvalidOperationException($"The startup scene must load {GameScene}.");
        await ToSignal(this, SceneTree.SignalName.SceneChanged);
        _game = CurrentScene as Main ?? throw new InvalidOperationException("F5 must enter the patrol scene.");
        if (_game.SceneFilePath != GameScene)
            throw new InvalidOperationException($"Unexpected patrol scene {_game.SceneFilePath}.");
        _player = _game.GetNode<SurveyWalker>("Player");
        _camera = _player.GetNode<Camera3D>("Lens");
        _start = _game.GetNode<Marker3D>("PlayerStart");
        _station = _game.GetNode<WatchStation>("WatchStation");
    }

    private void ListenForGroundSounds()
    {
        _voices = new(_player.GetNode<Footsteps>("Footsteps").GetChildren().Cast<AudioStreamPlayer>());
        PhysicsFrame += RecordGroundSounds;
    }

    private void CheckGroundSounds()
    {
        foreach (string surface in new Godot.Collections.Array<string> { "stone", "wood", "sand", "shallows" })
        {
            Check(_usedClips.ContainsKey(surface), string.Format("Missing footstep material on the patrol route: {0}.", surface));
        }
    }

    private void RecordGroundSounds()
    {
        foreach (var voice in _voices)
        {
            if (voice.Stream != null)
            {
                var clip = voice.Stream.ResourcePath.GetFile().GetBaseName();
                _usedClips[clip.Split('_')[0]] = true;
            }
        }
    }

    private void CheckSpawn()
    {
        var forward = -_start.GlobalBasis.Z.Slide(Vector3.Up).Normalized();
        var sight = -_camera.GlobalBasis.Z.Slide(Vector3.Up).Normalized();
        Check(Root.GetCamera3D() == _camera, "Player must own the active camera from the first frame.");
        Check(_player.GlobalPosition.IsEqualApprox(_start.GlobalPosition), "Spawn skipped marker position.");
        Check(sight.IsEqualApprox(forward), "Spawn skipped marker heading.");
        Check(_camera.GlobalPosition.IsEqualApprox(_player.EyePosition()), "First rendered eye must be at player.");
    }

    private async Task CheckDeveloperReturn()
    {
        var keptPose = _player.GlobalTransform;
        var keptSight = -_camera.GlobalBasis.Z;
        Check(!_game.HasSurvey, "Patrol eagerly loaded the developer survey.");
        var weather = _station.Weather;
        SendKey(Key.F3);
        SendKey(Key.V);
        SendKey(Key.Key2);
        Check(!_game.HasSurvey && _station.Weather == weather, "Survey shortcuts leaked into patrol.");
        SendKey(Key.Quoteleft);
        var display = _game.Display;
        Check(Root.GetCamera3D() != _camera && display.Visible, "Developer shortcut must switch camera and HUD.");
        CheckPaintEscape();
        SendKey(Key.Key2);
        SendKey(Key.Right);
        SendKey(Key.Tab);
        SendKey(Key.V);
        Check(_game.Display.GetNode<Control>("%AirSettings").IsVisibleInTree(), "V must open weather controls in flight.");
        SendKey(Key.Escape);
        Check(!_game.Display.IsEditing && Root.GetCamera3D() == _game.Rig.Camera
            && _game.Rig.CurrentMode == SurveyCamera.Mode.Fly, "Closing weather controls must resume flight.");
        await CheckFlightAtEnvironmentRates();
        Check(_station.Weather == WatchStation.SeaState.Squall, "Developer weather did not reach the running station.");
        SendKey(Key.Escape);
        Check(Root.GetCamera3D() == _camera && !display.Visible, "Escape must restore the player camera and HUD.");
        Check(_game.GetNode<WatchStation>("WatchStation") == _station, "Leaving developer tools replaced the world.");
        Check(_player.GlobalTransform.IsEqualApprox(keptPose), "Flying in developer tools moved the patrol player.");
        Check((-_camera.GlobalBasis.Z).IsEqualApprox(keptSight), "Developer camera leaked its heading into the patrol.");
        Check(Mathf.IsZeroApprox(_camera.GlobalRotation.Z), "Returning to patrol retained the previous strafe tilt.");
    }

    private async Task CheckWalkingDuringStoryHold()
    {
        var clock = _station.Clock;
        using var hold = clock.BeginStoryTimeHold(TimeOnly.MinValue);
        await CheckPaces();
        Check(clock.Daylight.Hour == 0 && hold.IsActive, "Player movement released the midnight story hold.");
        hold.Complete();
        Check(clock.StoryTime.Hour == 0, "Finishing the night patrol skipped the held hour.");
    }

    private void CheckDaylightPreviewInPatrol()
    {
        var clock = _station.Clock;
        SendKey(Key.Quoteleft);
        clock.PreviewDaylightAt(TimeOnly.MinValue);
        SendKey(Key.Escape);
        Check(Root.GetCamera3D() == _camera && clock.DaylightMode == DaylightMode.DeveloperPreview,
            "Returning to patrol cleared the daylight preview or failed to restore control.");
        SendKey(Key.Quoteleft);
        Check(_game.Display.GetNode<MenuButton>("%DaylightMenu").Text.Contains("00:00"),
            "Reopening the tour lost its midnight preview.");
        clock.ClearDaylightPreview();
        SendKey(Key.Quoteleft);
    }

    private async Task CheckSurveyRemoval()
    {
        var profile = _game.PaintProfile;
        SendKey(Key.Quoteleft);
        _game.Tour.Free();
        await ToSignal(this, SceneTree.SignalName.ProcessFrame);
        await ToSignal(this, SceneTree.SignalName.ProcessFrame);
        Check(!_game.HasSurvey && Root.GetCamera3D() == _camera && _player.IsPhysicsProcessing(),
            "Removing the active tour failed to return patrol controls.");
        SendKey(Key.Quoteleft);
        Check(_game.Display.Paint.Profile == profile && Root.GetCamera3D() == _game.Rig.Camera,
            "Reattaching the survey lost its session profile or lens.");
        SendKey(Key.Quoteleft);
    }

    private async Task CheckFlightAtEnvironmentRates()
    {
        var lens = _game.Rig.Camera;
        _station.Clock.SetRateMultiplier(0);
        var start = lens.GlobalPosition;
        Input.ActionPress(Forward);
        await WaitSeconds(PaceSampleTime);
        float pausedTravel = start.DistanceTo(lens.GlobalPosition);
        start = lens.GlobalPosition;
        _station.Clock.SetRateMultiplier(IslandClock.MaxRate);
        await WaitSeconds(PaceSampleTime);
        Input.ActionRelease(Forward);
        Check(pausedTravel > 0 && Mathf.Abs(pausedTravel - start.DistanceTo(lens.GlobalPosition)) < 0.01f,
            "Pausing or fast-forwarding the environment changed the survey camera's speed.");
        _station.Clock.SetRateMultiplier(1);
    }

    private void CheckPaintEscape()
    {
        SendKey(Key.F3);
        Check(_game.Display.Paint.IsVisibleInTree(), "F3 must open the survey paint controls.");
        SendKey(Key.Escape);
        Check(!_game.Display.Paint.IsVisibleInTree() && Root.GetCamera3D() == _game.Rig.Camera,
            "Closing paint controls must keep the developer survey active.");
    }

    private void SendKey(Key key)
    {
        var press = new InputEventKey();
        press.PhysicalKeycode = key;
        press.Pressed = true;
        Root.PushInput(press);
        var release = (InputEventKey)press.Duplicate();
        release.Pressed = false;
        Root.PushInput(release);
    }

    private async Task Respawn(Vector3 feet, float heading = 0.0f)
    {
        Steer(Vector3.Zero);
        _start.GlobalTransform = new Transform3D(new Basis(Vector3.Up, heading), feet);
        _game.SpawnPlayer();
        CheckSpawn();
        await WaitSeconds(FloorSettleTime);
        Check(_player.IsOnFloor(), string.Format("Player failed to find ground at {0}.", feet));
    }

    private async Task CheckPaces()
    {
        var island = _station.GetNode<WindowStationIsland>("BasaltIsland");
        var route = island.Layout["route"].AsVector3Array();
        int bridgeIndex = island.Layout["bridge_index"].AsInt32();
        var start = island.ToGlobal(route[bridgeIndex].Lerp(route[bridgeIndex + 1], 0.5f)) + Vector3.Up * SpawnClearance;
        _station.Clock.SetRateMultiplier(0);
        var pace = await PaceFrom(start, false, false);
        _station.Clock.SetRateMultiplier(IslandClock.MaxRate);
        var accelerated = await PaceFrom(start, false, false);
        Check(Mathf.Abs(accelerated - pace) <= pace * SpeedRatioTolerance, "Fast-forward changed the player's walking speed.");
        _station.Clock.SetRateMultiplier(1);
        var diagonal = await PaceFrom(start, true, false);
        var fast = await PaceFrom(start, false, true);
        Check(pace > 0.0f && fast > pace, string.Format("Fast pace {0:F2} must exceed walking pace {1:F2}.", fast, pace));
        Check(Mathf.Abs(diagonal - pace) <= pace * SpeedRatioTolerance, string.Format("Diagonal pace {0:F2} differs from {1:F2}.", diagonal, pace));
        var released = _player.GlobalPosition;
        await WaitSeconds(FloorSettleTime);
        Check(Horizontal(_player.Velocity).Length() < MaxStoppedSpeed, "Released player still moving.");
        Check(Horizontal(_player.GlobalPosition - released).Length() < MaxBrakingDistance, "Braking overshoots the rail.");
    }

    private async Task<float> PaceFrom(Vector3 feet, bool diagonal, bool fast)
    {
        await Respawn(feet, Mathf.Pi / 2.0f);
        Input.ActionPress(Forward);
        if (diagonal)
        {
            Input.ActionPress(Right);
        }
        if (fast)
        {
            Input.ActionPress(Fast);
        }
        await WaitSeconds(PaceSampleTime);
        var pace = Horizontal(_player.Velocity).Length();
        var travel = Horizontal(_player.GlobalPosition - feet);
        Check(travel.X < 0.0f, "Forward movement must follow the rotated marker.");
        if (diagonal)
        {
            Check(travel.Y < 0.0f, "Diagonal key press must contribute sideways movement.");
        }
        Input.ActionRelease(Forward);
        Input.ActionRelease(Right);
        Input.ActionRelease(Fast);
        return pace;
    }

    private async Task CheckDoorway()
    {
        var entrance = _station.RequireFixture("lighthouse_entrance");
        var outside = entrance.ToGlobal(new Vector3(0, SpawnClearance, 0.6f));
        var inside = _station.GetNode<Node3D>("LighthouseSite").ToGlobal(new Vector3(0, 0, 1.65f));
        var toDoor = inside - outside;
        await Respawn(outside, Mathf.Atan2(-toDoor.X, -toDoor.Z));
        Input.ActionPress(Forward);
        int budget = Ticks(toDoor.Length() / _player.WalkingSpeed + FloorSettleTime);
        for (int tick = 0; tick < budget && !_station.Shelter.Encloses(_camera.GlobalPosition); tick++)
            await ToSignal(this, SceneTree.SignalName.PhysicsFrame);
        Input.ActionRelease(Forward);
        Check(_station.Shelter.Encloses(_camera.GlobalPosition), "Forward input could not cross the porch threshold.");
    }

    private async Task CheckHop()
    {
        var porch = _station.RequireFixture("lighthouse_entrance");
        await Respawn(porch.GlobalPosition + Vector3.Up * SpawnClearance);
        var floorHeight = _player.GlobalPosition.Y;
        var highest = floorHeight;
        Input.ActionPress(Rise);
        await WaitSeconds(HopPressTime);
        Input.ActionRelease(Rise);
        for (int tick = 0; tick < Ticks(HopSampleTime); tick++)
        {
            await ToSignal(this, SceneTree.SignalName.PhysicsFrame);
            highest = Mathf.Max(highest, _player.GlobalPosition.Y);
        }
        var rise = highest - floorHeight;
        Check(rise > MinHopHeight && rise < MaxHopHeight, string.Format("Small hop rose {0:F2} m.", rise));
        Check(_player.IsOnFloor(), "Jump must return to the porch.");
    }

    private async Task CheckStairs()
    {
        Node3D quarters = _station.GetNode<Node3D>("LighthouseSite/Quarters");
        float radius = StationSmoke.StairWalkRadius;
        Node3D landing = quarters.GetNode<Node3D>("LanternControls");
        await Respawn(quarters.ToGlobal(new Vector3(radius, SpawnClearance, 0)));
        for (int tick = 0; tick < Ticks(WalkTimeout * 2.0f); tick++)
        {
            if (_player.GlobalPosition.Y >= landing.GlobalPosition.Y - ArrivalRadius)
            {
                Steer(Vector3.Zero);
                return;
            }
            var foot = quarters.ToLocal(_player.GlobalPosition);
            var angle = Mathf.Atan2(foot.Z, foot.X) + StationSmoke.StairLookahead;
            var next = new Vector3(Mathf.Cos(angle) * radius, foot.Y, Mathf.Sin(angle) * radius);
            Steer(quarters.ToGlobal(next) - _player.GlobalPosition);
            await ToSignal(this, SceneTree.SignalName.PhysicsFrame);
        }
        Steer(Vector3.Zero);
        Check(false, string.Format("Patrol player stalled on the spiral stairs at {0}.", _player.GlobalPosition));
    }

    private async Task CheckBridge()
    {
        var island = _station.GetNode<WindowStationIsland>("BasaltIsland");
        var route = island.Layout["route"].AsVector3Array();
        int index = island.Layout["bridge_index"].AsInt32();
        Vector3 nearEnd = island.ToGlobal(route[index]);
        Vector3 farEnd = island.ToGlobal(route[index + 1]);
        _station.SetWeather(WatchStation.SeaState.Squall);
        await Respawn(nearEnd + Vector3.Up * SpawnClearance);
        var storm = _game.GetNode<PatrolStorm>("Storm");
        float upwindPace = _player.WalkingSpeed * (1 - storm.HeadwindSpeedLoss) - storm.DownwindDrift;
        if (upwindPace <= 0) throw new InvalidOperationException("The configured gale must allow forward progress on foot.");
        float crossingSeconds = 2f + nearEnd.DistanceTo(farEnd) / upwindPace;
        await WalkTo(Horizontal(farEnd), crossingSeconds);
        Check(Mathf.Abs(_player.GlobalPosition.Y - farEnd.Y) < ArrivalRadius, "Player missed the far bridge landing.");
        await WalkTo(Horizontal(nearEnd), crossingSeconds);
        Check(Mathf.Abs(_player.GlobalPosition.Y - nearEnd.Y) < ArrivalRadius, "Return bridge crossing lost the deck.");
    }

    private async Task CheckShore()
    {
        _station.SetWeather(WatchStation.SeaState.DeadCalm);
        await WaitSeconds(SurfSettleTime);
        await Respawn(StrandStart + Vector3.Up * SpawnClearance);
        foreach (Vector2 target in SwimTransect)
        {
            await WalkTo(target);
        }
        Check(_player.CurrentMedium == SurveyWalker.Medium.Surface, "Walk into sea must become surface swimming.");
        var water = _station.GetNode<CoastalSubmersion>("Submersion");
        Input.ActionPress(Dive);
        await WaitSeconds(DiveHoldTime);
        Input.ActionRelease(Dive);
        Check(_player.CurrentMedium == SurveyWalker.Medium.Diving && water.IsSubmerged, "Dive input must submerge the lens.");
        Input.ActionPress(Rise);
        await WaitSeconds(AscentHoldTime);
        Input.ActionRelease(Rise);
        Check(_player.CurrentMedium == SurveyWalker.Medium.Surface && !water.IsSubmerged, "Rise input must bring the lens above water.");
        for (int index = SwimTransect.Length - 1; index >= 0; index--)
        {
            await WalkTo(SwimTransect[index]);
        }
        Check(_player.CurrentMedium == SurveyWalker.Medium.Land && _player.IsOnFloor(), "Could not swim back and walk ashore.");
    }

    private async Task WalkTo(Vector2 target, float timeBudget = WalkTimeout)
    {
        for (int tick = 0; tick < Ticks(timeBudget); tick++)
        {
            var offset = target - Horizontal(_player.GlobalPosition);
            if (offset.Length() < ArrivalRadius)
            {
                Steer(Vector3.Zero);
                return;
            }
            Steer(new Vector3(offset.X, 0, offset.Y));
            await ToSignal(this, SceneTree.SignalName.PhysicsFrame);
        }
        Steer(Vector3.Zero);
        Check(false, string.Format("Could not reach {0} from {1} through movement input.", target, _player.GlobalPosition));
    }

    private void Steer(Vector3 worldDirection)
    {
        var forward = -_camera.GlobalBasis.Z.Slide(Vector3.Up).Normalized();
        var right = forward.Cross(Vector3.Up);
        var direction = worldDirection.Slide(Vector3.Up).Normalized();
        SetStrength(Forward, direction.Dot(forward));
        SetStrength(Back, -direction.Dot(forward));
        SetStrength(Right, direction.Dot(right));
        SetStrength(Left, -direction.Dot(right));
    }

    private void SetStrength(StringName action, float strength)
    {
        if (strength > 0.0f)
        {
            Input.ActionPress(action, Mathf.Clamp(strength, 0.0f, 1.0f));
        }
        else
        {
            Input.ActionRelease(action);
        }
    }

    private async Task WaitSeconds(float seconds)
    {
        for (int tick = 0; tick < Ticks(seconds); tick++)
        {
            await ToSignal(this, SceneTree.SignalName.PhysicsFrame);
        }
    }

    private int Ticks(float seconds)
    {
        return Mathf.CeilToInt(seconds * Engine.PhysicsTicksPerSecond);
    }

    private Vector2 Horizontal(Vector3 value)
    {
        return new Vector2(value.X, value.Z);
    }

    private void Check(bool condition, string message)
    {
        if (!condition)
        {
            _failures += 1;
            GD.PushError(message);
        }
    }
}
