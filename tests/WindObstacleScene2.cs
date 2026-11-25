using Godot;
using System;

public partial class WindObstacleScene2 : Node3D
{
    internal enum Viewpoint { Windward, Crosswind, Leeward, Overhead, Gateway, Courtyard }

    internal const float GaleSpeed = 18f;
    internal const float StormSpeed = 40f;
    internal const float WestBearing = 270f;
    internal const float NorthwestBearing = 315f;
    private const float EastBearing = 90f;
    private const float OppositeBearingDegrees = 180f;
    private const uint ReplaySeed = 33491;

    private Camera3D _camera;
    private Label _readout;
    private Viewpoint _view;
    private HorizontalWind _flow;
    private float _clock;
    internal WindEffects Wind { get; private set; }

    public override void _Ready()
    {
        Wind = GetNode<WindEffects>("Wind");
        _camera = GetNode<Camera3D>("Camera");
        _readout = GetNode<Label>("Hud/Readout");
        var obstacles = GetNode<Node3D>("Obstacles");
        using var survey = WindObstacleSurvey.Bake(obstacles, WindObstacleSurvey.TestGridSide, WindObstacleSurvey.TestCellMeters);
        Wind.BindObstacleMap(survey, obstacles.GlobalTransform, WindObstacleSurvey.TestCellMeters);
        foreach (Node child in Wind.GetChildren())
        {
            if (child is not GpuParticles3D particles) continue;
            particles.UseFixedSeed = true;
            particles.Seed = ReplaySeed;
        }
        SetView(Viewpoint.Windward);
        SetFlow(new HorizontalWind(WestBearing, GaleSpeed));
    }

    public override void _Process(double delta)
    {
        _clock += (float)delta;
        Wind.SetMotionTime(_clock);
    }

    internal void SetView(Viewpoint view)
    {
        (Vector3 Eye, Vector3 Target) pose = view switch
        {
            Viewpoint.Windward => (new(-57, 19, 40), new(4, 20, 1)),
            Viewpoint.Crosswind => (new(7, 21, 68), new(9, 21, -12)),
            Viewpoint.Leeward => (new(72, 24, 55), new(14, 21, -2)),
            Viewpoint.Overhead => (new(36, 75, 63), new(8, 17, 1)),
            Viewpoint.Gateway => (new(-65, 11, 36), new(-30, 14, 14)),
            Viewpoint.Courtyard => (new(68, 18, 66), new(34, 12, 25)),
            _ => throw new ArgumentOutOfRangeException(nameof(view))
        };
        _view = view;
        _camera.LookAtFromPosition(ToGlobal(pose.Eye), ToGlobal(pose.Target), GlobalBasis.Y);
        UpdateReadout();
    }

    internal void SetFlow(HorizontalWind flow)
    {
        _flow = flow;
        var direction = GlobalBasis * new Vector3(flow.Velocity.X, 0, flow.Velocity.Y);
        Wind.SetWind(new Vector2(direction.X, direction.Z));
        UpdateReadout();
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (@event is not InputEventKey { Pressed: true, Echo: false } key) return;
        switch (key.Keycode)
        {
            case Key.Key1: SetView(Viewpoint.Windward); break;
            case Key.Key2: SetView(Viewpoint.Crosswind); break;
            case Key.Key3: SetView(Viewpoint.Leeward); break;
            case Key.Key4: SetView(Viewpoint.Overhead); break;
            case Key.Key5: SetView(Viewpoint.Gateway); break;
            case Key.Key6: SetView(Viewpoint.Courtyard); break;
            case Key.R: SetFlow(new HorizontalWind(Mathf.PosMod(_flow.FromDegrees + OppositeBearingDegrees, 360f), _flow.Speed)); break;
            case Key.D: ToggleObliqueWind(); break;
            case Key.G: SetFlow(new HorizontalWind(_flow.FromDegrees, _flow.Speed == GaleSpeed ? StormSpeed : GaleSpeed)); break;
            default: return;
        }
        GetViewport().SetInputAsHandled();
    }

    private void ToggleObliqueWind()
    {
        float bearing = _flow.FromDegrees is WestBearing or EastBearing ? NorthwestBearing : WestBearing;
        if (_flow.Velocity.X < 0.0f) bearing = Mathf.PosMod(bearing + OppositeBearingDegrees, 360f);
        SetFlow(new HorizontalWind(bearing, _flow.Speed));
    }

    private void UpdateReadout()
    {
        bool easterly = _flow.Velocity.X < 0.0f;
        string view = _view switch
        {
            Viewpoint.Windward => easterly ? "西侧背风" : "西侧迎风",
            Viewpoint.Crosswind => "侧风",
            Viewpoint.Leeward => easterly ? "东侧迎风" : "东侧背风",
            Viewpoint.Overhead => "俯视",
            Viewpoint.Gateway => "西门低机位",
            Viewpoint.Courtyard => "庭院斜视",
            _ => throw new InvalidOperationException($"Unknown wind view {_view}.")
        };
        _readout.Text = $"白模障碍场景 2  ·  {view}  ·  来风 {_flow.FromDegrees:0}°  {_flow.Speed:g} m/s\n" +
            "1–6  切换机位    R  反向    D  正向 / 斜向    G  切换风速";
    }
}
