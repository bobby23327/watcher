using Godot;
using System;
using System.Collections.Generic;
using System.Globalization;
using Watcher.Domain.Weather;
using static DebugConsoleControls;

internal sealed class DebugWeatherPanel(Weather weather, DebugPanelActions actions)
{
    internal static readonly DebugPanelId Id = new("Weather");
    private const int FullBearing = 360;
    private const int MaximumRainRate = 100;
    private const double AirStep = 0.1;
    private const int CompassSize = 112;
    private const int TargetWidth = 144;
    private const float MetersPerKilometer = 1000f;
    private const double StormLifetimeSeconds = 15 * 60;
    private const float SmallStormDistanceMeters = 3500f;
    private const float SupercellDistanceMeters = 16000f;
    private const float StormBearingOffsetDegrees = 14f;
    private const int RegionalClimateStatusBufferSize = 512;
    private const string EnableRegionalClimateText = "启用区域气候";

    private VBoxContainer _body;
    private Label _weatherStatus, _measuredWind, _measuredRain, _measuredBearing;
    private MenuButton _previews, _programs;
    private Button _resume;
    private Button _wallToggle;
    private MenuButton _storms;
    private Label _wallReading, _auroraReading;
    private SpinBox _wallDistance, _auroraIntensity, _auroraSubstorm;
    private Button _auroraAuto, _auroraSurge;
    private Label _regionalClimateReading;
    private Button _regionalClimateToggle, _regionalClimateStep1h, _regionalClimateStep3h, _regionalClimateReset;
    private string _regionalClimateStatusText = string.Empty;
    private bool _regionalClimateWasEnabled;
    private int _stormSequence;
    private WindDirectionDial _dial;
    private SpinBox _bearing, _wind, _rain;

    internal static DebugPanelDefinition Register(Weather weather, DebugPanelActions actions) =>
        new(Id, DebugPanelGroup.Environment, "天气", DebugPanelAccess.LiveWorld,
            SearchEntries(weather), body => new DebugWeatherPanel(weather, actions).Build(body));

    private static DebugSearchEntry[] SearchEntries(Weather weather)
    {
        var entries = new List<DebugSearchEntry>
        {
            new("WindFrom", "来风方向", "风向 风罗盘 方位 bearing"),
            new("WindSpeed", "风速", "风量 m/s wind"),
            new("RainRate", "雨率", "降雨量 mm/h rain"),
            new("MeasuredWind", "镜头实测", "读数 气象 sample"),
            new("ResumeAutomaticWeather", "恢复自动天气", "重置 风雨 清除覆盖 automatic"),
            new("WeatherPresets", "天气快照", "预设 重演 preset"),
            new("WeatherPrograms", "编排过程", "调度 天气重演 program"),
            new("CloudWallToggle", "终局云墙", "启动 持续 阴影 飑线 cloud wall"),
            new("StormCells", "外海雷暴", "生成 小雷暴 超级单体 并存 storm cell"),
            new("AuroraSurge", "极光与磁暴", "极光 磁暴 夜空 海面染色 aurora substorm"),
            new("RegionalClimateToggle", "区域气候开关", "启用 停用 气压 主导风 regional climate toggle"),
            new("RegionalClimateStep1h", "区域气候 +1h", "相位 步进 一小时 regional climate step 1 hour"),
            new("RegionalClimateStep3h", "区域气候 +3h", "相位 步进 三小时 regional climate step 3 hours")
        };
        foreach (var preview in weather.Previews)
            entries.Add(new("WeatherPresets", preview.DisplayName, $"天气快照 重演 {preview.Preset}"));
        foreach (var process in weather.Processes)
            entries.Add(new("WeatherPrograms", process.DisplayName, "编排过程 重演 天气"));
        return entries.ToArray();
    }

