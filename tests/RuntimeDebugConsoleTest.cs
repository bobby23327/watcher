using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;

public partial class RuntimeDebugConsoleTest : AsyncSceneTest
{
    private const string Interact = "patrol_interact";
    private const string ManualSaveTime = "13:37";
    private const string ExitSaveTime = "06:42";
    private const string NativeWarning = "Runtime debug console logger test warning";
    private const string MatchingAction = NativeWarning + " test action";
    private const string WarningAfterExit = "Runtime debug console logger test after patrol exit";
    private const float MaximumFootDrift = 0.12f;
    private const double SavedMinuteTolerance = 0.1;
    private const int SettleTicks = 24;
    private const int SampleTicks = 8;
    private const int RestoreTimeoutMs = 20000;
    private const int FlightTravelTicks = 360;
    private const string CaveLocationId = "watch_station:tidal_passage";
    private const string CaveLocationLabel = "潮汐通道入口";
    private const string GeneratedTerrain = "res://world/island/window_station/window_island.tscn";
    private const string GeneratedTerrainMesh = "res://prototypes/twin_review/erosion/window.glb";
    private static readonly Vector3 GeneratedSector = new(2048f, 0f, -1536f);
    private static readonly Vector3 FlightDeparture = new(0f, 80f, 1020f);
    private static readonly Vector2 RebaseChartPoint = new(21f, 1150f);
    private readonly string _savePath = $"user://runtime-debug-test-{Guid.NewGuid():N}.json";
    private readonly string _settingsPath = $"user://runtime-debug-settings-{Guid.NewGuid():N}.cfg";
    private readonly string _shortcutsPath = $"user://runtime-debug-camera-{Guid.NewGuid():N}.cfg";
    private Main _game;
    private PackedScene _patrolScene;
    private DebugCameraPose _savedShortcutPose;
    private Transform3D _deferredCaveView;
    private PatrolPlayer Player => _game.Player;
    private Node3D Keeper => Player.GetNode<Node3D>("Keeper");
    private CollisionShape3D PlayerShape => Player.GetNode<CollisionShape3D>("Shape");
    private IslandClock Clock => _game.Station.Clock;
    private VoyageRuntime Voyage => _game.Voyage;
    private RuntimeDebugConsole Console => _game.DebugConsole
        ?? throw new InvalidOperationException("The runtime debug console was not created.");
    private RuntimePerformanceOverlay PerformanceOverlay =>
        _game.GetNodeOrNull<RuntimePerformanceOverlay>(nameof(RuntimePerformanceOverlay));

    protected override async Task RunTest()
    {
        var arguments = OS.GetCmdlineUserArgs();
        bool flightOnly = arguments is ["--flight-speed-only"];
        bool fullSuite = !flightOnly && arguments is not ["--modal-priority-only"];
        try
        {
            if (fullSuite)
            {
                CheckInstalledManifestLifetime();
                _deferredCaveView = ReadDeferredCaveLocation();
            }
            _patrolScene = GD.Load<PackedScene>(PlayerPatrol.GameScene)
                ?? throw new InvalidOperationException($"Cannot load {PlayerPatrol.GameScene}.");
            OpenPatrol();
            if (flightOnly) await CheckFlightSpeed();
            else
            {
                await CheckPerformanceOverlay();
                await CheckModalPriority();
                GD.Print("Recovery and settings prompts kept priority over runtime debug controls.");
                if (fullSuite) await CheckPatrolTools();
            }
            Quit();
        }
        finally { Cleanup(); }
    }

    private async Task CheckPatrolTools()
    {
        await CheckWalkingInput();
        CheckRenderShortcuts();
        await CheckDiagnosticsLifecycle();
        await CheckFlightAndFocus();
        await CheckFlightSpeed();
        await CheckCameraShortcuts();
        await CheckFlightStreaming();
        await CheckProceduralTerrainTeleport();
        await CheckIslandTeleport();
        await CheckLocationMarker();
        await CheckHelmInput();
        await CheckCameraRebase();
        await CheckManualSaveAndReload();
        CheckExitSave();
        GD.Print("Runtime debug console passed input, camera, environment, logs, and voyage persistence.");
    }

    private static void CheckInstalledManifestLifetime()
    {
        var manifest = ObserveInstalledManifest();
        GC.Collect();
        Require(manifest.TryGetTarget(out _), "The installed voyage chart definition did not survive between patrols.");
    }

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static WeakReference<VoyageChartDefinition> ObserveInstalledManifest()
    {
        _ = VoyageChart.Load();
        var definition = ResourceLoader.Load<VoyageChartDefinition>(VoyageChart.ManifestPath)
            ?? throw new InvalidDataException("The installed voyage chart definition could not be inspected.");
        return new(definition);
    }

    private static Transform3D ReadDeferredCaveLocation()
    {
        string path = $"user://terrain-locations-{Guid.NewGuid():N}.tscn";
        string file = ProjectSettings.GlobalizePath(path);
        try
        {
            File.WriteAllText(file, $$"""
                [gd_scene format=3]

                [node name="Sector" type="Node3D"]
                position = Vector3(999, 0, 0)

                [node name="Terrain" parent="." instance_placeholder="{{GeneratedTerrain}}"]
                position = Vector3(12, 5, -8)
                rotation = Vector3(0, 1.57079633, 0)
                """);
            var locations = new DebugSceneLocationIndex().Read([new(path, DebugSceneFrame.Chart, GeneratedSector)]);
            var cave = locations.Single(location => location.Id == CaveLocationId);
            Require(cave.Title == CaveLocationLabel && !ResourceLoader.HasCached(GeneratedTerrainMesh),
                "Reading the deferred layout loaded its geology or lost the location label.");
            return cave.View;
        }
        finally { File.Delete(file); }
    }

    private void OpenPatrol()
    {
        _game = _patrolScene.Instantiate<Main>();
        _game.VoyageSavePath = _savePath;
        _game.DebugCameraShortcutsPath = _shortcutsPath;
        _game.GetNode<SettingsPanel>("SettingsPanel").ConfigPath = ProjectSettings.GlobalizePath(_settingsPath);
        Root.AddChild(_game);
        Require(_game.DebugConsole == null && _game.DebugCamera == null && _game.DebugLog != null,
            "Debug patrol must register its logger while lazily creating the console and camera.");
        Require(Root.GetCamera3D() == Player.Lens, "Opening the patrol did not activate the player camera.");
    }

