using Godot;
using System;
using System.Linq;

public partial class SurveyControls : Node
{
    private WatchStation _station;
    private SurveyCamera _rig;
    private FieldDisplay _display;
    private ShaderMaterial _paintFinish;
    private readonly Godot.Collections.Array<ObservationPoint> _points = new();
    private int _selected;

    internal void Bind(WatchStation station, SurveyCamera rig, FieldDisplay display,
        Node3D viewpoints, ShaderMaterial paintFinish)
    {
        _station = station;
        _rig = rig;
        _display = display;
        _paintFinish = paintFinish;
        LoadViewpoints(viewpoints);
        BindPaint();
        _display.EditingChanged += _rig.SetPanelEditing;
        BindWatchControls();
        BindNavigation();
        ChangeStop(0);
    }

    private void BindPaint()
    {
        var effects = _rig.Camera.Compositor?.CompositorEffects.OfType<OilPaintEffect>().ToArray();
        if (effects is not { Length: 1 })
            throw new InvalidOperationException("The survey lens requires exactly one oil paint effect.");
        _display.Paint.Bind(effects[0]);
    }

    private void BindNavigation()
    {
        _display.Populate(_points);
        _display.StopRequested += ChangeStop;
        _display.StopSelected += SelectStop;
        _display.ModeRequested += ChangeMode;
        _rig.ModeChanged += _display.ShowMode;
    }

    private void LoadViewpoints(Node3D viewpoints)
    {
        foreach (var child in viewpoints.GetChildren())
        {
            if (child is not ObservationPoint point)
                throw new InvalidOperationException("Each tour stop must be an ObservationPoint.");
            point.Attach(_station);
            _points.Add(point);
        }
        if (_points.Count == 0)
            throw new InvalidOperationException("The island survey requires a starting viewpoint.");
    }

    private void BindWatchControls()
    {
        var beacon = _station.RequireFixture<LighthouseBeacon>("lighthouse_beacon");
        _display.ClockRateRequested += SetClockRate;
        _display.WeatherRequested += SetWeather;
        _display.BindConditions(_station.Ocean);
        _display.ProcessRequested += process => _station.Ocean.PlayProcess(process);
        _display.AutomaticWeatherRequested += _station.Ocean.ResumeAutomatic;
        _display.BindPrograms(_station.Ocean);
        _station.Ocean.PresetChanged += _display.ShowWeather;
        _display.ShowWeather(_station.Ocean.Preset);
        _station.Clock.MinuteChanged += _display.ShowTime;
        _station.Clock.RateMultiplierChanged += _display.ShowRate;
        _display.PowerRequested += () => beacon.Powered = !beacon.Powered;
        beacon.PowerChanged += _display.ShowBeacon;
        _display.ShowTime(_station.Clock.MinuteOfDay);
        _display.ShowRate(_station.Clock.RateMultiplier);
        _display.ShowBeacon(beacon.Powered);
    }

    private void SetClockRate(double multiplier)
    {
        if (_station.Clock.SetRateMultiplier(multiplier) != Error.Ok)
            throw new ArgumentOutOfRangeException(nameof(multiplier), multiplier, "Invalid island clock multiplier.");
    }

    private void SetWeather(WeatherPreset preset)
    {
        if (_station.Ocean.Preset == preset)
        {
            _station.Ocean.SelectPreset(preset);
            return;
        }
        if (_station.SetWeatherPreset(preset) != Error.Ok)
            throw new ArgumentOutOfRangeException(nameof(preset));
    }

    internal void SetActive(bool active)
    {
        if (!active && ProcessMode != ProcessModeEnum.Disabled)
        {
            _display.CloseEditor();
            _rig.Frame(_rig.Stop);
        }
        var mode = active ? ProcessModeEnum.Inherit : ProcessModeEnum.Disabled;
        ProcessMode = mode;
        _rig.ProcessMode = mode;
        _display.Visible = active;
        if (active)
            _rig.Camera.MakeCurrent();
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
        _rig.Frame(_points[_selected]);
        _display.ShowStop(_points[_selected], _selected, _points.Count);
    }

    private void ChangeMode(SurveyCamera.Mode mode)
    {
        switch (mode)
        {
            case SurveyCamera.Mode.Fly:
                _rig.ToggleFlight();
                break;
            case SurveyCamera.Mode.Walk:
                _rig.ToggleWalk();
                break;
            case SurveyCamera.Mode.Observe:
                _rig.Frame(_points[_selected]);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown survey camera mode.");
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
            case Key.V when !key.CtrlPressed && !key.MetaPressed && !key.AltPressed:
                _display.Show();
                _display.ToggleConditions();
                break;
            case Key.F3:
                _display.Show();
                _display.Paint.Toggle();
                break;
            case Key.F4:
                _display.Paint.ToggleFilter();
                break;
            case Key.Escape:
                if (!_display.IsEditing)
                    return;
                _display.CloseEditor();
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
        if (code < Key.Key1 || code > Key.Key6) return false;
        SetWeather((WeatherPreset)(code - Key.Key1));
        return true;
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
                _rig.ToggleFlight();
                return true;
            case Key.G:
                _rig.ToggleWalk();
                return true;
            case Key.Escape:
                _rig.Frame(_points[_selected]);
                return true;
            default: return false;
        }
    }

    private bool ApplyDisplayKey(Key code)
    {
        switch (code)
        {
            case Key.L:
                _display.EmitSignal(FieldDisplay.SignalName.PowerRequested);
                return true;
            case Key.H:
                _display.CloseEditor();
                _display.Visible = !_display.Visible;
                return true;
            case Key.F1:
                _display.ToggleHelp();
                return true;
            case Key.F2:
                SetValueStudy(!(bool)_paintFinish.GetShaderParameter("value_study"));
                return true;
            default:
                return false;
        }
    }
}
