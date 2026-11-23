using Godot;

public partial class Main : Survey
{
    public enum Session
    {
        Patrol,
        CursorReleased,
        WindowUnfocused,
        DeveloperSurvey,
    }

    public PatrolPlayer Player { get; private set; }
    public Marker3D Start { get; private set; }
    private CanvasLayer _breakPanel;
    private Session _session = Session.Patrol;

    public override void _Ready()
    {
        Player = GetNode<PatrolPlayer>("Player");
        Start = GetNode<Marker3D>("PlayerStart");
        _breakPanel = GetNode<CanvasLayer>("PatrolBreak");
        base._Ready();
        Player.ConfigureWater(Station.SeaHeightAt);
        Player.Lens.Compositor = Rig.Camera.Compositor;
        GetNode<Button>("%Resume").Pressed += () => SetSession(Session.Patrol);
        GetNode<Button>("%Tools").Visible = OS.IsDebugBuild();
        GetNode<Button>("%Tools").Pressed += () => SetSession(Session.DeveloperSurvey);
        GetWindow().FocusExited += SuspendForFocusLoss;
        GetWindow().FocusEntered += ResumeOnFocus;
        SpawnPlayer();
        SetSession(Session.Patrol);
    }

    public void SpawnPlayer()
    {
        Player.SpawnAt(Start);
    }

    private void SetSession(Session next)
    {
        if (_session == Session.DeveloperSurvey)
        {
            Display.Paint.SetOpen(false);
            Rig.Frame(Rig.Stop);
        }
        _session = next;
        var touring = next == Session.DeveloperSurvey;
        var walking = next == Session.Patrol;
        Rig.ProcessMode = touring ? Node.ProcessModeEnum.Inherit : Node.ProcessModeEnum.Disabled;
        Display.Visible = touring;
        _breakPanel.Visible = next == Session.CursorReleased;
        Player.SetControlled(walking);
        if (touring)
        {
            Rig.Camera.MakeCurrent();
        }
        Input.MouseMode = walking ? Input.MouseModeEnum.Captured : Input.MouseModeEnum.Visible;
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
        if (key.PhysicalKeycode == Key.Quoteleft && OS.IsDebugBuild())
        {
            SetSession(_session == Session.DeveloperSurvey ? Session.Patrol : Session.DeveloperSurvey);
        }
        else if (key.PhysicalKeycode == Key.Escape && !Display.Paint.IsVisibleInTree())
        {
            SetSession(_session == Session.Patrol ? Session.CursorReleased : Session.Patrol);
        }
        else if (_session == Session.DeveloperSurvey)
        {
            base._Input(@event);
            return;
        }
        else
        {
            return;
        }
        GetViewport().SetInputAsHandled();
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (_session == Session.DeveloperSurvey)
        {
            base._UnhandledKeyInput(@event);
        }
    }
}
