using Godot;
using System;
using System.Collections.Generic;

[GlobalClass]
public partial class FieldDisplay : CanvasLayer
{
    [Signal]
    public delegate void StopRequestedEventHandler(int step);

    [Signal]
    public delegate void StopSelectedEventHandler(int index);

    [Signal]
    public delegate void WeatherRequestedEventHandler(WeatherPreset preset);

    [Signal]
    public delegate void ClockRateRequestedEventHandler(double multiplier);

    [Signal]
    public delegate void PowerRequestedEventHandler();

    [Signal]
    public delegate void ModeRequestedEventHandler(SurveyCamera.Mode mode);

    [Signal]
    public delegate void EditingChangedEventHandler(bool open);

    public event Action<WeatherProcess> ProcessRequested;
    public event Action AutomaticWeatherRequested;
    internal event Action<float, float> WindRequested;
    internal event Action<float> RainRequested;
    internal event Action<float> OffshoreRiseRequested;
    internal event Action<bool> SquareSeaRequested;
    internal event Action<SpecialWave> WaveRequested;
    private Button _cleanup, _rogue, _clapotis;
    private CheckButton _squareSea;
    private Weather _weather;
    private Label _measured;
    private MenuButton _programMenu;
    private WindDirectionDial _dial;
    private SpinBox _direction, _speed, _rain, _rise;
    private double _readingSeconds;
    private readonly Dictionary<WeatherPreset, Button> _previewButtons = new();
    public static readonly Godot.Collections.Array<string> CameraLabels = new() { "观测", "飞行", "步行" };
    public OilPaintPanel Paint { get; private set; }
    public GridContainer WeatherButtons { get; private set; }
    public Label Title { get; private set; }
    public MenuButton IndexMenu { get; private set; }
    public PanelContainer Controls { get; private set; }
    // A logarithmic scale needs a positive lower bound, including when the clock is paused.
    private const double ClockSliderOffset = 1.0;
    private HSlider _clockRateSlider;
    private SpinBox _clockRateNumber;
    private Button _airToggle;
    private bool _editing;
    public bool IsEditing => Visible && (Paint.Visible || _airToggle.ButtonPressed || EditingDaylight);

    public override void _Ready()
    {
        Paint = GetNode<OilPaintPanel>("%OilPaintPanel");
        WeatherButtons = GetNode<GridContainer>("%WeatherButtons");
        Title = GetNode<Label>("%StationTitle");
        IndexMenu = GetNode<MenuButton>("%PositionIndex");
        Controls = GetNode<PanelContainer>("%Controls");
        GetNode<Button>("%Previous").Pressed += () => EmitSignal(SignalName.StopRequested, -1);
        GetNode<Button>("%Next").Pressed += () => EmitSignal(SignalName.StopRequested, 1);
        IndexMenu.GetPopup().IdPressed += id => EmitSignal(SignalName.StopSelected, (int)id);
        GetNode<Button>("%Help").Pressed += ToggleHelp;
        BindDaylightWidgets();
        BindEditors();
        GetNode<Button>("%Flight").Pressed += () => EmitSignal(SignalName.ModeRequested, (int)SurveyCamera.Mode.Fly);
        GetNode<Button>("%Walk").Pressed += () => EmitSignal(SignalName.ModeRequested, (int)SurveyCamera.Mode.Walk);
        BindClockRateControls();
        GetNode<Button>("%BeaconPower").Pressed += () => EmitSignal(SignalName.PowerRequested);
        BindWeatherWidgets();
    }

    private void BindClockRateControls()
    {
        _clockRateNumber = GetNode<SpinBox>("%ClockRate");
        _clockRateSlider = GetNode<HSlider>("%ClockRateSlider");
        _clockRateNumber.MaxValue = IslandClock.MaxRate;
        _clockRateSlider.MinValue = ClockSliderOffset;
        _clockRateSlider.MaxValue = IslandClock.MaxRate + ClockSliderOffset;
        _clockRateSlider.Step = _clockRateNumber.Step;
        _clockRateSlider.ValueChanged += value => EmitSignal(SignalName.ClockRateRequested, value - ClockSliderOffset);
        _clockRateNumber.ValueChanged += multiplier => EmitSignal(SignalName.ClockRateRequested, multiplier);
        GetNode<Button>("%StandardRate").Pressed += () => EmitSignal(SignalName.ClockRateRequested, IslandClock.StandardRate);
    }

    private void BindEditors()
    {
        _airToggle = GetNode<Button>("%AirToggle");
        var settings = GetNode<Control>("%AirSettings");
        _airToggle.Toggled += open =>
        {
            settings.Visible = open;
            if (open)
            {
                Paint.SetOpen(false);
                CloseDaylightEditor();
            }
            PublishEditingState();
        };
        Paint.EditingChanged += open =>
        {
            if (open)
            {
                _airToggle.ButtonPressed = false;
                CloseDaylightEditor();
            }
            PublishEditingState();
        };
        GetNode<Button>("%PaintToggle").Pressed += Paint.Toggle;
    }

