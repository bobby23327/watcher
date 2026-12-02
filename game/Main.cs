using Godot;

public partial class Main : IslandVisit
{
    public enum Session
    {
        Patrol,
        CapturingPause,
        PauseMenu,
        WindowUnfocused,
        Settings,
        Logbook,
        ReturningToBerth,
    }

    [Export] public bool EnableVoyage { get; set; }
    [Export] public bool StreamStationRegions { get; set; }
    [Export] public string VoyageSavePath { get; set; } = "user://voyage.json";
    internal bool SuspendOnFocusLoss { get; set; } = true;
    private GroundTracks _tracks;
    private Window _window;
    private bool _mouseCaptureSuspended;
    private bool _ownsTreePause;
    private bool _finishingStartupDraw;
    private readonly Viewport3DSuspension _startupDraw = new();
    public PatrolPlayer Player { get; private set; }
    public Marker3D Start { get; private set; }
    private CanvasLayer _breakPanel;
    private SettingsPanel _settings;
    private ConfirmationDialog _confirmRecovery;
    private CoastalSubmersion _submersion;
    private VoyageRuntime _voyage;
    internal VoyageRuntime Voyage => _voyage;
    private Session _session = Session.Patrol;

    public override void _EnterTree()
    {
        if (StreamStationRegions) GetNode<WatchStation>("WatchStation").EnableRegionStreaming();
        BeginDebugTools();
    }

    public override void _Ready()
    {
        Player = GetNode<PatrolPlayer>("Player");
        Start = GetNode<Marker3D>("PlayerStart");
        _breakPanel = GetNode<CanvasLayer>("PatrolBreak");
        _settings = GetNode<SettingsPanel>("SettingsPanel");
        _confirmRecovery = GetNode<ConfirmationDialog>("%ConfirmRecovery");
        base._Ready();
        BindPlayer();
        BindSettings();
        BindPresentation();
        BindMenus();
        BindWindow();
        SpawnPlayer();
        if (EnableVoyage) PrepareVoyage();
        SetSession(Session.Patrol);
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
        if (!SuspendOnFocusLoss) return;
        _window.FocusExited += SuspendForFocusLoss;
        _window.FocusEntered += ResumeOnFocus;
    }

    private void PrepareVoyage()
    {
        _voyage = new VoyageRuntime { Name = "Voyage" };
        AddChild(_voyage);
        _voyage.BindInvestigation(_investigation);
        _voyage.Configure(this);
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
        _confirmRecovery.ProcessMode = ProcessModeEnum.Always;
        var save = GetNode<Button>("%SaveVoyage");
        var recover = GetNode<Button>("%RecoverVoyage");
        save.Show();
        recover.Show();
        save.Pressed += () => _voyage.SaveNow();
        recover.Pressed += () => _confirmRecovery.PopupCentered();
        _confirmRecovery.Confirmed += ReturnToBerth;
        _confirmRecovery.WindowInput += OnRecoveryWindowInput;
    }

    private void OnRecoveryWindowInput(InputEvent input)
    {
        // The embedded window owns the input stream until the confirmation closes.
        Player.ReceiveInteractionInput(input, acceptsInput: false);
        if (input is not InputEventJoypadButton || !input.IsActionPressed("ui_cancel")) return;
        _confirmRecovery.SetInputAsHandled();
        _confirmRecovery.GetCancelButton().EmitSignal(BaseButton.SignalName.Pressed);
    }

    private void ReturnToBerth()
    {
        _voyage.RequestBerthFromMenu();
        SetSession(Session.ReturningToBerth);
    }

    public override void _PhysicsProcess(double delta)
    {
        if (_voyage.TryFinishMenuRecovery()) SetSession(Session.PauseMenu);
    }

    private void OnSettingsClosed() => SetSession(Session.PauseMenu);