    private DebugPanelView Build(VBoxContainer body)
    {
        _body = body;
        BuildPresetSection(AddSection(body));
        BuildEventSection(AddSection(body, "海上天气事件"));
        var air = AddSection(body, "风雨");
        BuildAirReadings(air);
        BuildBearing(DebugFoldout.AddTo(air, "来风方向").Content);
        return new(body, Refresh, DismissPopup);
    }

    private void BuildPresetSection(VBoxContainer section)
    {
        var header = AddRow(section);
        _weatherStatus = AddReading(header, "WeatherStatus", variant: "DebugHeading", wrap: true);
        _weatherStatus.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _resume = AddButton(header, "ResumeAutomaticWeather", "恢复自动", ResumeAutomatic);
        _resume.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        _resume.TooltipText = "清除手动风雨覆盖，开始下一段自动天气";
        _previews = AddMenu(section, "天气快照", "WeatherPresets", "选择快照…");
        var previewMenu = _previews.GetPopup();
        foreach (var preview in weather.Previews)
            previewMenu.AddRadioCheckItem(preview.DisplayName, (int)preview.Preset);
        previewMenu.IdPressed += ReplayWeather;
        _programs = AddMenu(section, "编排过程", "WeatherPrograms", "选择过程…");
        var programMenu = _programs.GetPopup();
        for (int index = 0; index < weather.Processes.Count; index++)
            programMenu.AddItem(weather.Processes[index].DisplayName, index);
        programMenu.IdPressed += PlayProgram;
    }

    private static MenuButton AddMenu(VBoxContainer section, string label, string name, string text)
    {
        var row = AddRow(section);
        AddReading(row, "", label, "Label").SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        var menu = new MenuButton { Name = name, Text = text };
        row.AddChild(menu);
        return menu;
    }

    private void BuildEventSection(VBoxContainer section)
    {
        var wall = AddRow(section);
        _wallReading = AddReading(wall, "CloudWallStatus", wrap: true);
        _wallReading.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _wallToggle = AddButton(wall, "CloudWallToggle", "启动云墙", ToggleCloudWall);
        _wallDistance = AddNumber(section, "CloudWallDistance", "起始距站距离", "km", 40, 0.1);
        _wallDistance.Value = Weather.DefaultCloudWallDistanceMeters / MetersPerKilometer;
        _storms = AddMenu(section, "外海雷暴", "StormCells", "生成云团…");
        var menu = _storms.GetPopup();
        menu.AddItem("小雷暴云团", (int)WeatherCellKind.Thundershower);
        menu.AddItem("超级单体", (int)WeatherCellKind.Supercell);
        menu.IdPressed += SpawnStorm;
        _storms.TooltipText = "在当前视线前方左右交替布置，云团随后按当地风场移动";
        BuildAuroraControls(DebugFoldout.AddTo(section, "极光与地磁").Content);
        BuildRegionalClimateControls(DebugFoldout.AddTo(section, "区域气候").Content);
    }

    private void BuildAuroraControls(VBoxContainer section)
    {
        var header = AddRow(section);
        _auroraReading = AddReading(header, "AuroraStatus", wrap: true);
        _auroraReading.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _auroraSurge = AddButton(header, "AuroraSurge", "磁暴爆发", () =>
            ApplyAuroraManual(1.05f, 0.90f, "极光已切至磁暴爆发"));
        _auroraAuto = AddButton(header, "AuroraAuto", "自动", () =>
        {
            actions.Apply("极光已恢复自动周期", weather.ClearAuroraOverride);
            RefreshEvents();
        });
        _auroraIntensity = AddAuroraSlider(section, "极光强度", "AuroraIntensity", "AuroraIntensitySlider",
            AuroraState.MaxIntensity, value => weather.SetAuroraOverride((float)value, CurrentAuroraSubstorm()),
            value => $"极光强度 {value:0.00}");
        _auroraSubstorm = AddAuroraSlider(section, "磁暴强度", "AuroraSubstorm", "AuroraSubstormSlider",
            1.0, value => weather.SetAuroraOverride(CurrentAuroraIntensity(), (float)value),
            value => $"磁暴强度 {value:0.00}");
    }