    public void ToggleConditions() => _airToggle.ButtonPressed = !_airToggle.ButtonPressed;

    internal void ShowSquareSea(bool requested) => _squareSea.SetPressedNoSignal(requested);

    public void CloseEditor()
    {
        Paint.SetOpen(false);
        _airToggle.ButtonPressed = false;
        CloseDaylightEditor();
    }

    private void PublishEditingState()
    {
        bool editing = IsEditing;
        if (editing == _editing) return;
        _editing = editing;
        EmitSignal(SignalName.EditingChanged, editing);
    }

    private void PopulatePreviews(Weather weather)
    {
        foreach (var item in _previewButtons.Values)
        {
            WeatherButtons.RemoveChild(item);
            item.QueueFree();
        }
        _previewButtons.Clear();
        var choices = new ButtonGroup();
        foreach (var preview in weather.Previews)
        {
            var preset = preview.Preset;
            var button = new Button
            {
                Text = preview.DisplayName, ToggleMode = true,
                FocusMode = Control.FocusModeEnum.None, ButtonGroup = choices
            };
            button.Pressed += () => EmitSignal(SignalName.WeatherRequested, (int)preset);
            _previewButtons.Add(preset, button);
            WeatherButtons.AddChild(button);
        }
    }

    public void Populate(Godot.Collections.Array<ObservationPoint> points)
    {
        IndexMenu.GetPopup().Clear();
        for (int i = 0; i < points.Count; i++)
        {
            IndexMenu.GetPopup().AddRadioCheckItem(points[i].Title, i);
        }
    }

    public void ShowStop(ObservationPoint point, int index, int count)
    {
        Title.Text = point.Title;
        IndexMenu.Text = string.Format("{0:D2} / {1:D2}", index + 1, count);
        for (int i = 0; i < count; i++)
        {
            IndexMenu.GetPopup().SetItemChecked(i, i == index);
        }
    }

    public void ShowWeather(WeatherPreset preset)
    {
        foreach (var (key, button) in _previewButtons)
            button.SetPressedNoSignal(_weather?.CurrentProcess == null && key == preset);
    }

    internal void BindWeather(Weather weather)
    {
        ArgumentNullException.ThrowIfNull(weather);
        if (_weather != null) throw new InvalidOperationException("The display already observes a weather source.");
        _weather = weather;
        PopulatePreviews(weather);
        PopulatePrograms();
        _rise.SetValueNoSignal(weather.OffshoreRiseMeters);
        ShowSquareSea(weather.Sea.SquareSeaPreview);
        ShowWaveEvents();
        ShowConditions(weather.TargetConditions);
        ShowProgram();
        weather.ProgramChanged += ShowProgram;
        weather.TargetConditionsChanged += ShowConditions;
        weather.TreeExiting += UnbindWeather;
    }

    private void PopulatePrograms()
    {
        var popup = _programMenu.GetPopup();
        popup.Clear();
        popup.AddItem("恢复自动天气", 0);
        popup.AddSeparator();
        for (int i = 0; i < _weather.Processes.Count; i++)
            popup.AddItem(_weather.Processes[i].DisplayName, i + 1);
    }

    private void SelectProgram(long id)
    {
        if (id == 0) AutomaticWeatherRequested?.Invoke();
        else ProcessRequested?.Invoke(_weather.Processes[(int)id - 1]);
    }

    private void ShowProgram()
    {
        string mode = _weather.ControlMode == WeatherControlMode.Automatic ? "自动" : "编排";
        _programMenu.Text = _weather.CurrentProcess == null ? $"调试 · {_previewButtons[_weather.Preset].Text}"
            : $"{mode} · {_weather.CurrentProcess.DisplayName} / {_weather.CurrentStage.DisplayName}";
    }

    internal void UnbindWeather()
    {
        if (_weather == null) return;
        _weather.ProgramChanged -= ShowProgram;
        _weather.TargetConditionsChanged -= ShowConditions;
        if (IsInstanceValid(_weather)) _weather.TreeExiting -= UnbindWeather;
        _weather = null;
    }

    public override void _ExitTree() => UnbindWeather();

    public override void _Process(double delta)
    {
        if (!Visible || _weather == null || !_airToggle.ButtonPressed) return;
        _readingSeconds -= delta;
        if (_readingSeconds > 0) return;
        _readingSeconds = 0.25;
        ShowWaveEvents();
        var camera = GetViewport().GetCamera3D();
        if (camera == null) return;
        var air = _weather.SampleAt(camera.GlobalPosition);
        _measured.Text = $"观测点  {air.WindFromDegrees:0}°  {air.WindSpeed:0.0} m/s  ·  {air.RainRate:0.0} mm/h";
    }

