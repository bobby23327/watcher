using Godot;
using System;
using System.IO;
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
    private const ulong SummitLoadTimeoutMilliseconds = 15_000;
    private static readonly Vector3 StrandStart = new(-63.5f, 2.043f, 41.5f);
    private static readonly Vector2[] SwimTransect =
        [new(-63.5f, 41.5f), new(-63.5f, 49.5f), new(-63.5f, 52.5f), new(-63.5f, 55.5f), new(-63.5f, 61.5f)];
    private readonly string _savePath = $"user://player-patrol-{Guid.NewGuid():N}.json";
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
        try
        {
            await StartPatrol();
            if (OS.GetCmdlineUserArgs().Contains("--daylight-only"))
                await CheckDaylightPatrol();
            else
                await CheckFullPatrol();
            await FinishPatrol();
        }
        finally { File.Delete(ProjectSettings.GlobalizePath(_savePath)); }
    }

    private async Task CheckFullPatrol()
    {
        ListenForGroundSounds();
        CheckSpawn();
        var island = _station.GetNode<WindowStationIsland>("BasaltIsland");
        await WalkTo(Horizontal(island.ToGlobal(island.Layout["route"].AsVector3Array()[1])));
        await CheckPaces();
        await WaitForSummit(island);
        await CheckDoorway();
        await CheckHop();
        await CheckStairs();
        await CheckConsoleReturn();
        await CheckBridge();
        await CheckShore();
        PhysicsFrame -= RecordGroundSounds;
        CheckGroundSounds();
    }

    private async Task WaitForSummit(WindowStationIsland island)
    {
        var approach = island.ToGlobal(island.Layout["summit_route"].AsVector3Array()[^1]);
        ulong deadline = Time.GetTicksMsec() + SummitLoadTimeoutMilliseconds;
        while (!_station.CanApproach(approach))
        {
            if (Time.GetTicksMsec() >= deadline)
                throw new TimeoutException($"WATCH summit did not register its approach at {approach}.");
            await ToSignal(this, SignalName.PhysicsFrame);
        }
    }

    private async Task FinishPatrol()
    {
        foreach (var audio in _game.FindChildren("*", "AudioStreamPlayer", true, false).OfType<AudioStreamPlayer>()) audio.Stop();
        foreach (var audio in _game.FindChildren("*", "AudioStreamPlayer3D", true, false).OfType<AudioStreamPlayer3D>()) audio.Stop();
        _game.QueueFree();
        await ToSignal(_game, Node.SignalName.TreeExited);
        // Fixed-step physics can finish a patrol before the audio thread retires the final peal.
        await Task.Delay(TimeSpan.FromMilliseconds(160));
        GC.Collect();
        GC.WaitForPendingFinalizers();
        await ToSignal(this, SignalName.ProcessFrame);
        GD.Print(string.Format("Player patrol finished with {0} failure(s).", _failures));
        Quit(_failures > 0 ? 1 : 0);
    }

    private async Task CheckDaylightPatrol()
    {
        CheckSpawn();
        await CheckWalkingDuringStoryHold();
        CheckDaylightConsole();
    }

    private async Task StartPatrol()
    {
        string configuredScene = (string)ProjectSettings.GetSetting("application/run/main_scene");
        NodeAdded += IsolateVoyage;
        try
        {
            if (ChangeSceneToFile(configuredScene) != Error.Ok)
                throw new InvalidOperationException($"Cannot start {configuredScene}.");
            await ToSignal(this, SignalName.SceneChanged);
            if (CurrentScene.Get("patrol_scene").AsString() != GameScene)
                throw new InvalidOperationException($"The startup scene must load {GameScene}.");
            await ToSignal(this, SignalName.SceneChanged);
        }
        finally { NodeAdded -= IsolateVoyage; }
        _game = CurrentScene as Main ?? throw new InvalidOperationException("F5 must enter the patrol scene.");
        if (_game.SceneFilePath != GameScene)
            throw new InvalidOperationException($"Unexpected patrol scene {_game.SceneFilePath}.");
        _player = _game.GetNode<SurveyWalker>("Player");
        _camera = _player.GetNode<Camera3D>("Lens");
        _start = _game.GetNode<Marker3D>("PlayerStart");
        _station = _game.GetNode<WatchStation>("WatchStation");
    }

    private void IsolateVoyage(Node node)
    {
        if (node is StartupSetup setup) setup.GetParent().SetMeta(StartupSetup.BypassMetadata, true);
        if (node is not Main patrol) return;
        patrol.EnableEvacuationCampaign = false;
        patrol.VoyageSavePath = _savePath;
        patrol.SuspendOnFocusLoss = false;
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

    private async Task CheckConsoleReturn()
    {
        await WaitSeconds(FloorSettleTime);
        var player = _game.Player;
        var departure = player.GlobalPosition;
        float yaw = player.VoyageYaw;
        float pitch = player.VoyagePitch;
        Check(_game.DebugConsole == null && _game.DebugCamera == null, "Patrol eagerly loaded debug tools.");
        var weather = _station.Weather;
        SendKey(Key.V);
        SendKey(Key.Key2);
        Check(_game.DebugConsole == null && _station.Weather == weather, "Retired tour shortcuts changed the patrol.");
        SendKey(Key.Quoteleft);
        var console = _game.DebugConsole ?? throw new InvalidOperationException("The debug shortcut did not open the console.");
        Check(Root.GetCamera3D() == _camera && ControlIn<Control>(console, "ConsoleDock").IsVisibleInTree(),
            "Opening the console must keep the player camera.");
        console.ShowPanel(DebugCameraPanel.Id);
        ControlIn<Button>(console, "Flight").EmitSignal(BaseButton.SignalName.Pressed);
        await CheckFlightAtEnvironmentRates();
        var arrived = _player.GlobalPosition;
        SendKey(Key.Escape);
        Check(Root.GetCamera3D() == _camera && !ControlIn<Control>(console, "ConsoleDock").IsVisibleInTree(),
            "Escape must restore the player camera and hide the console.");
        Check(_game.Station == _station, "Leaving the console replaced the world.");
        Check(arrived.DistanceTo(departure) > ArrivalRadius && _player.GlobalPosition.IsEqualApprox(arrived),
            "Flight did not move the player or preserve the destination on exit.");
        player.PlaceVoyager(departure, yaw, pitch, Vector3.Zero);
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

    private void CheckDaylightConsole()
    {
        var clock = _station.Clock;
        SendKey(Key.Quoteleft);
        clock.PreviewDaylightAt(TimeOnly.MinValue);
        SendKey(Key.Escape);
        Check(Root.GetCamera3D() == _camera && clock.DaylightMode == DaylightMode.DeveloperPreview,
            "Returning to patrol cleared the daylight preview or failed to restore control.");
        SendKey(Key.Quoteleft);
        var console = _game.DebugConsole ?? throw new InvalidOperationException("Cannot reopen the debug console.");
        console.ShowPanel(DebugTimePanel.Id);
        var daylight = ControlIn<MenuButton>(console, "DaylightMenu");
        Check(daylight.Text.Contains("00:00", StringComparison.Ordinal), "Reopening the console lost its midnight preview.");
        using var hold = clock.BeginStoryTimeHold();
        SendKey(Key.Escape);
        Check(hold.IsActive && clock.DaylightMode == DaylightMode.StoryHold && Root.GetCamera3D() == _camera,
            "Closing the console must preserve story ownership and restore the player camera.");
    }

    private async Task CheckFlightAtEnvironmentRates()
    {
        var lens = _camera;
        Check(_game.Player.IsDebugFlying && Root.GetCamera3D() == lens, "Flight did not use the player lens.");
        try
        {
            Input.ActionPress(Forward);
            float paused = await SampleFlight(lens, 0);
            float fast = await SampleFlight(lens, IslandClock.MaxRate);
            Check(paused > 0 && Mathf.Abs(paused - fast) < 0.01f,
                "Environment playback rate changed the debug camera's speed.");
        }
        finally
        {
            Input.ActionRelease(Forward);
            _station.Clock.SetRateMultiplier(IslandClock.StandardRate);
        }
    }

    private async Task<float> SampleFlight(Camera3D lens, double rate)
    {
        Check(_station.Clock.SetRateMultiplier(rate) == Error.Ok, $"Invalid test playback rate {rate}.");
        var start = lens.GlobalPosition;
        await WaitSeconds(PaceSampleTime);
        return start.DistanceTo(lens.GlobalPosition);
    }

    private static T ControlIn<T>(Node parent, string name) where T : Control =>
        parent.FindChild(name, recursive: true, owned: false) as T
        ?? throw new InvalidOperationException($"Missing {typeof(T).Name} {name} under {parent.Name}.");

    private void SendKey(Key key)
    {
        using var input = new InputEventKey { PhysicalKeycode = key, Keycode = key, Pressed = true };
        Root.PushInput(input);
        input.Pressed = false;
        Root.PushInput(input);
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
