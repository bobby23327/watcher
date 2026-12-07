using Godot;

public partial class Main : IslandVisit
{
    private static readonly StringName[] EpilogueNavigationActions =
        ["ui_focus_next", "ui_focus_prev", "ui_up", "ui_down", "ui_left", "ui_right", "ui_accept"];

    public enum Session
    {
        Patrol,
        CapturingPause,
        PauseMenu,
        WindowUnfocused,
        Settings,
        Logbook,
        ReturningToBerth,
        Opening,
        KeeperDefeat,
        Epilogue,
    }

    [Export] public bool EnableVoyage { get; set; }
    [Export] public bool EnableEvacuationCampaign { get; set; }
    [Export] public bool StreamStationRegions { get; set; }
    [Export] public string VoyageSavePath { get; set; } = VoyageStorage.DefaultPath;
    internal bool SuspendOnFocusLoss { get; set; } = true;
    private GroundTracks _tracks;
    private Window _window;
    private bool _mouseCaptureSuspended;
    private bool _ownsTreePause;
    public PatrolPlayer Player { get; private set; }
    public Marker3D Start { get; private set; }
    private PatrolMenu _breakPanel;
    private SettingsPanel _settings;
    private CoastalSubmersion _submersion;
    private VoyageRuntime _voyage;
    internal VoyageRuntime Voyage => _voyage;
    internal EvacuationDirector Evacuation => _evacuation;
    internal ShiftEpilogueOverlay EpilogueOverlay => _epilogue;
    private Session _session = Session.Patrol;

    public override void _EnterTree()
    {
        EnterOpening();
        if (StreamStationRegions)
            GetNode<WatchStation>("WatchStation").EnableRegionStreaming();
        BeginDebugTools();
    }

    public override void _Ready()
    {
        Player = GetNode<PatrolPlayer>("Player");
        Start = GetNode<Marker3D>("PlayerStart");
        _breakPanel = GetNode<PatrolMenu>("PatrolBreak");
        _settings = GetNode<SettingsPanel>("SettingsPanel");
        base._Ready();
        var assets = GetNodeOrNull<ResourcePreloader>("OpeningAssets");
        var departure = PrepareDeparture(assets);
        BindPlayer();
        BindSettings();
        BindKeeperVitals();
        BindPresentation();
        BindMenus();
        BindWindow();
        SpawnPlayer();
        if (!OpeningComplete) SetSession(Session.Opening);
        if (EnableVoyage) PrepareVoyage(departure, assets);
        if (EnableVoyage && EnableEvacuationCampaign) PrepareEvacuation(departure);
        assets?.QueueFree();
        if (OpeningComplete)
        {
            SetSession(_mouseCaptureSuspended ? Session.WindowUnfocused : Session.Patrol);
            _evacuation?.OnGameplayStarted();
        }
        else BeginOpening();
    }

    private void BindPlayer()
    {
        Player.HelmPanelModeChanged += ApplyMouseMode;
        Player.ChestHookModeChanged += ApplyMouseMode;
        _submersion = Station.GetNode<CoastalSubmersion>("Submersion");
        Player.ConfigureWater(Station.Ocean.Sea.SamplePlayerSurfaceHeight);
        Player.BindStorm(GetNode<PatrolStorm>("Storm"), Station);
        BindTracks();
        Player.Lens.Compositor = BaseCompositor;
    }

    private void BindSettings()
    {
        _settings.ProcessMode = ProcessModeEnum.Always;
        var view = GetNode<ObservationPoint>("SettingsView");
        view.Title = UiText.Label("UI_SETTINGS_PREVIEW_SITE");
        view.Attach(Station);
        _settings.BindPreview(view, Player.Lens, BaseCompositor);
    }

    private void BindWindow()
    {
        _window = GetWindow();
        _mouseCaptureSuspended = IsWindowFocusSuspended();
        if (EnableVoyage) BindVoyageExitWindow();
        if (!SuspendOnFocusLoss) return;
        _window.FocusExited += SuspendForFocusLoss;
        _window.FocusEntered += ResumeOnFocus;
    }

