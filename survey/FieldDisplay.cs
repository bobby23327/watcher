using Godot;

[GlobalClass]
public partial class FieldDisplay : CanvasLayer
{
    [Signal]
    public delegate void StopRequestedEventHandler(int step);

    [Signal]
    public delegate void StopSelectedEventHandler(int index);

    [Signal]
    public delegate void WeatherRequestedEventHandler(WatchStation.SeaState state);

    [Signal]
    public delegate void ClockRateRequestedEventHandler(IslandClock.Rate rate);

    [Signal]
    public delegate void PowerRequestedEventHandler();

    [Signal]
    public delegate void ModeRequestedEventHandler(SurveyCamera.Mode mode);

    public static readonly Godot.Collections.Array<string> WeatherLabels = new() { "海风", "狂风暴雨", "异常静海" };
    public static readonly Godot.Collections.Array<string> CameraLabels = new() { "观测", "飞行", "步行" };
    public OilPaintPanel Paint { get; private set; }
    public HBoxContainer WeatherButtons { get; private set; }
    public Label Title { get; private set; }
    public MenuButton IndexMenu { get; private set; }
    public PanelContainer Controls { get; private set; }

    public override void _Ready()
    {
        Paint = GetNode<OilPaintPanel>("%OilPaintPanel");
        WeatherButtons = GetNode<HBoxContainer>("%WeatherButtons");
        Title = GetNode<Label>("%StationTitle");
        IndexMenu = GetNode<MenuButton>("%PositionIndex");
        Controls = GetNode<PanelContainer>("%Controls");
        GetNode<Button>("%Previous").Pressed += () => EmitSignal(SignalName.StopRequested, -1);
        GetNode<Button>("%Next").Pressed += () => EmitSignal(SignalName.StopRequested, 1);
        IndexMenu.GetPopup().IdPressed += id => EmitSignal(SignalName.StopSelected, (int)id);
        GetNode<Button>("%Help").Pressed += ToggleHelp;
        GetNode<Button>("%PaintToggle").Pressed += Paint.Toggle;
        GetNode<Button>("%Flight").Pressed += () => EmitSignal(SignalName.ModeRequested, (int)SurveyCamera.Mode.Fly);
        GetNode<Button>("%Walk").Pressed += () => EmitSignal(SignalName.ModeRequested, (int)SurveyCamera.Mode.Walk);
        GetNode<OptionButton>("%ClockRate").ItemSelected += id => EmitSignal(SignalName.ClockRateRequested, (int)id);
        GetNode<Button>("%BeaconPower").Pressed += () => EmitSignal(SignalName.PowerRequested);
        AddWeatherButtons();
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

    public void ShowWeather(WatchStation.SeaState state)
    {
        foreach (Button button in WeatherButtons.GetChildren())
        {
            button.SetPressedNoSignal(button.GetIndex() == (int)state);
        }
    }

    public void ShowMode(SurveyCamera.Mode mode)
    {
        GetNode<Label>("%CameraMode").Text = CameraLabels[(int)mode];
    }

    public void ShowTime(int minute)
    {
        GetNode<Label>("%ClockFace").Text = string.Format("{0:D2}:{1:D2}", Mathf.FloorToInt((float)minute / 60.0f), minute % 60);
    }

    public void ShowRate(IslandClock.Rate rate)
    {
        GetNode<OptionButton>("%ClockRate").Select((int)rate);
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