    public override void _ExitTree()
    {
        _startupDraw.Resume();
        if (IsInstanceValid(_submersion)) _submersion.DeferDryStartupCapture = false;
        if (IsInstanceValid(Station?.Ocean)) Station.Ocean.DeferStartupSkyCapture = false;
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
        if (next == Session.Patrol) Player.ReconcileInteractionInput();
        _session = next;
        SetPhysicsProcess(next == Session.ReturningToBerth);
        _breakPanel.Visible = next == Session.PauseMenu;
        ApplyPatrolActivity();
        SyncWorldPause();
        ApplyMouseMode();
        SyncPresentation();
        if (next == Session.Settings)
            _settings.Open();
        if (next == Session.PauseMenu)
            FocusPauseMenu(previous);
    }

    private static bool UsesPauseBackdrop(Session session) =>
        session is Session.PauseMenu or Session.CapturingPause or Session.Settings or Session.Logbook;

    private void ApplyPatrolActivity()
    {
        bool active = _session == Session.Patrol || HasDebugControl;
        Station.Ocean.Sea.SetPatrolWaves(active, Station.Ocean.WeatherSeed, Player.Lens);
        if (_voyage != null) _voyage.SetPlayerActive(active);
        else Player.SetControlled(active && !_finishingStartupDraw);
    }

    public void BeginStartupAuxiliaryDraw()
    {
        _finishingStartupDraw = true;
        _submersion.DeferDryStartupCapture = true;
        Station.Ocean.DeferStartupSkyCapture = true;
        _startupDraw.Suspend(GetViewport());
        _voyage?.SetStartupInputBlocked(true);
        ApplyPatrolActivity();
    }

    public void BeginStartupSkyDraw() => Station.Ocean.DeferStartupSkyCapture = false;

    public void BeginStartupWaterlineDraw() => _submersion.DeferDryStartupCapture = false;

    public void BeginStartupPatrolDraw() => _startupDraw.Resume();

    public void FinishStartupDraw()
    {
        _finishingStartupDraw = false;
        _voyage?.SetStartupInputBlocked(false);
        Player.ReconcileInteractionInput();
        ApplyPatrolActivity();
    }

    private void SyncWorldPause()
    {
        bool freeze = !HasDebugControl &&
            (UsesPauseBackdrop(_session) || _session == Session.WindowUnfocused || _mouseCaptureSuspended);
        if (!freeze) ReleaseWorldPause();
        else if (!GetTree().Paused)
        {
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
        if (DebugFlightActive && !_debugPanelOpen)
            OpenDebugConsole();
        else if (_session == Session.Patrol && !HasDebugControl)
            SetSession(Session.WindowUnfocused);
        else SyncDebugInput();
    }

    private void ResumeOnFocus()
    {
        Player.ReconcileInteractionInput();
        _mouseCaptureSuspended = false;
        if (_session == Session.WindowUnfocused) SetSession(Session.Patrol);
        else SyncDebugInput();
    }

    private void ApplyMouseMode()
    {
        bool patrol = _session == Session.Patrol && !HasDebugControl;
        bool fly = DebugFlightActive && !_debugPanelOpen;
        bool captured = !_mouseCaptureSuspended && ((patrol && !Player.UsingHelmPanel && !Player.InspectingHooks) || fly);
        Input.MouseMode = captured ? Input.MouseModeEnum.Captured : Input.MouseModeEnum.Visible;
    }

    internal void RoutePatrolInput(InputEvent input)
    {
        if (!IsNodeReady() || _finishingStartupDraw) return;
        _presentation.ObserveDevice(input);
        bool available = !_confirmRecovery.Visible && !_mouseCaptureSuspended;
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

    private bool HandleSessionKey(Key key, InputEventKey keyboard = null)
    {
        if (_session == Session.CapturingPause)
        {
            if (key != Key.Escape) return false;
            Player.CancelInteractions();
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
            _settings.SaveAndClose();
            return true;
        }
        if (CanUseDebugTools && HandleDebugKey(key, keyboard)) return true;
        if (key != Key.Escape) return false;
        if (_session == Session.ReturningToBerth) _voyage.CancelMenuRecovery();
        SetSession(_session == Session.PauseMenu ? Session.Patrol : Session.PauseMenu);
        return true;
    }
}
