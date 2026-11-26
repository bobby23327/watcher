using Godot;
using System;

public partial class Main : IslandVisit
{
    public enum Session
    {
        Patrol,
        CursorReleased,
        WindowUnfocused,
        DeveloperSurvey,
        Settings,
    }

    [Export(PropertyHint.File, "*.tscn")] public string DeveloperSurveyPath { get; set; } = "";
    private bool CanTour => OS.IsDebugBuild() && !string.IsNullOrEmpty(DeveloperSurveyPath);
    private GroundTracks _tracks;
    private Window _window;
    public PatrolPlayer Player { get; private set; }
    public Marker3D Start { get; private set; }
    private CanvasLayer _breakPanel;
    private SettingsPanel _settings;
    private Session _session = Session.Patrol;

    public override void _Ready()
    {
        Player = GetNode<PatrolPlayer>("Player");
        Start = GetNode<Marker3D>("PlayerStart");
        _breakPanel = GetNode<CanvasLayer>("PatrolBreak");
        _settings = GetNode<SettingsPanel>("SettingsPanel");
        base._Ready();
        Player.ConfigureWater(Station.SeaHeightAt);
        Player.BindStorm(GetNode<PatrolStorm>("Storm"), Station);
        BindTracks();
        Player.Lens.Compositor = BaseCompositor;
        var view = GetNode<ObservationPoint>("SettingsView");
        view.Attach(Station);
        _settings.BindPreview(view, Player.Lens, BaseCompositor);
        BindMenus();
        _window = GetWindow();
        _window.FocusExited += SuspendForFocusLoss;
        _window.FocusEntered += ResumeOnFocus;
        SpawnPlayer();
        SetSession(Session.Patrol);
    }

    private void BindTracks()
    {
        _tracks = new GroundTracks();
        Station.AddChild(_tracks);
        _tracks.Bind(Station.Coast.Island, Station.SeaHeightAt);
        Player.Planted += _tracks.Plant;
        Player.TreeExiting += UnbindTracks;
        _tracks.TreeExiting += UnbindTracks;
    }

    private void UnbindTracks()
    {
        if (_tracks == null) return;
        Player.Planted -= _tracks.Plant;
        Player.TreeExiting -= UnbindTracks;
        _tracks.TreeExiting -= UnbindTracks;
        _tracks = null;
    }

    private void BindMenus()
    {
        GetNode<Button>("%Resume").Pressed += () => SetSession(Session.Patrol);
        GetNode<Button>("%Settings").Pressed += () => SetSession(Session.Settings);
        _settings.Closed += OnSettingsClosed;
        var tools = GetNode<Button>("%Tools");
        tools.Visible = CanTour;
        tools.Pressed += () => SetSession(Session.DeveloperSurvey);
    }

    private void OnSettingsClosed() => SetSession(Session.CursorReleased);

    public override void _ExitTree()
    {
        UnbindTracks();
        if (IsInstanceValid(_settings)) _settings.Closed -= OnSettingsClosed;
        if (IsInstanceValid(_window))
        {
            _window.FocusExited -= SuspendForFocusLoss;
            _window.FocusEntered -= ResumeOnFocus;
        }
        base._ExitTree();
    }

    private void LoadSurvey()
    {
        if (HasSurvey) return;
        var scene = GD.Load<PackedScene>(DeveloperSurveyPath)
            ?? throw new InvalidOperationException($"Cannot load the developer survey at {DeveloperSurveyPath}.");
        var module = scene.Instantiate<SurveyControls>();
        AddChild(module);
        try { AttachSurvey(module); }
        catch
        {
            RemoveChild(module);
            module.QueueFree();
            throw;
        }
    }

    protected override void OnSurveyDetached()
    {
        if (_session == Session.DeveloperSurvey) Callable.From(ResumeAfterSurveyRemoval).CallDeferred();
    }

    private void ResumeAfterSurveyRemoval()
    {
        if (IsInstanceValid(this) && IsInsideTree() && !HasSurvey && _session == Session.DeveloperSurvey)
            SetSession(Session.Patrol);
    }

    public void SpawnPlayer()
    {
        Player.SpawnAt(Start);
        Station.GetNode<CoastalSubmersion>("Submersion").CameraRelocated(Player.Lens);
    }

    private void SetSession(Session next)
    {
        var previous = _session;
        var touring = next == Session.DeveloperSurvey;
        if (touring) LoadSurvey();
        _session = next;
        var walking = next == Session.Patrol;
        if (touring && previous != Session.DeveloperSurvey) Station.Ocean.Sea.ClearSpecialWaves();
        Station.Ocean.Sea.SetPatrolWaves(walking, Station.Ocean.WeatherSeed);
        if (!touring && HasSurvey && previous == Session.DeveloperSurvey) Tour.SetActive(false);
        _breakPanel.Visible = next == Session.CursorReleased;
        Player.SetControlled(walking);
        if (touring) Tour.SetActive(true);
        Input.MouseMode = walking ? Input.MouseModeEnum.Captured : Input.MouseModeEnum.Visible;
        if (next == Session.Settings)
            _settings.Open();
        if (next == Session.CursorReleased)
            GetNode<Button>(previous == Session.Settings ? "%Settings" : "%Resume").GrabFocus();
    }

    private void SuspendForFocusLoss()
    {
        if (_session == Session.Patrol)
        {
            SetSession(Session.WindowUnfocused);
        }
    }

    private void ResumeOnFocus()
    {
        if (_session == Session.WindowUnfocused)
        {
            SetSession(Session.Patrol);
        }
    }

    public override void _Input(InputEvent @event)
    {
        if (@event is not InputEventKey key || !key.Pressed || key.Echo)
            return;
        if (_session == Session.Settings)
        {
            if (key.PhysicalKeycode == Key.Escape)
            {
                _settings.SaveAndClose();
                GetViewport().SetInputAsHandled();
            }
            return;
        }
        if (key.PhysicalKeycode == Key.Quoteleft && CanTour)
        {
            SetSession(_session == Session.DeveloperSurvey ? Session.Patrol : Session.DeveloperSurvey);
        }
        else if (key.PhysicalKeycode == Key.Escape && (!HasSurvey || !Tour.IsEditing))
        {
            SetSession(_session == Session.Patrol ? Session.CursorReleased : Session.Patrol);
        }
        else
        {
            return;
        }
        GetViewport().SetInputAsHandled();
    }
}