    private async Task CheckModalPriority()
    {
        Press(Key.Escape);
        var focus = Root.GuiGetFocusOwner();
        Press(Key.F2);
        Require(MenuVisible() && PerformanceOverlay.Visible && Root.GuiGetFocusOwner() == focus,
            "F2 did not show the performance overlay without changing pause menu focus.");
        await CheckLiveWeatherOverlayUpdates(PerformanceOverlay);
        Press(Key.F2);
        await CheckRecoveryModal();
        await CheckSettingsModal();
        Click(_game.GetNode<Button>("%Tools"));
        Require(DockVisible() && Root.GetCamera3D() == Player.Lens && _game.DebugCamera == null,
            "Opening the console from the menu must keep the player view and allocate the camera lazily.");
        await CheckWeatherPopup();
        await CheckWeatherSearch();
        CheckShoreSearch();
        Press(Key.Escape);
        Require(MenuVisible() && !DockVisible() && Root.GetCamera3D() == Player.Lens,
            "Closing the console did not restore the menu and player camera.");
        CheckMouseMode(Input.MouseModeEnum.Visible);
        Press(Key.Escape);
    }

    private async Task CheckRecoveryModal()
    {
        var button = _game.GetNode<Button>("%RecoverVoyage");
        Click(button);
        var recovery = LiquidPromptTestInput.Find(_game);
        await LiquidPromptTestInput.WaitForReveal(recovery, LiquidPromptKind.ReturnToBerth);
        Press(Key.F2);
        Press(Key.Quoteleft);
        Press(Key.F6);
        Require(recovery.Kind == LiquidPromptKind.ReturnToBerth && _game.DebugConsole == null && !PerformanceOverlay.Visible,
            "Debug tools appeared over the recovery confirmation.");
        Press(Key.Escape);
        Require(recovery.Kind == null && MenuVisible() && button.HasFocus() && !_game.Voyage.IsPlacing,
            "Escape did not cancel recovery and restore the pause menu's original control.");
    }

    private async Task CheckSettingsModal()
    {
        Click(_game.GetNode<Button>("%Settings"));
        var settings = _game.GetNode<SettingsPanel>("SettingsPanel");
        Press(Key.F2);
        Press(Key.Quoteleft);
        Press(Key.F6);
        Require(settings.Visible && _game.DebugConsole == null && !PerformanceOverlay.Visible,
            "Debug tools appeared over settings.");
        Press(Key.Escape);
        await ToSignal(this, SignalName.ProcessFrame);
        var prompt = LiquidPromptTestInput.Find(_game);
        Require(MenuVisible() && !settings.Visible,
            $"Escape did not close settings into the menu. Active prompt: {prompt.Kind}.");
    }

    private async Task CheckWeatherPopup()
    {
        Console.ShowPanel(DebugWeatherPanel.Id);
        var programs = ControlIn<MenuButton>("WeatherPrograms");
        programs.ShowPopup();
        Require(programs.GetPopup().Visible, "Weather program popup did not open.");
        Press(Key.Escape);
        await ToSignal(this, SignalName.ProcessFrame);
        Require(!programs.GetPopup().Visible && DockVisible(), "Escape should dismiss the popup and keep the console open.");
        CheckCloudWallControl();
    }

    private void CheckCloudWallControl()
    {
        var weather = _game.Station.Ocean;
        var original = weather.ControlMode;
        var toggle = ControlIn<Button>("CloudWallToggle");
        var distance = ControlIn<SpinBox>("CloudWallDistance");
        Require(Math.Abs(distance.Value - Weather.DefaultCloudWallDistanceMeters / 1000d) < 0.001,
            "The debug panel and the story event must use the same default approach distance.");
        distance.Value = 0.35;
        Click(toggle);
        Require(weather.CloudWallActive && !distance.Editable && weather.ControlMode == original,
            "Starting the front must lock its range and preserve the background programme.");
        Require(ControlIn<Label>("CloudWallStatus").Text.Contains("云带形成中"),
            "A newly started front must announce its formation before full visibility.");
        Click(toggle);
        Require(!weather.CloudWallActive && distance.Editable && weather.ControlMode == original,
            "Clearing the test front must return the controls to their inactive state.");
    }

    private async Task CheckWalkingInput()
    {
        await Ticks(SettleTicks);
        var start = Player.GlobalPosition;
        double playback = Clock.PlaybackSeconds;
        var console = Console;
        Press(Key.Quoteleft);
        Require(Console == console && DockVisible() && Player.IsPhysicsProcessing(),
            "Reopening the console should reuse the panel and leave player physics active.");
        CheckMouseMode(Input.MouseModeEnum.Visible);
        Input.ActionPress(PlayerPatrol.Forward);
        Input.ActionPress(PlayerPatrol.Rise);
        try { await Ticks(SettleTicks); }
        finally
        {
            Input.ActionRelease(PlayerPatrol.Forward);
            Input.ActionRelease(PlayerPatrol.Rise);
        }
        Require(Player.GlobalPosition.DistanceTo(start) < MaximumFootDrift && Clock.PlaybackSeconds > playback,
            "Console input moved the player or paused the environment.");
        Press(Key.Quoteleft);
        Require(!DockVisible() && !MenuVisible() && Root.GetCamera3D() == Player.Lens,
            "Toggling the console from patrol did not return to patrol.");
        CheckMouseMode(Input.MouseModeEnum.Captured);
    }

    private void CheckRenderShortcuts()
    {
        bool paint = _game.Paint.PaintEnabled;
        bool grayscale = _game.ValueStudy;
        Press(Key.F4);
        Require(!DockVisible() && _game.Paint.PaintEnabled != paint,
            "F4 did not toggle oil paint in patrol.");
        Press(Key.F3);
        Require(DockVisible() && Console.FindChildren("*", "PanelContainer", true, false)
            .OfType<OilPaintPanel>().Any(panel => panel.IsVisibleInTree()) && Root.GetCamera3D() == Player.Lens,
            "F3 did not open the oil paint controls over the player lens.");
        var valueStudy = ControlIn<CheckButton>("ValueStudy");
        valueStudy.ButtonPressed = !grayscale;
        Require(_game.ValueStudy != grayscale, "The grayscale toggle did not update the current compositor.");
        valueStudy.ButtonPressed = grayscale;
        Press(Key.F4);
        Press(Key.Escape);
        Require(_game.Paint.PaintEnabled == paint && _game.ValueStudy == grayscale && !DockVisible(),
            "Rendering shortcuts did not toggle back before returning to patrol.");
    }

    private async Task CheckPerformanceOverlay()
    {
        Require(PerformanceOverlay == null, "Patrol eagerly created the performance overlay.");
        bool grayscale = _game.ValueStudy;
        Press(Key.F2);
        var overlay = PerformanceOverlay ?? throw new InvalidOperationException("F2 did not create the performance overlay.");
        Require(overlay.Visible && overlay.IsProcessing() && _game.DebugConsole == null &&
            _game.ValueStudy == grayscale && Root.GetCamera3D() == Player.Lens,
            "F2 changed the current view or did not show the performance overlay.");
        CheckMouseMode(Input.MouseModeEnum.Captured);
        Press(Key.F2, echo: true);
        Require(overlay.Visible, "A repeated F2 press toggled the performance overlay.");
        await CheckPerformanceReadout(overlay);
        Press(Key.F2);
        Require(!overlay.Visible && !overlay.IsProcessing(), "Closing the overlay did not stop its sampling.");
    }