    private SpinBox AddAuroraSlider(VBoxContainer section, string title, string name, string slider, double maximum,
        Action<double> apply, Func<double, string> describe)
    {
        var row = AddRow(section);
        var label = AddReading(row, "", title, "Label");
        label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        var cell = AddColumn(row);
        cell.CustomMinimumSize = new(TargetWidth, 0);
        var number = Number(name, "", maximum, 0.05);
        cell.AddChild(number);
        BindQuantity(number, AddSlider(cell, slider), actions, apply, describe);
        return number;
    }

    private float CurrentAuroraIntensity() =>
        weather.AuroraMode == AuroraMode.Manual ? weather.AuroraManualIntensity : weather.Aurora.BaseIntensity;

    private float CurrentAuroraSubstorm() =>
        weather.AuroraMode == AuroraMode.Manual ? weather.AuroraManualSubstorm : weather.Aurora.Substorm;

    private void ApplyAuroraManual(float intensity, float substorm, string message)
    {
        actions.Apply(message, () => weather.SetAuroraOverride(intensity, substorm));
        RefreshEvents();
    }

    private void BuildRegionalClimateControls(VBoxContainer section)
    {
        var header = AddRow(section);
        _regionalClimateReading = AddReading(header, "RegionalClimateStatus", wrap: true);
        _regionalClimateReading.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        Action toggle = () => weather.RegionalClimateEnabled = !weather.RegionalClimateEnabled;
        _regionalClimateToggle = AddButton(header, "RegionalClimateToggle", EnableRegionalClimateText,
            () => ToggleRegionalClimate(toggle));
        _regionalClimateToggle.SizeFlagsVertical = Control.SizeFlags.ShrinkCenter;
        var steps = AddRow(section);
        _regionalClimateStep1h = AddRegionalClimatePhaseButton(steps, "RegionalClimateStep1h", "+1h",
            "区域气候相位已前进 1 小时", () => weather.AdvanceRegionalClimateOffsetHours(1));
        _regionalClimateStep3h = AddRegionalClimatePhaseButton(steps, "RegionalClimateStep3h", "+3h",
            "区域气候相位已前进 3 小时", () => weather.AdvanceRegionalClimateOffsetHours(3));
        _regionalClimateReset = AddRegionalClimatePhaseButton(steps, "RegionalClimateReset", "重置相位",
            "已重置区域气候相位", weather.ResetRegionalClimateOffset);
        _regionalClimateReading.VisibilityChanged += () =>
        {
            if (_regionalClimateReading.IsVisibleInTree()) RefreshRegionalClimate();
        };
    }

    private Button AddRegionalClimatePhaseButton(HBoxContainer row, string name, string text, string message, Action apply) =>
        AddButton(row, name, text, () =>
        {
            actions.Apply(message, apply);
            RefreshRegionalClimate();
        });

    private void ToggleRegionalClimate(Action toggle)
    {
        string message = weather.RegionalClimateEnabled ? "已停用区域气候" : "已启用区域气候";
        actions.Apply(message, toggle);
        RefreshRegionalClimate();
    }

    private void ToggleCloudWall()
    {
        if (weather.CloudWallActive) actions.Apply("已清除云墙", weather.ClearCloudWall);
        else actions.Apply("云墙正在接近", () => weather.StartCloudWall((float)_wallDistance.Value * MetersPerKilometer));
        RefreshEvents();
    }

    private void SpawnStorm(long id)
    {
        var kind = (WeatherCellKind)id;
        float range = kind switch
        {
            WeatherCellKind.Thundershower => SmallStormDistanceMeters,
            WeatherCellKind.Supercell => SupercellDistanceMeters,
            _ => throw new ArgumentOutOfRangeException(nameof(id))
        };
        actions.Apply("已生成外海雷暴", () =>
        {
            var eye = _body.GetViewport().GetCamera3D().GetCameraTransform();
            float side = (_stormSequence & 1) == 0 ? 1f : -1f;
            float bearing = eye.Basis.GetEuler().Y + side * Mathf.DegToRad(StormBearingOffsetDegrees);
            var center = new Vector2(eye.Origin.X, eye.Origin.Z) - new Vector2(Mathf.Sin(bearing), Mathf.Cos(bearing)) * range;
            weather.SpawnStormCell(kind, center, StormLifetimeSeconds, unchecked(weather.WeatherSeed + ++_stormSequence));
        });
        RefreshEvents();
    }

