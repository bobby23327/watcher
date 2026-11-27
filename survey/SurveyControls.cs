using Godot;
using System;

public partial class SurveyControls : Node3D
{
    private IslandVisit _visit;
    private LighthouseBeacon _beacon;
    private CoastalSubmersion _water;
    private FieldDisplay _display;
    public SurveyCamera Rig { get; private set; }
    public Node3D Viewpoints { get; private set; }
    public FieldDisplay Display => _display ?? throw new InvalidOperationException("The survey has no attached display.");
    public bool IsEditing => _display?.IsEditing == true;
    private readonly Godot.Collections.Array<ObservationPoint> _points = new();
    private int _selected;

    internal void Bind(IslandVisit visit)
    {
        ArgumentNullException.ThrowIfNull(visit);
        if (_visit != null) throw new InvalidOperationException("The survey is already attached to a visit.");
        var station = visit.Station;
        Rig = GetNode<SurveyCamera>("SurveyCamera");
        Viewpoints = GetNode<Node3D>("Viewpoints");
        LoadViewpoints(station);
        var spawn = GetNode<ObservationPoint>("DefaultWalkStart");
        spawn.Attach(station);
        _beacon = station.RequireFixture<LighthouseBeacon>("lighthouse_beacon");
        _water = station.GetNode<CoastalSubmersion>("Submersion");
        Rig.BindWorld(spawn, station.SeaHeightAt);
        Rig.Camera.Compositor = visit.BaseCompositor;
        _visit = visit;
        Rig.CameraRelocated += _water.CameraRelocated;
        station.TreeExiting += Unbind;
        try { AttachDisplay(GetNode<FieldDisplay>("FieldDisplay")); }
        catch { Unbind(); throw; }
    }

    private void LoadViewpoints(WatchStation station)
    {
        _points.Clear();
        foreach (var child in Viewpoints.GetChildren())
        {
            if (child is not ObservationPoint point)
                throw new InvalidOperationException("Each tour stop must be an ObservationPoint.");
            point.Attach(station);
            _points.Add(point);
        }
        if (_points.Count == 0)
            throw new InvalidOperationException("The island survey requires a starting viewpoint.");
    }

    public void AttachDisplay(FieldDisplay display)
    {
        ArgumentNullException.ThrowIfNull(display);
        if (_visit == null || !display.IsNodeReady() || display.GetParent() != this)
            throw new InvalidOperationException("Add the ready display to a bound survey before attaching it.");
        if (_display != null) throw new InvalidOperationException("Detach the current display before attaching another.");
        display.Populate(_points);
        display.Paint.Bind(_visit);
        display.BindWeather(_visit.Station.Ocean);
        display.BindDaylight(_visit.Station.Clock);
        _display = display;
        ConnectControls();
        ConnectReadouts();
        display.Visible = ProcessMode != ProcessModeEnum.Disabled;
        display.ShowStop(_points[_selected], _selected, _points.Count);
        display.TreeExiting += DetachDisplay;
    }

    private void ConnectControls()
    {
        _display.EditingChanged += Rig.SetPanelEditing;
        _display.StopRequested += ChangeStop;
        _display.StopSelected += SelectStop;
        _display.ModeRequested += ChangeMode;
        _display.ClockRateRequested += SetClockRate;
        _display.WeatherRequested += SetWeather;
        _display.ProcessRequested += PlayProcess;
        _display.AutomaticWeatherRequested += _visit.Station.Ocean.ResumeAutomatic;
        _display.PowerRequested += TogglePower;
        _display.WindRequested += _visit.Station.Ocean.SetWindOverride;
        _display.RainRequested += _visit.Station.Ocean.SetRainOverride;
        _display.OffshoreRiseRequested += SetOffshoreRise;
        _display.SquareSeaRequested += SetSquareSea;
        _display.WaveRequested += TriggerWave;
    }

    private void ConnectReadouts()
    {
        var station = _visit.Station;
        Rig.ModeChanged += _display.ShowMode;
        station.Ocean.PresetChanged += _display.ShowWeather;
        station.Clock.MinuteChanged += _display.ShowTime;
        station.Clock.RateMultiplierChanged += _display.ShowRate;
        _beacon.PowerChanged += _display.ShowBeacon;
        _display.ShowMode(Rig.CurrentMode);
        _display.ShowWeather(station.Ocean.Preset);
        _display.ShowTime(station.Clock.MinuteOfDay);
        _display.ShowRate(station.Clock.RateMultiplier);
        _display.ShowBeacon(_beacon.Powered);
    }

    private void DetachDisplay()
    {
        if (_display == null) return;
        var station = _visit.Station;
        _display.TreeExiting -= DetachDisplay;
        _display.EditingChanged -= Rig.SetPanelEditing;
        _display.StopRequested -= ChangeStop;
        _display.StopSelected -= SelectStop;
        _display.ModeRequested -= ChangeMode;
        _display.ClockRateRequested -= SetClockRate;
        _display.WeatherRequested -= SetWeather;
        _display.ProcessRequested -= PlayProcess;
        _display.AutomaticWeatherRequested -= station.Ocean.ResumeAutomatic;
        _display.PowerRequested -= TogglePower;
        _display.WindRequested -= station.Ocean.SetWindOverride;
        _display.RainRequested -= station.Ocean.SetRainOverride;
        _display.OffshoreRiseRequested -= SetOffshoreRise;
        _display.SquareSeaRequested -= SetSquareSea;
        _display.WaveRequested -= TriggerWave;
        DisconnectReadouts(station);
        if (_display.IsEditing && IsInstanceValid(Rig) && Rig.Camera.Current) Rig.SetPanelEditing(false);
        _display.UnbindWeather();
        _display.UnbindDaylight();
        _display.Paint.Unbind();
        _display = null;
    }