    private async Task CheckPerformanceReadout(RuntimePerformanceOverlay overlay)
    {
        var readout = overlay.FindChild("Readout", owned: false) as Label
            ?? throw new InvalidOperationException("The performance overlay has no readout.");
        Require(readout.Text.Contains("FPS") && readout.Text.Contains("内存") && readout.Text.Contains("节点") &&
            readout.Text.Contains("渲染图元") && readout.Text.Contains("绘制调用"), "Performance counters are missing.");
        string initial = readout.Text;
        ulong deadline = Time.GetTicksMsec() + RestoreTimeoutMs;
        while (readout.Text.Contains('…') && Time.GetTicksMsec() < deadline)
            await ToSignal(this, SignalName.ProcessFrame);
        Require(readout.Text != initial && !readout.Text.Contains('…'), "The frame interval readout did not refresh.");
        CheckPerformanceWeatherReadout(overlay);
    }

    private void CheckPerformanceWeatherReadout(RuntimePerformanceOverlay overlay)
    {
        var weatherReadout = overlay.FindChild("WeatherReadout", owned: false) as Label
            ?? throw new InvalidOperationException("The performance overlay has no weather readout.");
        Require(weatherReadout.Text.Contains("雨量") && weatherReadout.Text.Contains("mm/h") &&
            weatherReadout.Text.Contains("风速") && weatherReadout.Text.Contains("m/s") &&
            weatherReadout.Text.Contains("来风") && weatherReadout.Text.Contains("吹向") &&
            weatherReadout.Text.Contains("阵风") && weatherReadout.Text.Contains("岛时") &&
            weatherReadout.Text.Contains("天气"), "Weather readouts are missing from the performance overlay.");
    }

    private async Task CheckLiveWeatherOverlayUpdates(RuntimePerformanceOverlay overlay)
    {
        var weatherReadout = overlay.FindChild("WeatherReadout", owned: false) as Label
            ?? throw new InvalidOperationException("The performance overlay has no weather readout.");
        var weather = _game.Station.Ocean;
        var resume = weather.CaptureFormalResume();
        try { await AssertLiveWeatherOverlayTransitions(weather, weatherReadout); }
        finally
        {
            weather.ClearCloudWall();
            weather.RestoreFormalResume(resume);
        }
    }

    private async Task AssertLiveWeatherOverlayTransitions(Weather weather, Label weatherReadout)
    {
        weather.SetWindOverride(90f, 18.5f);
        weather.SetRainOverride(42.5f);
        weather.StartCloudWall(3500f);
        await WaitForReadout(weatherReadout, "42.5 mm/h", "The F2 overlay did not refresh overridden rain and wind.");
        Require(weatherReadout.Text.Contains("雨量 42.5 mm/h") &&
            weatherReadout.Text.Contains("风速 18.5 m/s (8级)") &&
            weatherReadout.Text.Contains("来风 90.0° 东") &&
            weatherReadout.Text.Contains("吹向 270.0° 西") &&
            weatherReadout.Text.Contains("手动") &&
            weatherReadout.Text.Contains("云墙"),
            $"Unexpected F2 weather readout:\n{weatherReadout.Text}");
        weather.ClearCloudWall();
        weather.SetWindOverride(359.96f, 0f);
        await WaitForReadout(weatherReadout, "来风 0.0° 北", "The F2 overlay did not wrap wind angle near 360 degrees.");
        Require(weatherReadout.Text.Contains("风速 0.0 m/s (0级)") &&
            weatherReadout.Text.Contains("吹向 180.0° 南") &&
            !weatherReadout.Text.Contains("云墙"),
            $"Unexpected wrapped F2 weather readout:\n{weatherReadout.Text}");
    }

    private async Task WaitForReadout(Label label, string expected, string failure)
    {
        ulong deadline = Time.GetTicksMsec() + RestoreTimeoutMs;
        while (!label.Text.Contains(expected) && Time.GetTicksMsec() < deadline)
            await ToSignal(this, SignalName.ProcessFrame);
        Require(label.Text.Contains(expected), $"{failure}\nActual:\n{label.Text}");
    }

    private async Task CheckWeatherSearch()
    {
        Press(Key.K, ctrl: true);
        var search = ControlIn<LineEdit>("Search");
        var bearing = ControlIn<SpinBox>("WindFrom");
        Require(search.HasFocus() && !bearing.IsVisibleInTree(), "Ctrl+K or the initial bearing foldout state is wrong.");
        SearchFor("bearing");
        search.EmitSignal(LineEdit.SignalName.TextSubmitted, search.Text);
        await ToSignal(this, SignalName.ProcessFrame);
        Require(bearing.IsVisibleInTree() && bearing.GetLineEdit().HasFocus(), "Search did not reveal and focus wind bearing.");
        SearchFor("rain");
        Press(Key.Escape);
        Require(DockVisible() && search.Text.Length == 0, "Escape closed the console instead of clearing search.");
    }

    private void CheckShoreSearch()
    {
        Require(Console.FindChild("ShorePage", true, false) == null, "An unvisited panel was eagerly built.");
        var search = SearchFor("envelope");
        search.EmitSignal(LineEdit.SignalName.TextSubmitted, search.Text);
        Require(ControlIn<Label>("ShoreWaveEnvelope").IsVisibleInTree() && Root.GetCamera3D() == Player.Lens,
            "Search did not open the registered read-only shore panel over the player view.");
        Console.ShowPanel(DebugWeatherPanel.Id);
    }

    private async Task CheckDiagnosticsLifecycle()
    {
        Press(Key.Quoteleft);
        Click(ControlIn<Button>("DiagnosticsTab"));
        var diagnostics = ControlIn<DebugDiagnosticsPanel>("RuntimeDiagnostics");
        await Ticks(SampleTicks);
        Console._Process(StationConsoleFixture.RefreshSeconds);
        Require(diagnostics.IsProcessing() && diagnostics.FrameSampleCount > 0 &&
            ControlIn<Label>("FrameTail").Text.Contains("P95"), "The diagnostics page did not sample frame intervals.");
        Click(ControlIn<Button>("CameraTab"));
        Require(!diagnostics.IsProcessing() && diagnostics.FrameSampleCount == 0, "A hidden diagnostics page kept sampling.");
        Click(ControlIn<Button>("DiagnosticsTab"));
        await Ticks(SampleTicks);
        Press(Key.Escape);
        Require(!Console.IsProcessing() && !diagnostics.IsProcessing() && diagnostics.FrameSampleCount == 0,
            "The closed console or diagnostics sampler was still processing.");
    }