    private void RefreshEvents()
    {
        bool active = weather.CloudWallActive;
        _wallDistance.Editable = !active;
        SetButtonText(_wallToggle, active ? "清除云墙" : "启动云墙");
        var eye = _body.GetViewport().GetCamera3D();
        float distance = active ? weather.CloudWallDistanceAt(eye?.GlobalPosition ?? weather.GlobalPosition) : 0f;
        string formation = active && weather.CloudWallStrength < 1f ? "云带形成中 · " : "";
        SetLabel(_wallReading, !active ? "云墙未启动" : distance > 0f
            ? $"{formation}来向 {weather.CloudWallFromDegrees:0}° · 距锋面 {distance / MetersPerKilometer:0.0} km"
            : $"{formation}锋面已过 · 持续覆盖");
        _storms.Disabled = eye == null || (weather.EventStormCount - weather.ClimateShowerCount) >= Weather.MaxEventStorms;
        RefreshAurora();
        RefreshRegionalClimate();
    }

    private void RefreshAurora()
    {
        var aurora = weather.Aurora;
        string modeText = aurora.Mode == AuroraMode.Manual ? "手动" : "自动";
        string stateText = aurora.IsVisible
            ? $"{modeText} · 有效 {aurora.EffectiveIntensity:0.00} · 磁暴 {aurora.Substorm:0.00}"
            : $"{modeText} · 待夜幕（基准 {aurora.BaseIntensity:0.00}）";
        SetLabel(_auroraReading, stateText);
        _auroraAuto.Disabled = aurora.Mode == AuroraMode.Automatic;
        SetNumber(_auroraIntensity, CurrentAuroraIntensity());
        SetNumber(_auroraSubstorm, CurrentAuroraSubstorm());
    }

    private void RefreshRegionalClimate()
    {
        bool configured = weather.RegionalClimate != null;
        bool enabled = configured && weather.RegionalClimateEnabled;
        RefreshRegionalClimateButtons(configured, enabled);
        if (!configured)
        {
            SetRegionalClimateText("未配置区域气候");
            return;
        }
        if (!_regionalClimateReading.IsVisibleInTree()) return;

        var eye = _body.GetViewport().GetCamera3D();
        var position = eye?.GlobalPosition ?? weather.GlobalPosition;
        Span<char> buffer = stackalloc char[RegionalClimateStatusBufferSize];
        int length = WriteRegionalClimateStatus(buffer, position, enabled);
        var status = buffer[..length];
        if (!status.SequenceEqual(_regionalClimateStatusText.AsSpan()))
            SetRegionalClimateText(new string(status));
    }

    private void RefreshRegionalClimateButtons(bool configured, bool enabled)
    {
        bool disabled = !configured;
        if (_regionalClimateToggle.Disabled != disabled)
        {
            _regionalClimateToggle.Disabled = disabled;
            _regionalClimateStep1h.Disabled = disabled;
            _regionalClimateStep3h.Disabled = disabled;
            _regionalClimateReset.Disabled = disabled;
        }
        if (_regionalClimateWasEnabled == enabled) return;
        _regionalClimateToggle.Text = enabled ? "停用区域气候" : EnableRegionalClimateText;
        _regionalClimateWasEnabled = enabled;
    }

