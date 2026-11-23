using Godot;
using System;

public partial class Survey : Node3D
{
    public WatchStation Station { get; private set; }
    public SurveyCamera Rig { get; private set; }
    public FieldDisplay Display { get; private set; }
    private ShaderMaterial _paintFinish;
    private Godot.Collections.Array<ObservationPoint> _points = new();
    private int _selected = 0;

    public override void _Ready()
    {
        Station = GetNode<WatchStation>("WatchStation");
        Rig = GetNode<SurveyCamera>("SurveyCamera");
        Display = GetNode<FieldDisplay>("FieldDisplay");
        _paintFinish = (ShaderMaterial)GetNode<ColorRect>("PaintFinish/ShadowGrain").Material;
        Rig.Entrance = Station.RequireFixture("lighthouse_entrance");
        LoadViewpoints();
        var finish = (OilPaintEffect)Rig.Camera.Compositor.CompositorEffects[0];
        Display.Paint.Bind(finish);
        Display.Paint.EditingChanged += Rig.SetPaintEditing;
        BindWatchControls();
        Display.Populate(_points);
        Display.StopRequested += ChangeStop;
        Display.StopSelected += SelectStop;
        Display.WeatherRequested += state => Station.SetWeather(state);
        Display.ModeRequested += ChangeMode;
        Rig.ModeChanged += Display.ShowMode;
        Station.WeatherChanged += Display.ShowWeather;
        Display.ShowWeather(Station.Weather);
        ChangeStop(0);
    }

    private void LoadViewpoints()
    {
        foreach (var child in GetNode<Node3D>("Viewpoints").GetChildren())
        {
            if (child is not ObservationPoint point)
                throw new InvalidOperationException("Each tour stop must be an ObservationPoint.");
            point.Attach(Station);
            _points.Add(point);
        }
        if (_points.Count == 0)
            throw new InvalidOperationException("The island survey requires a starting viewpoint.");
    }

    private void BindWatchControls()
    {
        var beacon = (LighthouseBeacon)Station.RequireFixture("lighthouse_beacon");
        Display.ClockRateRequested += rate => Station.Clock.SetRate(rate);
        Station.Clock.MinuteChanged += Display.ShowTime;
        Station.Clock.RateChanged += Display.ShowRate;
        Display.PowerRequested += () => beacon.Powered = !beacon.Powered;
        beacon.PowerChanged += Display.ShowBeacon;
        Display.ShowTime(Station.Clock.MinuteOfDay);
        Display.ShowRate(Station.Clock.CurrentRate);
        Display.ShowBeacon(beacon.Powered);
    }

    private void ChangeStop(int step)
    {
        SelectStop(Mathf.PosMod(_selected + step, _points.Count));
    }

    private void SelectStop(int index)
    {
        if (!(index >= 0 && index < _points.Count))
            throw new InvalidOperationException("Unknown survey viewpoint.");
        _selected = index;
        Rig.Frame(_points[_selected]);
        Display.ShowStop(_points[_selected], _selected, _points.Count);
    }

    private void ChangeMode(SurveyCamera.Mode mode)
    {
        switch (mode)
        {
            case SurveyCamera.Mode.Fly:
                Rig.ToggleFlight();
                break;
            case SurveyCamera.Mode.Walk:
                Rig.ToggleWalk();
                break;
            case SurveyCamera.Mode.Observe:
                Rig.Frame(_points[_selected]);
                break;
        }
    }

    public void SetValueStudy(bool enabled)
    {
        _paintFinish.SetShaderParameter("value_study", enabled);
    }

    public override void _Input(InputEvent @event)
    {
        if (@event is not InputEventKey key || !key.Pressed || key.Echo)
            return;
        switch (key.PhysicalKeycode)
        {
            case Key.F3:
                Display.Show();
                Display.Paint.Toggle();
                break;
            case Key.F4:
                Display.Paint.ToggleFilter();
                break;
            case Key.Escape:
                if (!Display.Paint.IsVisibleInTree())
                    return;
                Display.Paint.SetOpen(false);
                break;
            default:
                return;
        }
        GetViewport().SetInputAsHandled();
    }

    public override void _UnhandledKeyInput(InputEvent @event)
    {
        if (@event is not InputEventKey key || !key.Pressed || key.Echo)
            return;
        var code = key.PhysicalKeycode;
        if (ApplyWeatherKey(code) || ApplyNavigationKey(code) || ApplyDisplayKey(code))
            GetViewport().SetInputAsHandled();
    }

    private bool ApplyWeatherKey(Key code)
    {
        switch (code)
        {
            case Key.Key1:
                Station.SetWeather(WatchStation.SeaState.BlueHour);
                return true;
            case Key.Key2:
                Station.SetWeather(WatchStation.SeaState.Squall);
                return true;
            case Key.Key3:
                Station.SetWeather(WatchStation.SeaState.DeadCalm);
                return true;
            default: return false;
        }
    }

    private bool ApplyNavigationKey(Key code)
    {
        switch (code)
        {
            case Key.Bracketleft:
            case Key.Left:
                ChangeStop(-1);
                return true;
            case Key.Bracketright:
            case Key.Right:
                ChangeStop(1);
                return true;
            case Key.Tab:
                Rig.ToggleFlight();
                return true;
            case Key.G:
                Rig.ToggleWalk();
                return true;
            case Key.Escape:
                Rig.Frame(_points[_selected]);
                return true;
            default: return false;
        }
    }

    private bool ApplyDisplayKey(Key code)
    {
        switch (code)
        {
            case Key.L:
                Display.EmitSignal(FieldDisplay.SignalName.PowerRequested);
                return true;
            case Key.H:
                Display.Paint.SetOpen(false);
                Display.Visible = !Display.Visible;
                return true;
            case Key.F1:
                Display.ToggleHelp();
                return true;
            case Key.F2:
                SetValueStudy(!(bool)_paintFinish.GetShaderParameter("value_study"));
                return true;
            default:
                return false;
        }
    }
}