    private async Task CheckFlightAndFocus()
    {
        CheckFlightToggle();
        Press(Key.Quoteleft);
        SearchAndSelectBookmark();
        var lens = _game.DebugCamera ?? throw new InvalidOperationException("Selecting a viewpoint did not create a lens.");
        Require(Root.GetCamera3D() == lens && DockVisible(), "Selecting a viewpoint did not keep the console visible.");
        Click(ControlIn<Button>("CloseConsole"));
        Require(!DockVisible() && Root.GetCamera3D() == lens, "Closing the dock lost the preset view.");
        Press(Key.Escape);
        Require(Root.GetCamera3D() == Player.Lens, "Escape with the dock hidden did not return from the preset.");
        Press(Key.Quoteleft);
        Click(ControlIn<Button>("Flight"));
        Require(!DockVisible() && ControlIn<Label>("FlightHint").IsVisibleInTree(), "Flight did not collapse the console.");
        CheckMouseMode(Input.MouseModeEnum.Captured);
        Input.ActionPress(PlayerPatrol.Forward);
        try
        {
            await CheckFlightContinuesAfterConsole(Player.Lens);
            await CheckFlightStopsOnFocusLoss(Player.Lens);
        }
        finally { Input.ActionRelease(PlayerPatrol.Forward); }
        Press(Key.Escape);
        Require(!DockVisible() && Player.IsDebugFlying && Root.GetCamera3D() == Player.Lens,
            "Escape dismissed flight together with the dock.");
        var destination = Player.GlobalPosition;
        Press(Key.Escape);
        Require(!Player.IsDebugFlying && Keeper.Visible && Player.GlobalPosition.IsEqualApprox(destination),
            "Exiting flight did not restore the keeper at the flight destination.");
        await Ticks(1);
        Require(!PlayerShape.Disabled, "Exiting flight did not restore the player collision shape.");
    }

    private void CheckFlightToggle()
    {
        var playerPose = Player.Lens.GetCameraTransform();
        Press(Key.F6, ctrl: true);
        Require(Root.GetCamera3D() == Player.Lens && !DockVisible(), "Unassigned Ctrl+F6 toggled free flight.");
        Press(Key.F6);
        Require(Player.IsDebugFlying && Root.GetCamera3D() == Player.Lens && _game.DebugCamera == null &&
            Player.Lens.GlobalTransform.IsEqualApprox(playerPose) && !DockVisible() && !Keeper.Visible && !Player.BearsWeight,
            "F6 did not switch the player to flight and hide the keeper.");
        Press(Key.F6);
        Require(!Player.IsDebugFlying && Root.GetCamera3D() == Player.Lens, "F6 did not end player flight.");
        Press(Key.F6);
        Press(Key.Quoteleft);
        Press(Key.F6);
        Require(DockVisible() && Root.GetCamera3D() == Player.Lens, "F6 did not return to the player with the dock open.");
        Press(Key.Quoteleft);
    }

    private void SearchAndSelectBookmark()
    {
        const string query = "Headland";
        SearchFor(query);
        var results = ControlIn<VBoxContainer>("SearchResults");
        var result = results.GetChildren().OfType<Button>().SingleOrDefault()
            ?? throw new InvalidOperationException($"No matching bookmark for {query}.");
        Click(result);
        Click(ControlIn<Button>("ViewpointHeadland"));
    }

    private async Task CheckFlightContinuesAfterConsole(Camera3D lens)
    {
        var start = lens.GlobalPosition;
        var playerStart = Player.GlobalPosition;
        await Ticks(SampleTicks);
        var displacement = Player.GlobalPosition - playerStart;
        Require(!displacement.IsZeroApprox() && (lens.GlobalPosition - start).IsEqualApprox(displacement) && PlayerShape.Disabled,
            "Flight did not move the player and lens together with collision disabled.");
        Press(Key.Quoteleft);
        Console.ShowPanel(DebugWeatherPanel.Id);
        var paused = lens.GlobalTransform;
        CheckMouseMode(Input.MouseModeEnum.Visible);
        await Ticks(SampleTicks);
        Require(DockVisible() && Root.GetCamera3D() == lens && lens.GlobalTransform.IsEqualApprox(paused),
            "The console lost the flight camera or let it move while editing.");
        Click(ControlIn<Button>("CloseConsole"));
        Require(!DockVisible() && Root.GetCamera3D() == lens && lens.GlobalTransform.IsEqualApprox(paused),
            "Closing the dock did not preserve the flight pose.");
        CheckMouseMode(Input.MouseModeEnum.Captured);
        await Ticks(SampleTicks);
        Require(!lens.GlobalPosition.IsEqualApprox(paused.Origin), "Closing the dock did not resume movement.");
    }

    private async Task CheckFlightStopsOnFocusLoss(Camera3D lens)
    {
        Root.EmitSignal(Window.SignalName.FocusExited);
        var stopped = lens.GlobalPosition;
        Require(DockVisible() && !ControlIn<Label>("FlightHint").IsVisibleInTree(), "Focus loss did not reopen the console.");
        Root.EmitSignal(Window.SignalName.FocusEntered);
        await Ticks(SampleTicks);
        Require(lens.GlobalPosition.IsEqualApprox(stopped) && Root.GetCamera3D() == lens,
            "Regaining focus resumed flight before the user clicked Fly again.");
        CheckMouseMode(Input.MouseModeEnum.Visible);
    }

    private async Task CheckFlightSpeed()
    {
        const float defaultSpeed = 9f;
        const float fasterSpeed = 11.25f;
        Press(Key.F6);
        var pose = Player.Lens.GlobalTransform;
        Input.ActionPress(PlayerPatrol.Forward);
        try
        {
            await RequireFlightSpeed(defaultSpeed);
            ScrollFlight(MouseButton.WheelUp);
            await RequireFlightSpeed(fasterSpeed);
            Press(Key.Quoteleft);
            ScrollFlight(MouseButton.WheelDown);
            Press(Key.Escape);
            await RequireFlightSpeed(fasterSpeed);
            ScrollFlight(MouseButton.WheelDown);
            await RequireFlightSpeed(defaultSpeed);
            await CheckFlightSpeedLimits();
            Press(Key.F6);
            Press(Key.F6);
            await RequireFlightSpeed(defaultSpeed);
        }
        finally { Input.ActionRelease(PlayerPatrol.Forward); }
        Player.RelocateDebugFlight(pose);
        Press(Key.F6);
        GD.Print("The flight wheel passed speed, bounds, boost, pause, and re-entry checks.");
    }

    private async Task CheckFlightSpeedLimits()
    {
        const int scrollToLimit = 40;
        const int scrollPastFormerLimit = 16;
        const float maximum = 2000f;
        const float boostFactor = 3.5f;
        const string boost = "survey_fast";
        ScrollFlight(MouseButton.WheelDown, scrollToLimit);
        await RequireFlightSpeed(1f);
        Input.ActionPress(boost);
        try
        {
            await RequireFlightSpeed(boostFactor);
            ScrollFlight(MouseButton.WheelUp, scrollPastFormerLimit);
            await RequireFlightSpeed(Mathf.Pow(1.25f, scrollPastFormerLimit) * boostFactor);
            ScrollFlight(MouseButton.WheelUp, scrollToLimit);
            await RequireFlightSpeed(maximum);
        }
        finally { Input.ActionRelease(boost); }
        await RequireFlightSpeed(maximum);
    }