    private bool IsWindowFocusSuspended() =>
        SuspendOnFocusLoss && DisplayServer.GetName() != "headless" && !_window.HasFocus();

    private void PrepareVoyage(VoyageOpeningPlan.Departure departure, ResourcePreloader assets)
    {
        _voyage = new VoyageRuntime { Name = "Voyage" };
        AddChild(_voyage);
        _voyage.BindInvestigation(_investigation);
        _voyage.Configure(this, departure, assets);
        _voyage.Remarks.Emitted += PresentKeeperRemark;
        RegisterChartDebugLocations();
    }

    private void BindTracks()
    {
        _tracks = new GroundTracks();
        Station.AddChild(_tracks);
        _tracks.Bind(Station.Coast.Island, Station.SeaHeightAt);
        Player.Planted += _tracks.Plant;
        Player.LeavingWorld += UnbindTracks;
        _tracks.TreeExiting += UnbindTracks;
    }

    private void UnbindTracks()
    {
        if (_tracks == null) return;
        Player.Planted -= _tracks.Plant;
        Player.LeavingWorld -= UnbindTracks;
        _tracks.TreeExiting -= UnbindTracks;
        _tracks = null;
    }

    private void BindMenus()
    {
        GetNode<Button>("%Resume").Pressed += () => SetSession(Session.Patrol);
        GetNode<Button>("%Settings").Pressed += () => SetSession(Session.Settings);
        _settings.Closed += OnSettingsClosed;
        var tools = GetNode<Button>("%Tools");
        tools.Visible = CanUseDebugTools;
        if (CanUseDebugTools) tools.Pressed += () => OpenDebugConsole();
        if (EnableVoyage) BindVoyageMenu();
    }

    private void BindVoyageMenu()
    {
        var save = GetNode<Button>("%SaveAndExit");
        var recover = GetNode<Button>("%RecoverVoyage");
        var restart = GetNode<Button>("%RestartVoyage");
        save.Show();
        recover.Show();
        restart.Show();
        BindVoyageExitMenu(save);
        recover.Pressed += () => ShowRecoveryPrompt(recover);
        restart.Pressed += () => ShowRestartPrompt(restart);
    }

    private void ShowRecoveryPrompt(Button opener)
    {
        _presentation.Prompts.Present(LiquidPromptKind.ReturnToBerth, new(UiText.Label("UI_RECOVERY"),
            UiText.Label("UI_RECOVERY_EXPLAIN"), new(UiText.Label("UI_CONFIRM_RETURN"), ReturnToBerth),
            new(UiText.Label("UI_CANCEL"), opener.GrabFocus)), opener);
    }

    private void ShowRestartPrompt(Button opener)
    {
        _presentation.Prompts.Present(LiquidPromptKind.RestartVoyage, new(UiText.Label("UI_RESTART_VOYAGE"),
            UiText.Label("UI_RESTART_VOYAGE_EXPLAIN"), new(UiText.Label("UI_CONFIRM_RESTART"), RestartShift),
            new(UiText.Label("UI_CANCEL"), opener.GrabFocus), InitialFocus: LiquidPromptSlot.Cancel), opener);
    }

