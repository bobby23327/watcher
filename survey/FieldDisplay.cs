using Godot;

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

    public event System.Action<WeatherProcess> ProcessRequested;
    public event System.Action AutomaticWeatherRequested;
    private Weather _weather;
    private Label _measured;
    private double _readingSeconds;
    public static readonly Godot.Collections.Array<string> WeatherLabels = new() { "海风", "狂风暴雨", "异常静海", "超级单体", "乳状云", "小雷雨云团" };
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
    public bool IsEditing => Visible && (Paint.Visible || _airToggle.ButtonPressed);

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
        BindEditors();
        GetNode<Button>("%Flight").Pressed += () => EmitSignal(SignalName.ModeRequested, (int)SurveyCamera.Mode.Fly);
        GetNode<Button>("%Walk").Pressed += () => EmitSignal(SignalName.ModeRequested, (int)SurveyCamera.Mode.Walk);
        BindClockRateControls();
        GetNode<Button>("%BeaconPower").Pressed += () => EmitSignal(SignalName.PowerRequested);
        AddWeatherButtons();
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
            if (open) Paint.SetOpen(false);
            if (!Paint.Visible) EmitSignal(SignalName.EditingChanged, open);
        };
        Paint.EditingChanged += open =>
        {
            if (open) _airToggle.ButtonPressed = false;
            if (!_airToggle.ButtonPressed) EmitSignal(SignalName.EditingChanged, open);
        };
        GetNode<Button>("%PaintToggle").Pressed += Paint.Toggle;
    }

    public void ToggleConditions() => _airToggle.ButtonPressed = !_airToggle.ButtonPressed;

    public void CloseEditor()
    {
        Paint.SetOpen(false);
        _airToggle.ButtonPressed = false;
    }

    private void AddWeatherButtons()
    {
        var choices = new ButtonGroup();
        for (int i = 0; i < WeatherLabels.Count; i++)
        {
            var button = new Button();
            button.Text = WeatherLabels[i];
            button.ToggleMode = true;
            button.FocusMode = Control.FocusModeEnum.None;
            button.ButtonGroup = choices;
            int weatherIndex = i;
            button.Pressed += () => EmitSignal(SignalName.WeatherRequested, weatherIndex);
            WeatherButtons.AddChild(button);
        }
    }

    public void Populate(Godot.Collections.Array<ObservationPoint> points)
    {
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
        foreach (Button button in WeatherButtons.GetChildren())
        {
            button.SetPressedNoSignal(_weather?.CurrentProcess == null && button.GetIndex() == (int)preset);
        }
    }

    public void BindPrograms(Weather weather)
    {
        _weather = weather;
        _measured = GetNode<Label>("%MeasuredWeather");
        var menu = GetNode<MenuButton>("%WeatherPrograms");
        var popup = menu.GetPopup();
        popup.AddItem("恢复自动天气", 0);
        popup.AddSeparator();
        for (int i = 0; i < weather.Processes.Count; i++)
            popup.AddItem(weather.Processes[i].DisplayName, i + 1);
        popup.IdPressed += id =>
        {
            if (id == 0) AutomaticWeatherRequested?.Invoke();
            else ProcessRequested?.Invoke(weather.Processes[(int)id - 1]);
        };
        void ShowProgram()
        {
            string mode = weather.ControlMode == WeatherControlMode.Automatic ? "自动" : "编排";
            menu.Text = weather.CurrentProcess == null ? $"调试 · {WeatherLabels[(int)weather.Preset]}"
                : $"{mode} · {weather.CurrentProcess.DisplayName} / {weather.CurrentStage.DisplayName}";
        }
        weather.ProgramChanged += ShowProgram;
        TreeExiting += () => weather.ProgramChanged -= ShowProgram;
        ShowProgram();
    }

    public override void _Process(double delta)
    {
        if (!Visible || _weather == null || !_airToggle.ButtonPressed) return;
        _readingSeconds -= delta;
        if (_readingSeconds > 0) return;
        _readingSeconds = 0.25;
        var camera = GetViewport().GetCamera3D();
        if (camera == null) return;
        var air = _weather.SampleAt(camera.GlobalPosition);
        _measured.Text = $"观测点  {air.WindFromDegrees:0}°  {air.WindSpeed:0.0} m/s  ·  {air.RainRate:0.0} mm/h";
    }

    public void BindConditions(Weather weather)
    {
        BindOffshoreRise(weather);
        var dial = GetNode<WindDirectionDial>("%WindDial");
        var direction = GetNode<SpinBox>("%WindFrom");
        var speed = GetNode<SpinBox>("%WindSpeed");
        var rain = GetNode<SpinBox>("%RainRate");
        speed.Share(GetNode<HSlider>("%WindSlider"));
        rain.Share(GetNode<HSlider>("%RainSlider"));
        void SetBearing(double degrees) => weather.SetConditions(new AirConditions(
            (float)degrees, weather.TargetConditions.WindSpeed, weather.TargetConditions.RainRate));
        void Show(AirConditions air)
        {
            dial.SetBearing(air.WindFromDegrees);
            direction.SetValueNoSignal(air.WindFromDegrees);
            speed.SetValueNoSignal(air.WindSpeed);
            rain.SetValueNoSignal(air.RainRate);
        }
        Show(weather.TargetConditions);
        weather.TargetConditionsChanged += Show;
        dial.BearingSelected += degrees => SetBearing(degrees);
        direction.ValueChanged += SetBearing;
        speed.ValueChanged += metersPerSecond => weather.SetConditions(new AirConditions(
            weather.TargetConditions.WindFromDegrees, (float)metersPerSecond, weather.TargetConditions.RainRate));
        rain.ValueChanged += millimetersPerHour => weather.SetConditions(new AirConditions(
            weather.TargetConditions.WindFromDegrees, weather.TargetConditions.WindSpeed, (float)millimetersPerHour));
    }

    private void BindOffshoreRise(Weather weather)
    {
        var number = GetNode<SpinBox>("%OffshoreRise");
        number.MaxValue = Ocean.MaxOffshoreRiseM;
        number.Share(GetNode<HSlider>("%OffshoreRiseSlider"));
        number.SetValueNoSignal(weather.OffshoreRiseMeters);
        number.ValueChanged += meters => weather.OffshoreRiseMeters = (float)meters;
    }

    public void ShowMode(SurveyCamera.Mode mode)
    {
        GetNode<Label>("%CameraMode").Text = CameraLabels[(int)mode];
    }

    public void ShowTime(int minute)
    {
        GetNode<Label>("%ClockFace").Text = string.Format("{0:D2}:{1:D2}", Mathf.FloorToInt((float)minute / 60.0f), minute % 60);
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