    private void BindWeatherWidgets()
    {
        _measured = GetNode<Label>("%MeasuredWeather");
        _programMenu = GetNode<MenuButton>("%WeatherPrograms");
        _programMenu.GetPopup().IdPressed += SelectProgram;
        _squareSea = GetNode<CheckButton>("%SquareSea");
        _squareSea.Toggled += enabled => SquareSeaRequested?.Invoke(enabled);
        _cleanup = WaveButton("%CleanupSet", SpecialWave.CleanupSet);
        _rogue = WaveButton("%RogueWave", SpecialWave.RogueWave);
        _clapotis = WaveButton("%Clapotis", SpecialWave.Clapotis);
        _dial = GetNode<WindDirectionDial>("%WindDial");
        _direction = GetNode<SpinBox>("%WindFrom");
        _speed = GetNode<SpinBox>("%WindSpeed");
        _rain = GetNode<SpinBox>("%RainRate");
        _rise = GetNode<SpinBox>("%OffshoreRise");
        _speed.Share(GetNode<HSlider>("%WindSlider"));
        _rain.Share(GetNode<HSlider>("%RainSlider"));
        _rise.MaxValue = Ocean.MaxOffshoreRiseM;
        _rise.Share(GetNode<HSlider>("%OffshoreRiseSlider"));
        _dial.BearingSelected += degrees => SetBearing(degrees);
        _direction.ValueChanged += SetBearing;
        _speed.ValueChanged += speed => WindRequested?.Invoke(_weather.TargetConditions.WindFromDegrees, (float)speed);
        _rain.ValueChanged += rain => RainRequested?.Invoke((float)rain);
        _rise.ValueChanged += rise => OffshoreRiseRequested?.Invoke((float)rise);
    }

    private Button WaveButton(string path, SpecialWave wave)
    {
        var button = GetNode<Button>(path);
        button.Pressed += () => WaveRequested?.Invoke(wave);
        return button;
    }

    internal void ShowWaveEvents()
    {
        var sea = _weather.Sea;
        var waves = sea.SpecialWaves;
        _cleanup.Disabled = !sea.CanStartWave || waves.Active(SpecialWave.CleanupSet);
        _rogue.Disabled = !sea.CanStartWave || waves.Active(SpecialWave.RogueWave);
        _clapotis.Disabled = !sea.CanStartWave;
        _clapotis.Text = waves.Active(SpecialWave.Clapotis) ? "停止驻波" : "驻波";
        _cleanup.Text = waves.Active(SpecialWave.CleanupSet) ? $"浪群 {waves.Remaining(SpecialWave.CleanupSet):0}s" : "拍岸浪群";
        float focus = waves.Remaining(SpecialWave.RogueWave) - RogueWave.FocusLeadSeconds;
        _rogue.Text = !waves.Active(SpecialWave.RogueWave) ? "疯狗浪" : focus > 0 ? $"聚焦 {focus:0}s" : "浪峰消散中";
    }

    internal void ShowWaveNotice(string message)
    {
        var notice = GetNode<Label>("%WaveNotice");
        notice.Text = message;
        notice.Visible = message.Length > 0;
    }

    private void SetBearing(double degrees) => WindRequested?.Invoke((float)degrees, _weather.TargetConditions.WindSpeed);

    private void ShowConditions(AirConditions air)
    {
        _dial.SetBearing(air.WindFromDegrees);
        _direction.SetValueNoSignal(air.WindFromDegrees);
        _speed.SetValueNoSignal(air.WindSpeed);
        _rain.SetValueNoSignal(air.RainRate);
    }

    public void ShowMode(SurveyCamera.Mode mode)
    {
        GetNode<Label>("%CameraMode").Text = CameraLabels[(int)mode];
    }

    public void ShowTime(int minute)
    {
        GetNode<Label>("%ClockFace").Text = $"岛时 {FormatHour(minute)}";
    }

    public void ShowRate(double multiplier)
    {
        _clockRateNumber.SetValueNoSignal(multiplier);
        _clockRateSlider.SetValueNoSignal(multiplier + ClockSliderOffset);
    }

    public void ShowBeacon(bool enabled)
    {
        GetNode<Button>("%BeaconPower").Text = enabled ? "主灯亮" : "主灯灭";
        GetNode<Button>("%BeaconPower").SetPressedNoSignal(enabled);
    }

    public void ToggleHelp()
    {
        Controls.Visible = !Controls.Visible;
    }
}