    private void ScrollFlight(MouseButton button, int count = 1)
    {
        using var wheel = new InputEventMouseButton { ButtonIndex = button };
        for (int step = 0; step < count; step++)
        {
            wheel.Pressed = true;
            Root.PushInput(wheel);
            wheel.Pressed = false;
            Root.PushInput(wheel);
        }
    }

    private async Task RequireFlightSpeed(float expected)
    {
        await Ticks(SampleTicks);
        float actual = Player.Velocity.Length();
        Require(Mathf.IsEqualApprox(actual, expected), $"Expected flight at {expected} m/s, measured {actual} m/s.");
    }

    private async Task CheckCameraShortcuts()
    {
        Press(Key.Quoteleft);
        SearchAndSelectBookmark();
        var headland = _game.DebugCamera.GlobalTransform;
        Console.ShowPanel(DebugCameraShortcutsPanel.Id);
        var table = ControlIn<GridContainer>("CameraShortcutTable");
        Require(table.Columns == 4 && table.GetChildren().OfType<MenuButton>().Count() == 36, "Camera shortcut table is incomplete.");
        AssignShortcut("ShiftF2", "守望者门廊");
        var grayscale = _game.ValueStudy;
        Press(Key.F2, shift: true);
        Require(_game.DebugCamera.ViewTitle == "守望者门廊" && _game.ValueStudy == grayscale && DockVisible(),
            "A bound shortcut did not select the preset over the dock or conflicted with grayscale.");
        AssignShortcut("ShiftF2", "清空槽位");
        AssignShortcut("CtrlShiftF12", "双岛全景");
        Press(Key.Quoteleft);
        Press(Key.F12, ctrl: true, shift: true);
        Require(!DockVisible() && _game.DebugCamera.ViewTitle == "双岛全景", "Ctrl+Shift+F12 did not recall its preset.");
        Require(_game.DebugCamera.GlobalTransform.IsEqualApprox(headland), "Recalling the preset did not restore its framing.");
        await CaptureFlightShortcut();
        Press(Key.F6, ctrl: true);
        CheckSavedShortcutPose();
        Press(Key.F2, shift: true);
        Require(_game.DebugCamera.ViewTitle == "Ctrl+F6 自定义视角" && _game.ValueStudy == grayscale,
            "A cleared shortcut still selected its preset or toggled grayscale.");
        Press(Key.Escape);
    }

    private async Task CaptureFlightShortcut()
    {
        var source = _game.DebugCamera.GetCameraTransform();
        Press(Key.F6);
        Require(Player.IsDebugFlying && Player.Lens.GlobalTransform.IsEqualApprox(source) &&
            Player.EyePosition().IsEqualApprox(source.Origin), "Flight from a preset did not bring the player to its viewpoint.");
        Input.ActionPress(PlayerPatrol.Forward);
        try { await Ticks(SampleTicks); }
        finally { Input.ActionRelease(PlayerPatrol.Forward); }
        Press(Key.Quoteleft);
        _savedShortcutPose = DebugCameraPose.Capture(Player.Lens, _game.Station);
        AssignShortcut("CtrlF6", "记录当前视角");
        Press(Key.Quoteleft);
        Press(Key.F6);
    }

    private void AssignShortcut(string cell, string option)
    {
        var popup = ControlIn<MenuButton>("Shortcut" + cell).GetPopup();
        int index = Enumerable.Range(0, popup.ItemCount).Single(i => popup.GetItemText(i) == option);
        popup.EmitSignal(PopupMenu.SignalName.IdPressed, popup.GetItemId(index));
    }

    private void CheckSavedShortcutPose()
    {
        var lens = _game.DebugCamera;
        var pose = DebugCameraPose.Capture(lens, _game.Station);
        Require(Root.GetCamera3D() == lens && !Player.IsDebugFlying && pose.StationTransform.IsEqualApprox(_savedShortcutPose.StationTransform) &&
            Mathf.IsEqualApprox(pose.Fov, _savedShortcutPose.Fov), "Ctrl+F6 did not restore the stored pose as a fixed view.");
    }

    private async Task CheckFlightStreaming()
    {
        var coast = Voyage.Chart.Coasts.Single(item => item.Id == "kittiwake");
        var sectors = Voyage.GetNode<VoyageStreaming>("Sectors");
        Require(!sectors.RequiredReady(coast.Center), "The remote coast was already installed before the flight.");
        var origin = Voyage.Origin;
        var local = FlightDeparture - new Vector3(origin.X, 0f, origin.Y);
        Player.PlaceVoyager(local, Mathf.Pi, 0f, Vector3.Zero);
        Press(Key.F6);
        Input.ActionPress(PlayerPatrol.Forward);
        Input.ActionPress("survey_fast");
        try { await Ticks(FlightTravelTicks); }
        finally
        {
            Input.ActionRelease(PlayerPatrol.Forward);
            Input.ActionRelease("survey_fast");
        }
        Require(Voyage.Origin != origin && Voyage.GlobalPlayerPosition.Z > FlightDeparture.Z + 170f &&
            Player.Lens.GlobalPosition.IsEqualApprox(Player.EyePosition()),
            "Flying across the origin threshold did not move both the player and lens in chart space.");
        await WaitForCoast(sectors, coast);
        Press(Key.F6);
    }

    private async Task CheckIslandTeleport()
    {
        var sectors = Voyage.GetNode<VoyageStreaming>("Sectors");
        var legacy = Voyage.Chart.Coasts.Single(island => island.Id == "legacy_watch");
        var home = Voyage.Chart.Coasts.Single(island => island.Id == Voyage.Chart.HomeBerth.Id);
        const float anchorSwingTolerance = 0.1f;
        var anchor = Voyage.Origin + Voyage.Boat.AnchorXZ;
        Require(!sectors.RequiredReady(legacy.Center), "The second remote coast was already installed before teleporting.");
        await CheckUnloadedLocation(sectors, legacy);
        TeleportTo(legacy);
        var mooredAnchor = Voyage.Origin + Voyage.Boat.AnchorXZ;
        var moored = Voyage.ChartPosition(Voyage.Boat.GlobalPosition);
        var mooredPoint = new Vector2((float)moored.X, (float)moored.Z);
        Require(Voyage.Boat.Mooring == BoatMooring.Anchored && mooredAnchor.IsEqualApprox(anchor) &&
            mooredPoint.DistanceTo(mooredAnchor) <= Voyage.Boat.AnchorLength + anchorSwingTolerance,
            "Island teleport moved the moored boat on the chart.");
        TeleportTo(home);
        await Ticks(SampleTicks);
        Require(Voyage.Origin == Vector2.Zero, "Returning to the home island did not rebase the voyage.");
        await WaitForLocation(() => _game.FindChild("LegacyLighthouseTeleport", true, false) == null,
            "The remote facility was not unloaded after returning to the home island.");
        OpenLocationTags();
        Require(LocationTag("旧双岛灯塔").IsVisibleInTree(), "Unloading the facility removed its authored teleport tag.");
        Press(Key.F6);
        Press(Key.Quoteleft);
    }

