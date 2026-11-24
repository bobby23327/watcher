using Godot;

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
        var tracks = new GroundTracks();
        Station.AddChild(tracks);
        tracks.Bind(Station.GetNode<Island>("BasaltIsland"), Station.SeaHeightAt);
        Player.GetNode<Footsteps>("Footsteps").Planted += tracks.Plant;
        Player.Lens.Compositor = Rig.Camera.Compositor;
        var view = GetNode<ObservationPoint>("SettingsView");
        view.Attach(Station);
        _settings.BindPreview(view, Player.Lens);
        BindMenus();
        GetWindow().FocusExited += SuspendForFocusLoss;
        GetWindow().FocusEntered += ResumeOnFocus;
        SpawnPlayer();
        SetSession(Session.Patrol);
    }

    private void BindMenus()
    {
        GetNode<Button>("%Resume").Pressed += () => SetSession(Session.Patrol);
        GetNode<Button>("%Settings").Pressed += () => SetSession(Session.Settings);
        _settings.Closed += () => SetSession(Session.CursorReleased);
        var tools = GetNode<Button>("%Tools");
        tools.Visible = OS.IsDebugBuild();
        tools.Pressed += () => SetSession(Session.DeveloperSurvey);
    }

    public void SpawnPlayer()
    {
        Player.SpawnAt(Start);
        Station.GetNode<CoastalSubmersion>("Submersion").CameraRelocated(Player.Lens);
    }

    private void SetSession(Session next)
    {
        var previous = _session;
        _session = next;
        var touring = next == Session.DeveloperSurvey;
        var walking = next == Session.Patrol;
        Tour.SetActive(touring);
        _breakPanel.Visible = next == Session.CursorReleased;
        Player.SetControlled(walking);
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
        if (key.PhysicalKeycode == Key.Quoteleft && OS.IsDebugBuild())
        {
            SetSession(_session == Session.DeveloperSurvey ? Session.Patrol : Session.DeveloperSurvey);
        }
        else if (key.PhysicalKeycode == Key.Escape && !Display.IsEditing)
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