    private int WriteRegionalClimateStatus(Span<char> buffer, Vector3 position, bool enabled)
    {
        var synoptic = weather.CurrentSynopticState;
        var wind = synoptic.PrevailingWind;
        string enabledText = enabled ? "已启用" : "已停用";
        string activeText = weather.RegionalClimateActive ? "已激活" : "未激活";
        string trend = synoptic.PressureTrendHpaPerHour switch { > 0.15f => "↗", < -0.15f => "↘", _ => "→" };
        float windWeight = weather.RegionalClimateWindWeight;
        float showerWeight = weather.RegionalClimateShowerWeight;
        double offsetHours = weather.RegionalClimateOffsetSeconds *
            RegionalClimateField.HoursPerEnvironmentSecond(IslandClock.DaySeconds);
        var nearest = weather.NearestActiveShower(position);
        string showerText = nearest.HasValue ? "最近阵雨 " : "无附近阵雨";
        if (!buffer.TryWrite(CultureInfo.InvariantCulture, $"""
            {enabledText} · {activeText} · 风权重 {windWeight:0%} · 雨权重 {showerWeight:0%}
            气压 {synoptic.PressureHpa:0.0} hPa {trend} · 不稳定度 {synoptic.Instability:0%}
            主导风来向 {wind.FromDegrees:0}° · {wind.Speed:0.0} m/s · 相位 {offsetHours:+0.0;-0.0;+0.0}h
            活跃阵雨 {weather.ClimateShowerCount} · {showerText}
            """, out int length))
            throw new InvalidOperationException("Regional climate status exceeds its display buffer.");
        if (nearest is not { } shower) return length;
        if (!buffer[length..].TryWrite(CultureInfo.InvariantCulture,
            $"{shower.BearingDegrees:0}° · {shower.DistanceMetres / MetersPerKilometer:0.0} km", out int showerLength))
            throw new InvalidOperationException("Regional climate shower reading exceeds its display buffer.");
        return length + showerLength;
    }

    private void SetRegionalClimateText(string text)
    {
        if (_regionalClimateStatusText == text) return;
        _regionalClimateReading.Text = text;
        _regionalClimateStatusText = text;
    }

    private void BuildAirReadings(VBoxContainer section)
    {
        var grid = new GridContainer { Columns = 3 };
        section.AddChild(grid);
        AddReading(grid, "", "参数");
        AddReading(grid, "", "目标设置").HorizontalAlignment = HorizontalAlignment.Right;
        AddReading(grid, "", "镜头实测").HorizontalAlignment = HorizontalAlignment.Right;
        _wind = AddAirRow(grid, "风速  m/s", "WindSpeed", "WindSlider", WindReading.MaximumSpeed,
            SetWindSpeed, value => $"风速 {value:0.0} m/s");
        _measuredWind = AddMeasured(grid, "MeasuredWind");
        _rain = AddAirRow(grid, "雨率  mm/h", "RainRate", "RainSlider", MaximumRainRate,
            value => weather.SetRainOverride((float)value), value => $"雨率 {value:0.0} mm/h");
        _measuredRain = AddMeasured(grid, "MeasuredRain");
    }

    private SpinBox AddAirRow(GridContainer grid, string title, string name, string slider, double maximum,
        Action<double> apply, Func<double, string> describe)
    {
        var label = AddReading(grid, "", title, "Label");
        label.VerticalAlignment = VerticalAlignment.Center;
        label.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        var cell = AddColumn(grid);
        cell.CustomMinimumSize = new(TargetWidth, 0);
        var number = Number(name, "", maximum, AirStep);
        cell.AddChild(number);
        BindQuantity(number, AddSlider(cell, slider), actions, apply, describe);
        return number;
    }

    private static Label AddMeasured(Control parent, string name)
    {
        var reading = AddReading(parent, name, "—", "Label");
        reading.HorizontalAlignment = HorizontalAlignment.Right;
        reading.VerticalAlignment = VerticalAlignment.Center;
        return reading;
    }