    private async Task CheckProceduralTerrainTeleport()
    {
        OpenLocationTags();
        await WaitForLocation(() => LocationTags.Any(tag => tag.Text == CaveLocationLabel),
            "The generated route location was not listed.");
        var terrain = (WindowStationIsland)_game.Station.Coast.Island;
        var cave = terrain.Layout["cave_route"].AsVector3Array();
        var facing = (cave[1] - cave[0]).Slide(Vector3.Up);
        var routeView = new Transform3D(Basis.LookingAt(facing), cave[0] + Vector3.Up * SurveyWalker.EyeHeight);
        var sector = new Transform3D(new Basis(Vector3.Up, Mathf.Pi / 2), GeneratedSector + new Vector3(12f, 5f, -8f));
        var deferred = sector * routeView;
        Require(_deferredCaveView.IsEqualApprox(deferred),
            $"The unloaded terrain location was {_deferredCaveView} instead of {deferred}.");
        Click(LocationTag(CaveLocationLabel));
        Require(Player.IsDebugFlying && Player.Lens.GlobalTransform.IsEqualApprox((terrain.GlobalTransform * routeView).Orthonormalized()),
            "Teleport did not use the generated route and current station origin.");
        Press(Key.F6);
    }

    private async Task CheckUnloadedLocation(VoyageStreaming sectors, VoyageCoastDefinition island)
    {
        OpenLocationTags();
        await WaitForLocation(() => LocationTags.Any(tag => tag.Text == "旧双岛灯塔"),
            "The authored location did not appear before the island loaded.");
        CheckStationLocationFallback();
        Require(_game.FindChild("LegacyLighthouseTeleport", true, false) == null && !sectors.RequiredReady(island.Center),
            "Indexing the scene installed the remote island.");
        Click(LocationTag("旧双岛灯塔"));
        var eye = Voyage.ChartPosition(Player.Lens.GlobalPosition);
        Require(Player.IsDebugFlying && Mathf.IsEqualApprox((float)eye.X, island.Center.X - 10f) &&
            Mathf.IsEqualApprox(eye.Y, 33f) && Mathf.IsEqualApprox((float)eye.Z, island.Center.Y + 9f),
            "An unloaded scene tag used the wrong chart or parent transform.");
        await WaitForCoast(sectors, island);
        var marker = _game.FindChild("LegacyLighthouseTeleport", true, false) as DebugLocationMarker;
        Require(marker != null && Player.Lens.GlobalTransform.IsEqualApprox(marker.GlobalTransform),
            "The indexed pose and the loaded marker pose differ after the origin moved.");
    }

    private void CheckStationLocationFallback()
    {
        var marker = (DebugLocationMarker)_game.Station.FindChild("SummitTeleport", true, false);
        var view = marker.GlobalTransform.Orthonormalized();
        string id = marker.LocationId;
        marker.GetParent().RemoveChild(marker);
        marker.Free();
        Require(_game.DebugLocations.TryGet(id, out var indexed) && indexed.ResolveView().IsEqualApprox(view),
            "The deferred main-island tower placement differed from the live marker.");
    }

    private void TeleportTo(VoyageCoastDefinition island)
    {
        OpenLocationTags();
        Require(Voyage.Chart.Coasts.All(coast => LocationTags.Count(tag => tag.Text == coast.IslandName) == 1),
            "The teleport panel does not list every charted island.");
        Click(LocationTag(island.IslandName));
        var position = Voyage.GlobalPlayerPosition;
        Require(Player.IsDebugFlying && Root.GetCamera3D() == Player.Lens && !Keeper.Visible && !DockVisible() &&
            Mathf.IsEqualApprox((float)position.X, island.Landing.X) && Mathf.IsEqualApprox((float)position.Z, island.Landing.Z) &&
            position.Y > island.Landing.Y, "Island teleport did not move the player above the selected landing point in flight.");
    }

    private async Task CheckLocationMarker()
    {
        OpenLocationTags();
        var marker = new DebugLocationMarker
        {
            LocationId = "test:ridge", Title = "测试山脊", Position = new(10f, 50f, 20f)
        };
        _game.Station.AddChild(marker);
        await Ticks(SettleTicks);
        marker.Position += Vector3.Up;
        Click(LocationTag(marker.Title));
        Require(Player.IsDebugFlying && Player.Lens.GlobalTransform.IsEqualApprox(marker.GlobalTransform),
            "Teleporting to a live marker did not use its current transform.");
        OpenLocationTags();
        _game.Station.RemoveChild(marker);
        marker.QueueFree();
        await Ticks(SettleTicks);
        Require(!ControlIn<HFlowContainer>("LocationTags").GetChildren().OfType<Button>().Any(tag => tag.Text == "测试山脊"),
            "Unloading a map marker left its teleport tag registered.");
        Press(Key.F6);
        Press(Key.Quoteleft);
    }

    private void OpenLocationTags()
    {
        Press(Key.Quoteleft);
        Console.ShowPanel(DebugCameraPanel.Id);
    }

    private IEnumerable<Button> LocationTags => ControlIn<HFlowContainer>("LocationTags").GetChildren().OfType<Button>();

    private Button LocationTag(string title) => LocationTags.Single(tag => tag.Text == title);

    private Task WaitForCoast(VoyageStreaming sectors, VoyageCoastDefinition coast) =>
        WaitForLocation(() => sectors.RequiredReady(coast.Center), $"Coast {coast.Id} did not install around the flying player.");

    private async Task WaitForLocation(Func<bool> ready, string timeout)
    {
        ulong started = Time.GetTicksMsec();
        while (!ready())
        {
            if (Time.GetTicksMsec() - started >= RestoreTimeoutMs)
                throw new TimeoutException(timeout);
            await Ticks(1);
        }
    }

    private async Task CheckHelmInput()
    {
        var boat = Voyage.Boat;
        Player.TakeHelm(boat.Seat, boat.GlobalRotation.Y, 0f);
        await Ticks(SampleTicks);
        await CheckHeldInteractions(boat);
        boat.Release();
        Press(Key.Quoteleft);
        Input.ActionPress(PlayerPatrol.Forward);
        try
        {
            await Ticks(SampleTicks);
            Require(Player.Piloting && boat.WakeInput.PropellerGrip > 0 && Mathf.IsZeroApprox(boat.WakeInput.Throttle),
                "An open console applied throttle or stopped sampling the piloted hull.");
            Press(Key.Quoteleft);
            await CheckHelmAfterConsole(boat);
            Press(Key.F6);
            await Ticks(SampleTicks);
            Require(Player.IsDebugFlying && !Player.Piloting && Root.GetCamera3D() == Player.Lens &&
                Mathf.IsZeroApprox(boat.WakeInput.Throttle), "Taking flight did not leave the helm and release throttle.");
            Press(Key.Escape);
            Require(!Player.IsDebugFlying && !Player.Piloting, "Exiting flight returned the player to the helm.");
        }
        finally { Input.ActionRelease(PlayerPatrol.Forward); }
        Player.TakeHelm(boat.Seat, boat.GlobalRotation.Y, 0f);
    }