    private void ReturnToBerth()
    {
        _voyage.RequestBerthFromMenu();
        SetSession(Session.ReturningToBerth);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_session == Session.ReturningToBerth && _voyage.TryFinishMenuRecovery()) SetSession(Session.PauseMenu);
        if (_session == Session.KeeperDefeat) StepKeeperDefeat((float)delta);
        AdvanceVoyageExit(delta);
    }

    private void OnSettingsClosed() => SetSession(Session.PauseMenu);

    public override void _ExitTree()
    {
        ReleaseVoyageExitWindow();
        ReleaseOpeningDraw();
        ReleaseKeeperVitals();
        ReleasePresentation();
        if (IsInstanceValid(Player))
        {
            Player.HelmPanelModeChanged -= ApplyMouseMode;
            Player.ChestHookModeChanged -= ApplyMouseMode;
        }
        ReleaseDebugTools();
        ReleaseWorldPause();
        UnbindTracks();
        if (IsInstanceValid(_settings)) _settings.Closed -= OnSettingsClosed;
        if (SuspendOnFocusLoss && IsInstanceValid(_window))
        {
            _window.FocusExited -= SuspendForFocusLoss;
            _window.FocusEntered -= ResumeOnFocus;
        }
        base._ExitTree();
    }

    public void SpawnPlayer()
    {
        Player.SpawnAt(Start);
        _submersion.CameraRelocated(Player.Lens);
    }

    private void SetSession(Session next)
    {
        var previous = _session;
        if (next == Session.PauseMenu && !_presentation.HasBackdrop)
        {
            BeginPauseCapture();
            return;
        }
        if (!UsesPauseBackdrop(next)) EndPauseCapture(previous == Session.PauseMenu && next == Session.Patrol);
        ApplySession(next, previous);
    }

    private void ApplySession(Session next, Session previous)
    {
        _session = next;
        UpdateSessionPhysics();
        if (next == Session.PauseMenu)
            _breakPanel.OpenMenu(_settings.PresentationPreferences, _settings.CurrentInkQuality, _presentation.CurrentWind, _presentation.CurrentGale);
        else
            _breakPanel.CloseMenu(immediate: next is Session.Opening or Session.KeeperDefeat);
        if (previous != Session.CapturingPause || next != Session.PauseMenu) ApplyPatrolActivity();
        SyncWorldPause();
        ApplyMouseMode();
        SyncPresentation();
        if (next == Session.Settings)
            _settings.Open();
        if (next == Session.PauseMenu)
        {
            RefreshSaveCardPack();
            RefreshKeeperHealth();
            FocusPauseMenu(previous);
        }
    }

    private static bool UsesPauseBackdrop(Session session) =>
        session is Session.PauseMenu or Session.CapturingPause or Session.Settings or Session.Logbook;

    private void UpdateSessionPhysics() =>
        SetPhysicsProcess(_session is Session.ReturningToBerth or Session.KeeperDefeat || WaitingForExitSettlement);

    private void ApplyPatrolActivity()
    {
        bool active = !VoyageExitOpen && _session != Session.KeeperDefeat && (_session == Session.Patrol || HasDebugControl);
        bool preserveStormOptics = _session == Session.CapturingPause;
        if (_voyage != null) _voyage.SetPlayerActive(active, preserveStormOptics);
        else Player.SetControlled(active, preserveStormOptics);
    }

    private bool IsWorldFrozen() => VoyageExitOpen ? !WaitingForExitSettlement : !HasDebugControl && _session != Session.Opening &&
        (UsesPauseBackdrop(_session) || _session == Session.WindowUnfocused || _mouseCaptureSuspended);

    private void SyncWorldPause()
    {
        // Opening needs live physics and weather frames for placement and sky reflection; FinishOpening applies WindowUnfocused afterwards.
        bool freeze = IsWorldFrozen();
        if (!freeze)
        {
            ReleaseWorldPause();
            if (IsInstanceValid(Station?.Audio)) Station.Audio.SessionFade.EndTreePause();
            return;
        }
        if (!GetTree().Paused)
        {
            if (IsInstanceValid(Station?.Audio)) Station.Audio.SessionFade.BeginTreePause();
            _ownsTreePause = true;
            GetTree().Paused = true;
        }
    }

    private void ReleaseWorldPause()
    {
        if (!_ownsTreePause) return;
        _ownsTreePause = false;
        GetTree().Paused = false;
    }

    private void SuspendForFocusLoss()
    {
        _mouseCaptureSuspended = true;
        if (VoyageExitOpen) return;
        if (_session == Session.CapturingPause)
            FailPauseCapture("The window lost focus while waiting for the pause frame.");
        else if (DebugFlightActive && !_debugPanelOpen)
            OpenDebugConsole();
        else if (_session == Session.Patrol && !HasDebugControl)
            SetSession(Session.WindowUnfocused);
        else SyncDebugInput();
    }

    private void ResumeOnFocus()
    {
        Player.ReconcileInteractionInput();
        _mouseCaptureSuspended = false;
        if (VoyageExitOpen) return;
        if (_session == Session.WindowUnfocused) SetSession(Session.Patrol);
        else SyncDebugInput();
    }

    private void ApplyMouseMode()
    {
        bool patrol = _session == Session.Patrol && !HasDebugControl;
        bool fly = DebugFlightActive && !_debugPanelOpen;
        bool inspecting = patrol && !VoyageExitOpen && !_mouseCaptureSuspended &&
            (Player.UsingHelmPanel || Player.InspectingHooks);
        if (inspecting)
        {
            Input.MouseMode = Input.MouseModeEnum.ConfinedHidden;
            return;
        }
        bool captured = !VoyageExitOpen && !_mouseCaptureSuspended && (patrol || fly);
        Input.MouseMode = captured ? Input.MouseModeEnum.Captured : Input.MouseModeEnum.Visible;
    }

    internal void RoutePatrolInput(InputEvent input)
    {
        if (!IsNodeReady() || !OpeningComplete) return;
        _presentation.ObserveDevice(input);
        if (_presentation.Prompts.Kind.HasValue)
        {
            RoutePromptInput(input);
            return;
        }
        bool available = !_mouseCaptureSuspended;
        if (available && _session == Session.Settings && _settings.HandleControlInput(input))
        {
            GetViewport().SetInputAsHandled();
            return;
        }
        bool sessionHandled = available && input switch
        {
            InputEventKey { Pressed: true, Echo: false } key => HandleSessionKey(key.PhysicalKeycode, key),
            InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.Start } => HandleSessionKey(Key.Escape),
            InputEventJoypadButton { Pressed: true, ButtonIndex: JoyButton.B } when _session != Session.Patrol
                => HandleSessionKey(Key.Escape),
            _ => false,
        };
        bool patrol = available && _session == Session.Patrol && !HasDebugControl;
        bool interactionHandled = Player.ReceiveInteractionInput(input, patrol && !sessionHandled);
        if (sessionHandled || interactionHandled)
            GetViewport().SetInputAsHandled();
    }

    private void RoutePromptInput(InputEvent input)
    {
        Player.ReceiveInteractionInput(input, acceptsInput: false);
        if (_presentation.Prompts.HandleInput(input)) GetViewport().SetInputAsHandled();
    }

    private bool HandleSessionKey(Key key, InputEventKey keyboard = null)
    {
        if (_session == Session.KeeperDefeat) return true;
        if (_session == Session.Epilogue) return !IsEpilogueNavigationKey(key, keyboard);
        if (_session == Session.CapturingPause)
        {
            if (key != Key.Escape) return false;
            SetSession(Session.Patrol);
            return true;
        }
        if (_session == Session.Logbook)
        {
            if (key != Key.Escape) return false;
            CloseLogbookPage();
            return true;
        }
        if (_session == Session.Settings)
        {
            if (key != Key.Escape) return false;
            _settings.HandleBack();
            return true;
        }
        if (CanUseDebugTools && HandleDebugKey(key, keyboard)) return true;
        if (key != Key.Escape) return false;
        if (_session == Session.ReturningToBerth) _voyage.CancelMenuRecovery();
        SetSession(_session == Session.PauseMenu ? Session.Patrol : Session.PauseMenu);
        return true;
    }

    private static bool IsEpilogueNavigationKey(Key physicalKey, InputEventKey keyboard)
    {
        if (keyboard == null) return false;
        if (IsNavigationKey(physicalKey) || IsNavigationKey(keyboard.Keycode)) return true;
        foreach (var action in EpilogueNavigationActions)
            if (keyboard.IsAction(action)) return true;
        return false;
    }

    private static bool IsNavigationKey(Key key) =>
        key is Key.Tab or Key.Up or Key.Down or Key.Left or Key.Right or Key.Enter or Key.KpEnter or Key.Space;
}