    private void BuildBearing(VBoxContainer section)
    {
        var row = AddRow(section);
        _dial = new WindDirectionDial
        {
            Name = "WindDial", CustomMinimumSize = new Vector2(CompassSize, CompassSize),
            SizeFlagsVertical = Control.SizeFlags.ShrinkCenter, TooltipText = "拖动指针调节来风方向"
        };
        row.AddChild(_dial);
        var fields = AddColumn(row);
        fields.SizeFlagsHorizontal = Control.SizeFlags.ExpandFill;
        _bearing = AddNumber(fields, "WindFrom", "目标", "°", FullBearing, 1);
        _bearing.TooltipText = "0° 北风，90° 东风，180° 南风，270° 西风";
        _bearing.ValueChanged += degrees => SetWindBearing((float)degrees, report: true);
        _dial.BearingSelected += degrees => SetWindBearing(degrees, report: false);
        _measuredBearing = AddReading(fields, "MeasuredBearing");
    }

    private void ReplayWeather(long id)
    {
        foreach (var preview in weather.Previews)
        {
            if ((long)preview.Preset != id) continue;
            actions.Apply($"重演天气 · {preview.DisplayName}", () => weather.ReplayPreview(preview.Preset));
            RefreshControls();
            return;
        }
        throw new ArgumentOutOfRangeException(nameof(id), id, "Unknown weather preview.");
    }

    private void PlayProgram(long id)
    {
        if (id < 0 || id >= weather.Processes.Count) throw new ArgumentOutOfRangeException(nameof(id));
        var process = weather.Processes[(int)id];
        actions.Apply($"编排天气 · {process.DisplayName}", () => weather.PlayProcess(process));
        RefreshControls();
    }

    private void ResumeAutomatic()
    {
        actions.Apply("已恢复自动天气", weather.ResumeAutomatic);
        RefreshControls();
    }

    private void SetWindBearing(float degrees, bool report)
    {
        if (!actions.CanApply()) return;
        if (!float.IsFinite(degrees) || degrees is < 0 or > FullBearing)
        {
            actions.Report("来风方向须在 0–360° 之间", failed: true);
            return;
        }
        weather.SetWindOverride(degrees, weather.TargetConditions.WindSpeed);
        float bearing = weather.TargetConditions.WindFromDegrees;
        _dial.SetBearing(bearing);
        SetNumber(_bearing, bearing);
        if (report) actions.Report($"来风 {bearing:0}°");
    }

    private void SetWindSpeed(double value) =>
        weather.SetWindOverride(weather.TargetConditions.WindFromDegrees, (float)value);

    private bool DismissPopup() => Dismiss(_previews.GetPopup()) || Dismiss(_programs.GetPopup()) || Dismiss(_storms.GetPopup());

    private void Refresh()
    {
        RefreshControls();
        if (_body.GetViewport().GetCamera3D() is Camera3D eye)
        {
            var sample = weather.SampleAt(eye.GlobalPosition);
            SetLabel(_measuredWind, $"{sample.WindSpeed:0.0}");
            SetLabel(_measuredRain, $"{sample.RainRate:0.0}");
            SetLabel(_measuredBearing, $"镜头实测 {sample.WindFromDegrees:0}°");
        }
        else
        {
            SetLabel(_measuredWind, "—");
            SetLabel(_measuredRain, "—");
            SetLabel(_measuredBearing, "镜头实测 —");
        }
    }

    private void RefreshControls()
    {
        RefreshEvents();
        bool preview = weather.ControlMode == WeatherControlMode.PresetPreview;
        var menu = _previews.GetPopup();
        for (int index = 0; index < menu.ItemCount; index++)
            menu.SetItemChecked(index, preview && menu.GetItemId(index) == (int)weather.Preset);
        _resume.Disabled = !weather.HasAirOverrides && weather.ControlMode == WeatherControlMode.Automatic;
        SetLabel(_weatherStatus, weather.CurrentProgramLabel);
        var target = weather.TargetConditions;
        _dial.SetBearing(target.WindFromDegrees);
        SetNumber(_bearing, target.WindFromDegrees);
        SetNumber(_wind, target.WindSpeed);
        SetNumber(_rain, target.RainRate);
    }
}