    private async Task CheckHelmAfterConsole(SurveyBoat boat)
    {
        await Ticks(SampleTicks);
        Require(Mathf.IsZeroApprox(boat.LeverDemand) && Root.GetCamera3D() == Player.Lens,
            "Closing the console applied a held throttle or left the player camera inactive.");
        Input.ActionRelease(PlayerPatrol.Forward);
        await Ticks(1);
        Input.ActionPress(PlayerPatrol.Forward);
        await Ticks(SettleTicks);
        Require(boat.WakeInput.Throttle > 0, "The helm did not engage after releasing and pressing throttle again.");
    }

    private async Task CheckHeldInteractions(SurveyBoat boat)
    {
        Press(Key.Quoteleft);
        SetAction(Interact, true);
        try
        {
            await Ticks(SampleTicks);
            Require(Player.Piloting && boat.Mooring == BoatMooring.Anchored, "Opening the console allowed a queued helm interaction.");
            Press(Key.Escape);
            await Ticks(SampleTicks);
            Require(Player.Piloting && boat.Mooring == BoatMooring.Anchored, "Closing the console applied a held interaction.");
        }
        finally
        {
            SetAction(Interact, false);
        }
    }

    private async Task CheckCameraRebase()
    {
        Press(Key.Quoteleft);
        Console.ShowPanel(DebugCameraPanel.Id);
        Click(ControlIn<Button>("ViewpointHeadland"));
        var lens = _game.DebugCamera;
        var anchored = _game.Station.ToLocal(lens.GlobalPosition);
        var oldOrigin = Voyage.Origin;
        var point = RebaseChartPoint - oldOrigin;
        var afloat = new Vector3(point.X, _game.Station.SeaHeightAt(point), point.Y);
        Voyage.Boat.Place(afloat, 0f, Vector2.Zero, BoatMooring.Free, point, 0f);
        await Ticks(SampleTicks);
        Require(Voyage.Origin != oldOrigin && Root.GetCamera3D() == lens &&
            _game.Station.ToLocal(lens.GlobalPosition).IsEqualApprox(anchored), "A voyage rebase displaced the debug camera on its station.");
        Press(Key.Escape);
        Require(Root.GetCamera3D() == lens && !DockVisible(), "Closing the dock lost the rebased preset.");
        Press(Key.F6, ctrl: true);
        CheckSavedShortcutPose();
        Press(Key.Escape);
        Require(Player.Piloting && Root.GetCamera3D() == Player.Lens, "Returning from the rebased view did not restore the helm.");
    }

    private async Task CheckManualSaveAndReload()
    {
        Press(Key.Quoteleft);
        SetEnvironment(ManualSaveTime, WeatherPreset.Squall);
        await CheckStoryOwnership();
        PreviewMidnight();
        Press(Key.Escape);
        Press(Key.Escape);
        Require(Voyage.SaveNow(), "The debug patrol could not save its current state.");
        CheckSnapshot(ManualSaveTime, WeatherPreset.Squall);
        var log = CheckBoundedLogger();
        await UnloadPatrol();
        CheckLoggerReleased(log);
        OpenPatrol();
        await CheckReadOnlyWhileRestoring();
        Press(Key.F12, ctrl: true, shift: true);
        Require(_game.DebugCamera.ViewTitle == "双岛全景", "The preset shortcut binding did not survive reloading.");
        Press(Key.F6, ctrl: true);
        CheckSavedShortcutPose();
        Click(ControlIn<Button>("PlayerView"));
        Require(Player.Piloting && _game.Station.Ocean.Preset == WeatherPreset.Squall &&
            Math.Abs(Clock.Hour * IslandClock.MinutesPerHour - MinuteOf(ManualSaveTime)) < SavedMinuteTolerance &&
            Clock.RateMultiplier == IslandClock.StandardRate && Clock.DaylightMode == DaylightMode.FollowingStory,
            "Reloading the saved voyage did not restore the helm and persisted environment fields.");
    }

    private void SetEnvironment(string time, WeatherPreset preset)
    {
        Console.ShowPanel(DebugTimePanel.Id);
        Click(ControlIn<Button>("PauseClock"));
        double prior = Clock.Hour;
        var feedback = ControlIn<Label>("ActionStatus");
        string priorMessage = feedback.Text;
        SetIslandTime("24:00");
        Require(Clock.Hour == prior && feedback.IsVisibleInTree() && feedback.Text != priorMessage,
            "An invalid hour changed the clock or lacked feedback.");
        SetIslandTime(time);
        Require(Math.Abs(Clock.Hour * IslandClock.MinutesPerHour - MinuteOf(time)) < SavedMinuteTolerance && Clock.RateMultiplier == 0,
            "The Console Time page did not set the simulation hour and pause playback.");
        Console.ShowPanel(DebugWeatherPanel.Id);
        StationConsoleFixture.Replay(Console, preset);
        Require(_game.Station.Ocean.Preset == preset, "Selecting a weather preview did not reach the station.");
    }

    private async Task CheckStoryOwnership()
    {
        Console.ShowPanel(DebugTimePanel.Id);
        using var hold = Clock.BeginStoryTimeHold(new TimeOnly(0, 0));
        Console.ShowPanel(DebugTimePanel.Id);
        var daylight = ControlIn<MenuButton>("DaylightMenu");
        Require(daylight.Disabled && Clock.DaylightMode == DaylightMode.StoryHold,
            "The console allowed a daylight preview while the story held control.");
        Press(Key.Escape);
        await Ticks(SampleTicks);
        Require(hold.IsActive && Clock.Daylight.Hour == 0, "Closing the console released the story's hold.");
        Press(Key.Quoteleft);
    }

    private void PreviewMidnight()
    {
        Console.ShowPanel(DebugTimePanel.Id);
        var menu = ControlIn<MenuButton>("DaylightMenu").GetPopup();
        int index = Enumerable.Range(0, menu.ItemCount).Single(i => menu.GetItemText(i).StartsWith("午夜", StringComparison.Ordinal));
        menu.EmitSignal(PopupMenu.SignalName.IdPressed, menu.GetItemId(index));
        Require(Clock.DaylightMode == DaylightMode.DeveloperPreview && Clock.Daylight.Hour == 0 && Clock.Hour != 0,
            "Previewing midnight changed the underlying simulation time.");
    }

