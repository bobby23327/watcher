using Godot;
using System;
using System.Collections.Generic;
using Watcher.Domain.Weather;

public partial class RuntimeDebugConsole
{
    private const int PresetColumns = 2;
    private const int FirstProcessId = 1;
    private const float CompassSize = 112;
    private const int FullBearing = 360;
    private const int MaximumRainRate = 100;
    private const double AirStep = 0.1;

    private Weather Weather => _visit.Station.Ocean;
    private Label _weatherStatus, _measuredWeather;
    private MenuButton _weatherPrograms;
    private WindDirectionDial _windDial;
    private SpinBox _direction, _windSpeed, _rainRate;
    private readonly Dictionary<WeatherPreset, Button> _presetButtons = new();

    private void BuildWeather(VBoxContainer page)
    {
        _weatherStatus = AddReading(page, "WeatherStatus");
        BuildWeatherCatalog(page);
        BuildAirInputs(page);
        _measuredWeather = AddReading(page, "MeasuredWeather");
        Index(Page.Weather, _measuredWeather, "镜头实测", "风向 风速 雨率 读数 气象");
    }

    private void BuildWeatherCatalog(VBoxContainer page)
    {
        var presets = new GridContainer { Name = "WeatherPresets", Columns = PresetColumns };
        page.AddChild(presets);
        foreach (var preview in Weather.Previews)
        {
            var button = AddButton(presets, $"WeatherPreset{preview.Preset}", preview.DisplayName, () => ReplayWeather(preview));
            button.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
            button.ToggleMode = true;
            _presetButtons.Add(preview.Preset, button);
            Index(Page.Weather, button, preview.DisplayName, $"天气快照 重演 {preview.Preset}");
        }

        var queue = AddRow(page);
        BuildWeatherProgramMenu(queue);
        var automatic = AddButton(queue, "ResumeAutomaticWeather", "恢复自动", ResumeAutomaticWeather);
        Index(Page.Weather, automatic, "恢复自动天气", "重置 风雨 自动调度");
    }

    private void BuildWeatherProgramMenu(HBoxContainer queue)
    {
        _weatherPrograms = new MenuButton
        {
            Name = "WeatherPrograms", Text = "编排过程…", SizeFlagsHorizontal = Control.SizeFlags.ExpandFill
        };
        queue.AddChild(_weatherPrograms);
        _menus.Add(_weatherPrograms);
        var popup = _weatherPrograms.GetPopup();
        for (int index = 0; index < Weather.Processes.Count; index++)
        {
            WeatherProcess process = Weather.Processes[index];
            popup.AddItem(process.DisplayName, index + FirstProcessId);
            Index(Page.Weather, _weatherPrograms, process.DisplayName, "编排过程 重演 天气");
        }
        popup.IdPressed += PlayWeatherProcess;
    }

    private void BuildAirInputs(VBoxContainer page)
    {
        var row = AddRow(page);
        _windDial = new WindDirectionDial
        {
            Name = "WindDial", CustomMinimumSize = new Vector2(CompassSize, CompassSize),
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter, TooltipText = "拖动指针调节来风方向"
        };
        row.AddChild(_windDial);
        var fields = AddColumn(row);
        fields.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _direction = AddNumber(fields, "WindFrom", "来风", "°", FullBearing, 1);
        _direction.TooltipText = "0° 北风，90° 东风，180° 南风，270° 西风";
        _direction.ValueChanged += degrees => SetWindBearing((float)degrees, report: true);
        _windDial.BearingSelected += degrees => SetWindBearing(degrees, report: false);
        _windSpeed = AddNumber(fields, "WindSpeed", "风速", "m/s", WindReading.MaximumSpeed, AirStep);
        BindQuantity(_windSpeed, AddSlider(fields, "WindSlider"), SetWindSpeed, value => $"风速 {value:0.0} m/s");
        _rainRate = AddNumber(fields, "RainRate", "雨率", "mm/h", MaximumRainRate, AirStep);
        BindQuantity(_rainRate, AddSlider(fields, "RainSlider"), value => Weather.SetRainOverride((float)value),
            value => $"雨率 {value:0.0} mm/h");
        Index(Page.Weather, _direction, "来风方向", "风向 风罗盘 方位 bearing");
        Index(Page.Weather, _windSpeed, "风速", "风量 m/s wind");
        Index(Page.Weather, _rainRate, "雨率", "降雨量 雨速 mm/h rain");
    }

    private void ReplayWeather(WeatherPreview preview)
    {
        ApplyAction($"重演天气 · {preview.DisplayName}", () => Weather.ReplayPreview(preview.Preset));
        RefreshWeatherControls();
    }

    private void PlayWeatherProcess(long id)
    {
        if (id < FirstProcessId || id >= FirstProcessId + Weather.Processes.Count)
            throw new ArgumentOutOfRangeException(nameof(id));
        WeatherProcess process = Weather.Processes[(int)id - FirstProcessId];
        ApplyAction($"编排天气 · {process.DisplayName}", () => Weather.PlayProcess(process));
        RefreshWeatherControls();
    }

    private void ResumeAutomaticWeather()
    {
        ApplyAction("已恢复自动天气", Weather.ResumeAutomatic);
        RefreshWeatherControls();
    }

    private void SetWindBearing(float degrees, bool report)
    {
        if (!CanApply()) return;
        if (!float.IsFinite(degrees) || degrees < 0 || degrees > FullBearing)
        {
            ShowAction("来风方向须在 0–360° 之间", failed: true);
            return;
        }
        Weather.SetWindOverride(degrees, Weather.TargetConditions.WindSpeed);
        float bearing = Weather.TargetConditions.WindFromDegrees;
        _windDial.SetBearing(bearing);
        SetNumber(_direction, bearing);
        if (report) ShowAction($"来风 {bearing:0}°");
    }

    private void SetWindSpeed(double value) =>
        Weather.SetWindOverride(Weather.TargetConditions.WindFromDegrees, (float)value);

    private void RefreshWeather()
    {
        RefreshWeatherControls();
        if (GetViewport().GetCamera3D() is not Camera3D eye) return;
        AirConditions sample = Weather.SampleAt(eye.GlobalPosition);
        SetLabel(_measuredWeather, $"镜头实测  {sample.WindFromDegrees:0}°   {sample.WindSpeed:0.0} m/s   {sample.RainRate:0.0} mm/h");
    }

    private void RefreshWeatherControls()
    {
        bool preview = Weather.ControlMode == WeatherControlMode.PresetPreview;
        foreach (var (preset, button) in _presetButtons)
            button.SetPressedNoSignal(preview && Weather.Preset == preset);
        SetLabel(_weatherStatus, WeatherProgramText());

        AirConditions target = Weather.TargetConditions;
        _windDial.SetBearing(target.WindFromDegrees);
        SetNumber(_direction, target.WindFromDegrees);
        SetNumber(_windSpeed, target.WindSpeed);
        SetNumber(_rainRate, target.RainRate);
    }

    private string WeatherProgramText()
    {
        if (Weather.ControlMode == WeatherControlMode.PresetPreview)
            return $"调试天气 · {_presetButtons[Weather.Preset].Text}";
        string mode = Weather.ControlMode == WeatherControlMode.Automatic ? "自动天气" : "编排天气";
        return Weather.CurrentProcess == null ? mode :
            $"{mode} · {Weather.CurrentProcess.DisplayName} / {Weather.CurrentStage.DisplayName}";
    }
}