    private void DisconnectReadouts(WatchStation station)
    {
        if (IsInstanceValid(Rig)) Rig.ModeChanged -= _display.ShowMode;
        station.Ocean.PresetChanged -= _display.ShowWeather;
        if (IsInstanceValid(station.Clock))
        {
            station.Clock.MinuteChanged -= _display.ShowTime;
            station.Clock.RateMultiplierChanged -= _display.ShowRate;
        }
        if (IsInstanceValid(_beacon)) _beacon.PowerChanged -= _display.ShowBeacon;
    }

    private void Unbind()
    {
        if (_visit == null) return;
        if (IsInstanceValid(_visit.Station.Ocean.Sea)) ClearPreview();
        DetachDisplay();
        if (IsInstanceValid(_visit.Station.Clock) && _visit.Station.Clock.IsInsideTree())
            _visit.Station.Clock.ClearDaylightPreview();
        if (IsInstanceValid(Rig)) Rig.CameraRelocated -= _water.CameraRelocated;
        _visit.Station.TreeExiting -= Unbind;
        _visit = null;
        ProcessMode = ProcessModeEnum.Disabled;
    }

    public override void _ExitTree() => Unbind();

    private void SetOffshoreRise(float rise) => _visit.Station.Ocean.OffshoreRiseMeters = rise;
    private void SetSquareSea(bool enabled) => _visit.Station.Ocean.Sea.SquareSeaPreview = enabled;

    private void ClearPreview()
    {
        SetSquareSea(false);
        _visit.Station.Ocean.Sea.ClearSpecialWaves();
    }

    private void TriggerWave(SpecialWave wave)
    {
        var sea = _visit.Station.Ocean.Sea;
        _display.ShowWaveNotice("");
        if (wave == SpecialWave.Clapotis && sea.SpecialWaves.Active(wave)) sea.StopWave(wave);
        else if (sea.TryStartWave(wave, sea.WaveAim(Rig.Camera), out var site))
        {
            var center = wave == SpecialWave.Clapotis ? Clapotis.JetSource(sea.SpecialWaves.Parameters(wave)) : site.Position;
            var target = sea.ToGlobal(new Vector3(center.X, 0, center.Y));
            target.Y = sea.SampleHeight(new Vector2(target.X, target.Z));
            var heading = sea.GlobalBasis * new Vector3(site.Direction.X, 0, site.Direction.Y);
            Rig.FrameWave(target, heading, wave, sea.SampleHeight);
        }
        else if (sea.CanStartWave && !sea.SpecialWaves.Active(wave))
            _display.ShowWaveNotice(wave == SpecialWave.Clapotis ? "当前水线没有迎浪岩壁。" : "当前水线没有连通的浅水沙岸。");
        _display.ShowWaveEvents();
    }
    private void PlayProcess(WeatherProcess process) => _visit.Station.Ocean.PlayProcess(process);
    private void TogglePower() => _beacon.Powered = !_beacon.Powered;

    private void SetClockRate(double multiplier)
    {
        if (_visit.Station.Clock.SetRateMultiplier(multiplier) != Error.Ok)
            throw new ArgumentOutOfRangeException(nameof(multiplier), multiplier, "Invalid island clock multiplier.");
    }

    private void SetWeather(WeatherPreset preset) => _visit.Station.Ocean.ReplayPreview(preset);

    internal void SetActive(bool active)
    {
        ProcessMode = active ? ProcessModeEnum.Inherit : ProcessModeEnum.Disabled;
        if (_display != null) _display.Visible = active;
        if (active)
        {
            Rig.Camera.MakeCurrent();
            SelectStop(_selected);
        }
        else
        {
            ClearPreview();
            _display?.ShowSquareSea(false);
            _display?.ShowWaveNotice("");
            _display?.CloseEditor();
            Rig.Walker.SetLoadBearing(false);
        }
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
        _display?.ShowStop(_points[_selected], _selected, _points.Count);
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
            default:
                throw new ArgumentOutOfRangeException(nameof(mode), mode, "Unknown survey camera mode.");
        }
    }

    public override void _Input(InputEvent @event)
    {
        if (_display == null || @event is not InputEventKey key || !key.Pressed || key.Echo)
            return;
        if (_display.EditingDaylight && key.PhysicalKeycode != Key.Escape) return;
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
        if (_display == null || @event is not InputEventKey key || !key.Pressed || key.Echo)
            return;
        if (_display.EditingDaylight) return;
        var code = key.PhysicalKeycode;
        if (ApplyWeatherKey(code) || ApplyNavigationKey(code) || ApplyDisplayKey(code))
            GetViewport().SetInputAsHandled();
    }

    private bool ApplyWeatherKey(Key code)
    {
        if (code < Key.Key1 || code > Key.Key9) return false;
        int slot = (int)(code - Key.Key1);
        var previews = _visit.Station.Ocean.Previews;
        if (slot >= previews.Count) return false;
        SetWeather(previews[slot].Preset);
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
                _visit.SetValueStudy(!_visit.ValueStudy);
                return true;
            default:
                return false;
        }
    }
}