    private async Task CheckReadOnlyWhileRestoring()
    {
        Require(Voyage.IsPlacing, "The saved voyage was not pending at scene entry.");
        Press(Key.F6);
        Press(Key.F12, ctrl: true, shift: true);
        Press(Key.Quoteleft);
        Console.ShowPanel(DebugCameraPanel.Id);
        Require(DockVisible() && Console.FindChild("Flight", true, false) == null && _game.DebugCamera == null,
            "The camera tools were available before voyage placement.");
        Click(ControlIn<Button>("DiagnosticsTab"));
        Require(ControlIn<Label>("Performance").IsVisibleInTree(), "Diagnostics were unavailable during voyage placement.");
        ulong start = Time.GetTicksMsec();
        do
        {
            if (Time.GetTicksMsec() - start >= RestoreTimeoutMs)
                throw new TimeoutException("The saved voyage did not restore while the console was open.");
            await Ticks(1);
        } while (Voyage.IsPlacing);
        Console.ShowPanel(DebugCameraPanel.Id);
        var flight = ControlIn<Button>("Flight");
        var teleport = LocationTag(Voyage.Chart.Coasts[0].IslandName);
        Require(flight.IsVisibleInTree() && !flight.Disabled && teleport.IsVisibleInTree() && !teleport.Disabled,
            "The camera or island teleport remained locked after placement.");
    }

    private void CheckExitSave()
    {
        SetEnvironment(ExitSaveTime, WeatherPreset.DeadCalm);
        Root.EmitSignal(Window.SignalName.CloseRequested);
        CheckSnapshot(ExitSaveTime, WeatherPreset.DeadCalm);
    }

    private void CheckSnapshot(string time, WeatherPreset preset)
    {
        var loaded = new VoyageStorage(_savePath, Voyage.Chart).Load();
        Require(loaded.HasSnapshot && loaded.Snapshot.Player.Driving, "The voyage did not save the current helm.");
        var environment = loaded.Snapshot.Environment;
        Require(environment.WeatherPreset == (int)preset && Math.Abs(environment.MinuteOfDay - MinuteOf(time)) < SavedMinuteTolerance,
            "The voyage did not save the console weather and simulation time in the existing fields.");
    }

    private RuntimeDebugLog CheckBoundedLogger()
    {
        const int OverflowEntries = 7;
        var log = _game.DebugLog;
        var count = RuntimeDebugLog.Capacity + OverflowEntries;
        Parallel.For(0, count, index => log.RecordAction($"Test operation {index}"));
        log.RecordAction(MatchingAction);
        log.RecordAction(MatchingAction);
        GD.PushWarning(NativeWarning);
        var snapshot = log.ReadSnapshot();
        Require(snapshot.Entries.Length == RuntimeDebugLog.Capacity && snapshot.Dropped >= OverflowEntries &&
            snapshot.Entries.Any(entry => entry.Level == RuntimeDebugLog.Severity.Warning && entry.Message.Contains(NativeWarning)),
            "The game logger did not bound concurrent records or capture the engine warning.");
        CheckDiagnosticFilters();
        return log;
    }

    private void CheckDiagnosticFilters()
    {
        const int WarningId = 1;
        Press(Key.Quoteleft);
        Click(ControlIn<Button>("DiagnosticsTab"));
        var query = ControlIn<LineEdit>("LogSearch");
        query.Text = NativeWarning;
        query.EmitSignal(LineEdit.SignalName.TextChanged, query.Text);
        var output = ControlIn<RichTextLabel>("LogOutput");
        Require(output.Text.Contains(MatchingAction) && output.Text.Contains("操作 ×2") &&
            !output.Text.Contains("Test operation"), "Log filtering or duplicate aggregation ignored the query.");
        var severity = ControlIn<OptionButton>("LogSeverity");
        int warning = severity.GetItemIndex(WarningId);
        Require(warning >= 0, "Missing diagnostics warning filter.");
        severity.Select(warning);
        severity.EmitSignal(OptionButton.SignalName.ItemSelected, warning);
        Require(output.Text.Contains(NativeWarning) && !output.Text.Contains(MatchingAction), "Severity filtering ignored the selected level.");
    }

    private static void CheckLoggerReleased(RuntimeDebugLog log)
    {
        long revision = log.ReadSnapshot().Revision;
        GD.PushWarning(WarningAfterExit);
        Require(log.ReadSnapshot().Revision == revision, "The freed patrol scene continued capturing engine logs.");
    }

    private async Task UnloadPatrol()
    {
        _game.QueueFree();
        await ToSignal(_game, Node.SignalName.TreeExited);
        _game = null;
        await ToSignal(this, SignalName.ProcessFrame);
    }

    private void Cleanup()
    {
        if (GodotObject.IsInstanceValid(_game)) _game.QueueFree();
        string save = ProjectSettings.GlobalizePath(_savePath);
        File.Delete(save);
        File.Delete(save + ".bak");
        File.Delete(ProjectSettings.GlobalizePath(_settingsPath));
        File.Delete(ProjectSettings.GlobalizePath(_shortcutsPath));
    }

    private void SetIslandTime(string text)
    {
        ControlIn<LineEdit>("IslandTimeInput").Text = text;
        Click(ControlIn<Button>("SetIslandTime"));
    }

    private static int MinuteOf(string text)
    {
        var time = TimeOnly.ParseExact(text, "HH:mm", System.Globalization.CultureInfo.InvariantCulture);
        return time.Hour * IslandClock.MinutesPerHour + time.Minute;
    }

    private bool DockVisible() => ControlIn<Control>("ConsoleDock").IsVisibleInTree();
    private bool MenuVisible() => _game.GetNode<CanvasLayer>("PatrolBreak").Visible;

    private T ControlIn<T>(string name) where T : Control => Console.FindChild(name, true, false) as T
        ?? throw new InvalidOperationException($"Missing console control {name} of type {typeof(T).Name}.");

    private static void CheckMouseMode(Input.MouseModeEnum mode)
    {
        if (DisplayServer.GetName() != "headless")
            Require(Input.MouseMode == mode, $"Expected mouse mode {mode} but got {Input.MouseMode}.");
    }

    private static void Click(BaseButton button)
    {
        Require(button.IsVisibleInTree() && !button.Disabled, $"Button {button.Name} is unavailable.");
        button.EmitSignal(BaseButton.SignalName.Pressed);
    }

    private LineEdit SearchFor(string query)
    {
        var search = ControlIn<LineEdit>("Search");
        search.Text = query;
        search.EmitSignal(LineEdit.SignalName.TextChanged, query);
        return search;
    }

    private void Press(Key key, bool ctrl = false, bool shift = false, bool echo = false)
    {
        using var input = new InputEventKey
            { PhysicalKeycode = key, Keycode = key, Pressed = true, CtrlPressed = ctrl, ShiftPressed = shift, Echo = echo };
        Root.PushInput(input);
        input.Pressed = false;
        input.Echo = false;
        Root.PushInput(input);
    }

    private static void SetAction(string action, bool pressed)
    {
        using var input = new InputEventAction { Action = action, Pressed = pressed };
        Input.ParseInputEvent(input);
        Input.FlushBufferedEvents();
    }

    private async Task Ticks(int count)
    {
        for (int i = 0; i < count; i++) await ToSignal(this, SignalName.PhysicsFrame);
    }

    private static void Require(bool condition, string detail)
    {
        if (!condition) throw new InvalidOperationException(detail);
    }
}
